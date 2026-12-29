using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components.Authorization;
using Mnemos;
using Mnemos.Components;
using Mnemos.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddSingleton<IMnemosStore, SqlMnemosStore>();
builder.Services.AddScoped<Accounts>();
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
await DatabaseMigrator.RunAsync(app.Configuration.GetConnectionString("Mnemos") ?? throw new InvalidOperationException("Connection string Mnemos mancante."), app.Logger);

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapGet("/health", async (IMnemosStore store) => { await store.CountUsersAsync(); return Results.Ok(new { status = "ok" }); });
app.MapAccounts();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();
