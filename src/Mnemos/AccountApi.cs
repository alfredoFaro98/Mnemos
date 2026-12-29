using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Mnemos.Services;
namespace Mnemos;

/// <summary>Accesso, uscita e password. I moduli sono protetti dal token antiforgery.</summary>
public static class AccountApi
{
    public static void MapAccounts(this WebApplication app)
    {
        var group = app.MapGroup("/account");
        group.MapPost("/accedi", async (HttpContext http, Accounts accounts, [FromForm] string? userName, [FromForm] string? password, [FromForm] string? returnUrl) =>
        {
            var user = await accounts.SignInAsync(userName ?? "", password ?? "");
            if (user is null) return Results.LocalRedirect("/accedi?errore=1" + (IsLocal(returnUrl) ? "&ReturnUrl=" + Uri.EscapeDataString(returnUrl!) : ""));
            await SignInAsync(http, user);
            return Results.LocalRedirect(IsLocal(returnUrl) ? returnUrl! : "/");
        });

        group.MapPost("/configura", async (HttpContext http, Accounts accounts, IMnemosStore store, [FromForm] string? userName, [FromForm] string? displayName, [FromForm] string? password, [FromForm] string? confirm) =>
        {
            if (await store.CountUsersAsync() > 0) return Results.LocalRedirect("/accedi");
            if (password != confirm) return Results.LocalRedirect("/configura?errore=conferma");
            try { await accounts.CreateAsync(userName ?? "", displayName ?? "", password ?? "", isAdmin: true, firstOnly: true); }
            catch (UserException) { return Results.LocalRedirect("/configura?errore=dati"); }
            await SignInAsync(http, (await store.GetUserAsync(userName!.Trim()))!);
            return Results.LocalRedirect("/");
        });

        group.MapPost("/password", async (HttpContext http, Accounts accounts, [FromForm] string? current, [FromForm] string? next, [FromForm] string? confirm) =>
        {
            if (next != confirm) return Results.LocalRedirect("/impostazioni?esito=conferma");
            if ((next ?? "").Length < Accounts.MinPassword) return Results.LocalRedirect("/impostazioni?esito=corta");
            if (next == current) return Results.LocalRedirect("/impostazioni?esito=uguale");
            try { await SignInAsync(http, await accounts.ChangePasswordAsync(int.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!), current ?? "", next!)); }
            catch (UserException) { return Results.LocalRedirect("/impostazioni?esito=attuale"); }
            return Results.LocalRedirect("/impostazioni?esito=ok");
        }).RequireAuthorization();

        // Il parametro del modulo serve ad attivare il controllo antiforgery.
        group.MapPost("/esci", async (HttpContext http, [FromForm] string? _) =>
        {
            await http.SignOutAsync();
            return Results.LocalRedirect("/accedi");
        });
    }

    private static Task SignInAsync(HttpContext http, User user) => http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, Accounts.Principal(user), new() { IsPersistent = true });
    private static bool IsLocal(string? url) => url is ['/', ..] && !url.StartsWith("//") && !url.StartsWith("/\\");
}
