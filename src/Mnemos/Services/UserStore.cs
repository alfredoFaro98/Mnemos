using System.Data;
using Microsoft.Data.SqlClient;
namespace Mnemos.Services;

/// <summary>Le persone di Mnemos nella tabella Users, collegate agli account di Apollo. Accesso e regole sono in SuiteAccounts.cs.</summary>
public sealed class UserStore(IConfiguration configuration) : ISuiteUserStore
{
    private readonly string connection = configuration.GetConnectionString("Mnemos") ?? throw new InvalidOperationException("Connection string Mnemos mancante.");

    public async Task<SuiteUser?> FindAsync(int id) => (await QueryAsync("AccountList", Read, ("Id", id))).FirstOrDefault();
    public async Task<IReadOnlyList<SuiteUser>> ListAsync() => await QueryAsync("AccountList", Read);

    public async Task<SuiteUser> CreateAsync(SuiteUser user, bool first)
    {
        user.Id = (await QueryAsync("AccountCreate", r => (int)r["Id"], ("ApolloId", user.ApolloId), ("UserName", user.UserName), ("DisplayName", user.DisplayName), ("IsAdmin", user.IsAdmin), ("First", first)))[0];
        return user;
    }

    public async Task UpdateAsync(int id, Action<SuiteUser> change)
    {
        var user = await FindAsync(id) ?? throw new SuiteUserException("Utente non trovato.");
        change(user);
        await QueryAsync("AccountSave", _ => 0, ("Id", id), ("ApolloId", user.ApolloId), ("UserName", user.UserName), ("DisplayName", user.DisplayName), ("PasswordHash", user.PasswordHash), ("IsAdmin", user.IsAdmin), ("IsActive", user.IsActive),
            ("FailedCount", user.FailedCount), ("LockedUntilUtc", user.LockedUntilUtc), ("MustChangePassword", user.MustChangePassword), ("LastLoginUtc", user.LastLoginUtc));
    }

    private static SuiteUser Read(SqlDataReader r) => new()
    {
        Id = (int)r["Id"], ApolloId = r["ApolloId"] as Guid?, UserName = (string)r["UserName"], DisplayName = (string)r["DisplayName"], PasswordHash = (string)r["PasswordHash"], IsAdmin = (bool)r["IsAdmin"], IsActive = (bool)r["IsActive"],
        FailedCount = (int)r["FailedCount"], LockedUntilUtc = r["LockedUntilUtc"] as DateTime?, SecurityStamp = (Guid)r["SecurityStamp"], MustChangePassword = (bool)r["MustChangePassword"], LastLoginUtc = r["LastLoginUtc"] as DateTime?, CreatedAtUtc = (DateTime)r["CreatedAtUtc"],
    };

    private async Task<List<T>> QueryAsync<T>(string procedure, Func<SqlDataReader, T> read, params (string Name, object? Value)[] parameters)
    {
        try
        {
            await using var database = new SqlConnection(connection);
            await database.OpenAsync();
            await using var command = new SqlCommand("dbo." + procedure, database) { CommandType = CommandType.StoredProcedure };
            foreach (var (name, value) in parameters)
                if (value is DateTime date) command.Parameters.Add("@" + name, SqlDbType.DateTime2).Value = date;
                else command.Parameters.AddWithValue("@" + name, value ?? DBNull.Value);
            await using var reader = await command.ExecuteReaderAsync();
            var rows = new List<T>();
            while (await reader.ReadAsync()) rows.Add(read(reader));
            return rows;
        }
        catch (SqlException error) when (error.Number == 50000) { throw new SuiteUserException(error.Message); }
    }
}
