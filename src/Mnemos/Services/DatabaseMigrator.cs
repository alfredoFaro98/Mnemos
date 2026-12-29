using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
namespace Mnemos.Services;

/// <summary>Crea il database se manca e applica in ordine gli script di /database non ancora registrati in SchemaVersions.</summary>
public static partial class DatabaseMigrator
{
    public static async Task RunAsync(string connectionString, ILogger logger)
    {
        var target = new SqlConnectionStringBuilder(connectionString);
        var database = target.InitialCatalog;
        if (string.IsNullOrWhiteSpace(database)) throw new InvalidOperationException("La connection string deve indicare il database.");

        var server = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master" };
        await using (var master = new SqlConnection(server.ConnectionString))
        {
            await master.OpenAsync();
            await using var create = new SqlCommand("IF DB_ID(@name) IS NULL BEGIN DECLARE @sql nvarchar(300)=N'CREATE DATABASE '+QUOTENAME(@name); EXEC(@sql); END", master);
            create.Parameters.AddWithValue("@name", database);
            await create.ExecuteNonQueryAsync();
        }

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        // Un solo avvio alla volta può aggiornare lo schema.
        await ExecuteAsync(connection, null, "DECLARE @r int; EXEC @r=sp_getapplock @Resource=N'Mnemos.Schema',@LockMode='Exclusive',@LockOwner='Session',@LockTimeout=60000; IF @r<0 THROW 50000,N'Aggiornamento dello schema già in corso.',1;");
        try
        {
            await ExecuteAsync(connection, null, "IF OBJECT_ID(N'dbo.SchemaVersions') IS NULL CREATE TABLE dbo.SchemaVersions(Version int NOT NULL PRIMARY KEY,AppliedAtUtc datetime2 NOT NULL DEFAULT SYSUTCDATETIME());");
            await using var read = new SqlCommand("SELECT COALESCE(MAX(Version),0) FROM dbo.SchemaVersions", connection);
            var current = (int)(await read.ExecuteScalarAsync())!;

            var assembly = Assembly.GetExecutingAssembly();
            foreach (var name in assembly.GetManifestResourceNames().Where(n => n.EndsWith(".sql")).Order(StringComparer.Ordinal))
            {
                var version = int.Parse(name.Split('_')[0]);
                if (version <= current) continue;
                using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
                var script = await reader.ReadToEndAsync();
                await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
                foreach (var batch in BatchSeparator().Split(script).Where(b => !string.IsNullOrWhiteSpace(b)))
                    await ExecuteAsync(connection, transaction, batch);
                await ExecuteAsync(connection, transaction, $"INSERT dbo.SchemaVersions(Version) VALUES({version})");
                await transaction.CommitAsync();
                logger.LogInformation("Database {Database}: applicato {Script}", database, name);
            }
        }
        finally { await ExecuteAsync(connection, null, "EXEC sp_releaseapplock @Resource=N'Mnemos.Schema',@LockOwner='Session';"); }
    }

    private static async Task ExecuteAsync(SqlConnection connection, SqlTransaction? transaction, string sql)
    {
        await using var command = new SqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync();
    }

    [GeneratedRegex(@"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex BatchSeparator();
}
