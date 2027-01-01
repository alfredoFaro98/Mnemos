using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Mnemos;
using Mnemos.Components;
using Mnemos.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false)
    .AddEnvironmentVariables().AddCommandLine(args);
builder.Services.AddRazorComponents()
    // Il testo incollato nella pagina Importa supera i 32 KB ammessi per impostazione predefinita.
    .AddInteractiveServerComponents().AddHubOptions(o => o.MaximumReceiveMessageSize = 2 * 1024 * 1024);
builder.Services.AddSingleton<IMnemosStore, SqlMnemosStore>();
builder.Services.AddSingleton<ISuiteUserStore, UserStore>();
builder.Services.AddScoped<LibraryChanges>();
builder.Services.AddScoped<AuthenticationStateProvider, SessionRevalidation>();
builder.Services.AddCascadingAuthenticationState();
builder.AddSuiteAccounts(new("mnemos", "Mnemos", "<script src=\"/theme.js\"></script><link rel=\"stylesheet\" href=\"/suite-ui/light-tokens.css\"><link rel=\"stylesheet\" href=\"/suite-ui/light-components.css\">",
    "Mazzi, quiz e progressi che crei li vedi solo tu."));

var app = builder.Build();
app.UseSuiteErrors("Mnemos", "smarthome.theme");
await DatabaseMigrator.RunAsync(app.Configuration.GetConnectionString("Mnemos") ?? throw new InvalidOperationException("Connection string Mnemos mancante."), app.Logger);

// Il proxy Tailscale raggiunge il backend sullo stesso PC.
app.Use(async (context, next) =>
{
    var remote = context.Connection.RemoteIpAddress;
    if (remote is not null && !System.Net.IPAddress.IsLoopback(remote)) { context.Response.StatusCode = 403; return; }
    if (SuiteProxy.IsTrustedRequest(context, app.Configuration["RemoteAccess:Origin"])) context.Request.Scheme = "https";
    await next();
});
app.UseSuiteAccounts();
app.UseAuthorization();
app.UseAntiforgery();
app.MapStaticAssets().AllowAnonymous();
app.MapGet("/health", async (IMnemosStore store) => { await store.CountUsersAsync(); return Results.Ok(new { status = "ok" }); }).AllowAnonymous();
app.MapSuiteAccounts();
// Le pagine di accesso sono uguali in tutta la suite e chiedono l'icona con questo nome.
app.MapGet("/favicon.svg", () => Results.Redirect("/app-icon.svg")).AllowAnonymous();
app.MapGet("/quiz/{id:int}/esporta", async (int id, ClaimsPrincipal principal, IMnemosStore store) =>
{
    var userId = int.Parse(principal.FindFirstValue(ClaimTypes.NameIdentifier)!);
    if ((await store.ListQuizzesAsync(userId)).FirstOrDefault(q => q.Id == id) is not { } quiz) return Results.NotFound();
    return Results.File(QuizImport.ToJson(quiz, await store.ListQuestionsAsync(userId, id)), "application/json", FileName(quiz.Name));
}).RequireAuthorization();
app.MapGet("/mazzi/{id:int}/esporta", async (int id, ClaimsPrincipal principal, IMnemosStore store) =>
{
    var userId = int.Parse(principal.FindFirstValue(ClaimTypes.NameIdentifier)!);
    if (await store.GetDeckAsync(userId, id) is not { } deck) return Results.NotFound();
    // L'elenco parte dalla più recente: nel file le carte tornano nell'ordine di inserimento.
    var cards = await store.ListCardsAsync(userId, id, null, 1, int.MaxValue);
    return Results.File(CardImport.ToJson(deck, cards.Items.Reverse()), "application/json", FileName(deck.Name));
}).RequireAuthorization();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();

static string FileName(string name) => string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || "\\/:*?\"<>|".Contains(c) ? '-' : c)) + ".json";
