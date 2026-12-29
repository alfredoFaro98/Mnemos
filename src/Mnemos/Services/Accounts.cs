using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
namespace Mnemos.Services;

public sealed class Accounts(IMnemosStore store)
{
    public const int MinPassword = 10;
    private const string StampClaim = "stamp";
    private static readonly PasswordHasher<string> Hasher = new();
    private static readonly string DummyHash = Hasher.HashPassword("", Guid.NewGuid().ToString());

    public async Task<User?> SignInAsync(string userName, string password)
    {
        var user = await store.GetUserAsync(userName.Trim());
        // Con un nome inesistente si verifica comunque un hash, così i tempi di risposta non rivelano gli account.
        var valid = Hasher.VerifyHashedPassword("", user?.PasswordHash ?? DummyHash, password) != PasswordVerificationResult.Failed;
        if (user is null || !user.IsActive || user.LockedUntilUtc > DateTime.UtcNow) return null;
        await store.LoginResultAsync(user.Id, valid);
        return valid ? user : null;
    }

    public async Task CreateAsync(string userName, string displayName, string password, bool isAdmin, bool firstOnly = false)
    {
        (userName, displayName) = (userName.Trim(), displayName.Trim());
        if (userName.Length is < 3 or > 60 || userName.Any(char.IsWhiteSpace)) throw new UserException("Il nome utente deve avere da 3 a 60 caratteri, senza spazi.");
        if (displayName.Length is < 1 or > 80) throw new UserException("Il nome da mostrare deve avere da 1 a 80 caratteri.");
        CheckPassword(password);
        await store.CreateUserAsync(userName, displayName, Hasher.HashPassword("", password), isAdmin, firstOnly);
    }

    public async Task<User> ChangePasswordAsync(int userId, string current, string next)
    {
        var user = await store.GetUserAsync(userId) ?? throw new UserException("Utente non trovato.");
        if (Hasher.VerifyHashedPassword("", user.PasswordHash, current) == PasswordVerificationResult.Failed) throw new UserException("La password attuale non è corretta.");
        await ResetPasswordAsync(userId, next);
        return (await store.GetUserAsync(userId))!;
    }

    public Task ResetPasswordAsync(int userId, string password)
    {
        CheckPassword(password);
        return store.SetPasswordAsync(userId, Hasher.HashPassword("", password));
    }

    public static ClaimsPrincipal Principal(User user)
    {
        List<Claim> claims = [new(ClaimTypes.NameIdentifier, user.Id.ToString()), new(ClaimTypes.Name, user.DisplayName), new(StampClaim, user.SecurityStamp.ToString())];
        if (user.IsAdmin) claims.Add(new(ClaimTypes.Role, "Admin"));
        return new(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
    }

    /// <summary>Falso se l'account è stato disattivato o la password è cambiata dopo l'accesso.</summary>
    public async Task<bool> IsCurrentAsync(ClaimsPrincipal principal)
    {
        if (!int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return false;
        var user = await store.GetUserAsync(id);
        return user is { IsActive: true } && user.SecurityStamp.ToString() == principal.FindFirstValue(StampClaim);
    }

    private static void CheckPassword(string password)
    {
        if (password.Length is < MinPassword or > 200) throw new UserException($"La password deve avere almeno {MinPassword} caratteri.");
    }
}
