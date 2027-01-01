using System.Net;

/// <summary>Riconosce soltanto il proxy Tailscale locale e l'origine HTTPS configurata.</summary>
public static class SuiteProxy
{
    public static bool IsTrustedRequest(HttpContext context, string? configuredOrigin) =>
        context.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip) &&
        !string.IsNullOrWhiteSpace(context.Request.Headers["Tailscale-User-Login"]) &&
        Uri.TryCreate(configuredOrigin, UriKind.Absolute, out var origin) && origin.Scheme == "https" &&
        !origin.IsLoopback && string.IsNullOrEmpty(origin.UserInfo) && origin.AbsolutePath == "/" &&
        string.IsNullOrEmpty(origin.Query) && string.IsNullOrEmpty(origin.Fragment) &&
        string.Equals(origin.Host, context.Request.Host.Host, StringComparison.OrdinalIgnoreCase) &&
        origin.Port == (context.Request.Host.Port ?? 443);
}
