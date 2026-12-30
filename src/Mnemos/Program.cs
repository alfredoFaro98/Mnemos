using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Endpoints;
using Mnemos;
using Mnemos.Components;
using Mnemos.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorComponents()
    // Il testo incollato nella pagina Importa supera i 32 KB ammessi per impostazione predefinita.
    .AddInteractiveServerComponents().AddHubOptions(o => o.MaximumReceiveMessageSize = 2 * 1024 * 1024);
builder.Services.AddSingleton<IMnemosStore, SqlMnemosStore>();
builder.Services.AddScoped<Accounts>();
builder.Services.AddScoped<LibraryChanges>();
builder.Services.AddScoped<AuthenticationStateProvider, SessionRevalidation>();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddAuthorization();
// I cookie di localhost sono comuni a tutte le porte: nomi propri per non scontrarsi con le altre app della suite.
builder.Services.AddAntiforgery(o => o.Cookie.Name = "Mnemos.Antiforgery");
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
{
    o.Cookie.Name = "Mnemos.Auth";
    o.LoginPath = "/accedi";
    o.AccessDeniedPath = "/";
    o.ExpireTimeSpan = TimeSpan.FromDays(30);
    o.SlidingExpiration = true;
    o.Events.OnValidatePrincipal = async context =>
    {
        if (await context.HttpContext.RequestServices.GetRequiredService<Accounts>().IsCurrentAsync(context.Principal!)) return;
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync();
    };
});

var app = builder.Build();
app.UseSuiteErrors("Mnemos", "smarthome.theme");
await DatabaseMigrator.RunAsync(app.Configuration.GetConnectionString("Mnemos") ?? throw new InvalidOperationException("Connection string Mnemos mancante."), app.Logger);

app.UseAuthentication();
app.UseAuthorization();
app.Use((context, next) =>
{
    // Con una password scelta dall'amministratore si può solo cambiarla.
    var page = context.GetEndpoint()?.Metadata.GetMetadata<ComponentTypeMetadata>()?.Type;
    if (!context.User.HasClaim(Accounts.MustChangeClaim, "1") || (page is null ? !context.Request.Path.StartsWithSegments("/mazzi") && !context.Request.Path.StartsWithSegments("/quiz") : page == typeof(Mnemos.Components.Pages.Settings))) return next(context);
    context.Response.Redirect("/impostazioni");
    return Task.CompletedTask;
});
app.UseAntiforgery();
app.MapStaticAssets();
app.MapGet("/health", async (IMnemosStore store) => { await store.CountUsersAsync(); return Results.Ok(new { status = "ok" }); });
app.MapAccounts();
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
