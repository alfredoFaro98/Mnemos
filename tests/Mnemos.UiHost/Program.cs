using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Data.SqlClient;
using Mnemos;
using Mnemos.Components;
using Mnemos.Services;

namespace MnemosUiChecks;

internal static class Program
{
    public static async Task Main(string[] args)
    {
        // Host esclusivamente di test: database effimero e accesso locale, mai il database dell'utente.
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "src/Mnemos/Mnemos.csproj"))) directory = directory.Parent;
        var root = Path.Combine(directory?.FullName ?? throw new InvalidOperationException("Sorgenti non trovati: imposta MNEMOS_SOURCE."), "src/Mnemos");
        if (Environment.GetEnvironmentVariable("MNEMOS_SOURCE") is { } source) root = Path.GetFullPath(source);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = root, WebRootPath = Path.Combine(root, "wwwroot") });
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.WebHost.UseUrls("http://127.0.0.1:5092");
        builder.WebHost.UseStaticWebAssets();
        var database = "Mnemos_Ui_" + Guid.NewGuid().ToString("N");
        var connection = new SqlConnectionStringBuilder { DataSource = "localhost", InitialCatalog = database, IntegratedSecurity = true, TrustServerCertificate = true }.ConnectionString;
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Mnemos"] = connection });
        builder.Services.AddRazorComponents().AddInteractiveServerComponents().AddHubOptions(o => o.MaximumReceiveMessageSize = 2 * 1024 * 1024);
        builder.Services.AddAuthentication("ui-test").AddCookie("ui-test");
        builder.Services.AddAuthorization();
        builder.Services.AddCascadingAuthenticationState();
        builder.Services.AddSingleton<IMnemosStore, SqlMnemosStore>();
        builder.Services.AddSingleton<ISuiteUserStore, UserStore>();
        builder.Services.AddScoped<LibraryChanges>();
        var app = builder.Build();
        try
        {
            await DatabaseMigrator.RunAsync(connection, app.Logger);
            var user = await app.Services.GetRequiredService<ISuiteUserStore>().CreateAsync(new SuiteUser { UserName = "ui-test", DisplayName = "UI Test", IsAdmin = true }, true);
            app.Use(async (http, next) =>
            {
                if (http.Connection.RemoteIpAddress is not { } ip || !System.Net.IPAddress.IsLoopback(ip)) { http.Response.StatusCode = 403; return; }
                await next();
            });
            app.UseStaticFiles();
            app.UseAuthentication(); app.UseAuthorization(); app.UseAntiforgery();
            app.MapGet("/__test/login", async (HttpContext http) =>
            {
                await http.SignInAsync("ui-test", new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()), new Claim(ClaimTypes.Name, "UI Test")], "ui-test")));
                return Results.Redirect("/importa/cartella");
            });
            app.MapPost("/__test/stop", (IHostApplicationLifetime lifetime) => { lifetime.StopApplication(); return Results.Ok(); });
            app.MapStaticAssets();
            app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
            await app.RunAsync();
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await using var master = new SqlConnection(new SqlConnectionStringBuilder(connection) { InitialCatalog = "master" }.ConnectionString);
            await master.OpenAsync();
            await using var drop = new SqlCommand($"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}];", master);
            await drop.ExecuteNonQueryAsync();
        }
    }
}
