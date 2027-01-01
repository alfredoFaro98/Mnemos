using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;

/// <summary>
/// Accesso alle app della suite con l'account di Apollo. Utenti, password, livelli e abilitazioni stanno in Apollo;
/// qui ogni persona ha solo la riga a cui appartengono i suoi dati, collegata con ApolloId.
/// Il file è uguale in tutte le app collegate: cambia solo dove si salvano gli utenti, cioè ISuiteUserStore.
/// </summary>
public sealed class SuiteUser
{
    public int Id { get; set; }
    /// <summary>L'account di Apollo. Vuoto per gli utenti nati prima, finché non si collegano al primo accesso.</summary>
    public Guid? ApolloId { get; set; }
    public string UserName { get; set; } = "";
    public string DisplayName { get; set; } = "";
    /// <summary>Password di prima del collegamento: serve una volta sola, per dimostrare che l'utente è proprio suo.</summary>
    public string PasswordHash { get; set; } = "";
    public bool IsAdmin { get; set; }
    public bool IsActive { get; set; } = true;
    public int FailedCount { get; set; }
    public DateTime? LockedUntilUtc { get; set; }
    public Guid SecurityStamp { get; set; } = Guid.NewGuid();
    public bool MustChangePassword { get; set; }
    public DateTime? LastLoginUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public interface ISuiteUserStore
{
    Task<SuiteUser?> FindAsync(int id);
    Task<IReadOnlyList<SuiteUser>> ListAsync();
    /// <summary>Con first crea l'utente solo se non ce ne sono altri e gli assegna i dati già presenti nell'app.</summary>
    Task<SuiteUser> CreateAsync(SuiteUser user, bool first);
    Task UpdateAsync(int id, Action<SuiteUser> change);
}

/// <summary>Errore da mostrare così com'è a chi usa l'app.</summary>
public sealed class SuiteUserException(string message) : Exception(message);

/// <param name="AppId">Id dell'app nella configurazione di Apollo.</param>
/// <param name="Head">Fogli di stile e script del tema da mettere nelle pagine di accesso.</param>
/// <param name="DataNote">Cosa riceve il primo utente, per esempio "I documenti già in archivio passeranno a te."</param>
/// <param name="Shared">I dati sono in comune tra tutti: al primo accesso non c'è niente da chiedere.</param>
public sealed record SuiteAccountsOptions(string AppId, string Name, string Head, string DataNote, bool Shared = false);

public sealed record ApolloIdentity(Guid Id, string UserName, string DisplayName, bool IsAdmin, string Session);

/// <summary>Le domande che l'app fa ad Apollo, con la propria chiave.</summary>
public sealed class ApolloGate(SuiteAccountsOptions options, IConfiguration configuration, ILogger<ApolloGate> logger)
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(30);
    private readonly HttpClient http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5), AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(4) };
    private readonly ConcurrentDictionary<string, (DateTime At, Guid Id, bool IsAdmin, bool Valid)> checks = new();
    private sealed record CheckReply(bool Valid, Guid? Id, bool IsAdmin);

    /// <summary>Indirizzo di Apollo per il browser. Apollo:InternalUrl serve se l'app lo raggiunge da un'altra parte.</summary>
    public string Url { get; } = (configuration["Apollo:Url"] ?? "http://localhost:5050").TrimEnd('/');
    private readonly string? remoteUrl = configuration["Apollo:RemoteUrl"]?.TrimEnd('/');
    public string UrlFor(HostString host) => Uri.TryCreate("http://" + host.ToUriComponent(), UriKind.Absolute, out var address) &&
        !address.IsLoopback && Uri.TryCreate(remoteUrl, UriKind.Absolute, out var remote) && remote.Scheme == "https" &&
        !remote.IsLoopback && string.IsNullOrEmpty(remote.UserInfo) && remote.AbsolutePath == "/" &&
        string.IsNullOrEmpty(remote.Query) && string.IsNullOrEmpty(remote.Fragment) ? remoteUrl! : Url;
    private readonly string internalUrl = (configuration["Apollo:InternalUrl"] ?? configuration["Apollo:Url"] ?? "http://localhost:5050").TrimEnd('/');
    private readonly string keyFile = configuration["Apollo:KeyFile"] ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Apollo", "accessi", options.AppId + ".key");

    public async Task<bool> IsUpAsync()
    {
        try { using var reply = await http.GetAsync(internalUrl + "/api/accessi/stato"); return reply.IsSuccessStatusCode; }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException) { return false; }
    }

    public async Task<ApolloIdentity?> RedeemAsync(string code)
    {
        using var reply = await SendAsync("codice", new { App = options.AppId, Code = code });
        return reply.IsSuccessStatusCode ? await reply.Content.ReadFromJsonAsync<ApolloIdentity>() : null;
    }

    /// <summary>Se l'accesso di Apollo vale ancora per questa app. Con Apollo spento chi è già dentro continua a lavorare.</summary>
    public async Task<bool> IsValidAsync(string session, Guid apolloId, bool isAdmin)
    {
        if (!checks.TryGetValue(session, out var check) || check.At < DateTime.UtcNow - CheckEvery)
        {
            try
            {
                using var reply = await SendAsync("verifica", new { App = options.AppId, Session = session });
                if ((int)reply.StatusCode >= 500) throw new HttpRequestException($"Apollo ha risposto {(int)reply.StatusCode}.");
                var body = reply.IsSuccessStatusCode ? await reply.Content.ReadFromJsonAsync<CheckReply>() : null;
                check = (DateTime.UtcNow, body?.Id ?? Guid.Empty, body?.IsAdmin == true, body?.Valid == true);
            }
            catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
            {
                logger.LogWarning("Apollo non risponde: gli accessi già aperti restano validi. {Message}", error.Message);
                check = (DateTime.UtcNow, apolloId, isAdmin, true);
            }
            foreach (var old in checks.Where(c => c.Value.At < DateTime.UtcNow.AddHours(-1))) checks.TryRemove(old.Key, out _);
            checks[session] = check;
        }
        return check.Valid && check.Id == apolloId && check.IsAdmin == isAdmin;
    }
    public void Forget(string session) => checks.TryRemove(session, out _);

    /// <summary>Una richiesta di Apollo per conto di un suo utente, per i riquadri della home. Vuoto se la chiave non è giusta.</summary>
    public async Task<Guid?> CallerAsync(HttpContext context)
    {
        if (!File.Exists(keyFile)) return null;
        var expected = Encoding.UTF8.GetBytes((await File.ReadAllTextAsync(keyFile)).Trim());
        var received = Encoding.UTF8.GetBytes(context.Request.Headers["X-Apollo-Key"].ToString());
        return expected.Length > 0 && CryptographicOperations.FixedTimeEquals(received, expected) && Guid.TryParse(context.Request.Headers["X-Apollo-User"], out var id) ? id : null;
    }

    private async Task<HttpResponseMessage> SendAsync(string path, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{internalUrl}/api/accessi/{path}") { Content = JsonContent.Create(body) };
        // Si rilegge ogni volta: il file nasce al primo avvio di Apollo, che può venire dopo quello dell'app.
        if (File.Exists(keyFile)) request.Headers.TryAddWithoutValidation("X-Apollo-Key", (await File.ReadAllTextAsync(keyFile)).Trim());
        else logger.LogWarning("Manca la chiave di Apollo: {File}", keyFile);
        return await http.SendAsync(request);
    }
}

public static class SuiteAccounts
{
    private const string SessionClaim = "apollo-sessione", IdClaim = "apollo-id";
    private static readonly PasswordHasher<string> Hasher = new();
    private static readonly string DummyHash = Hasher.HashPassword("", Guid.NewGuid().ToString());
    // Un accesso alla volta: niente utenti doppi e il limite dei tentativi vale anche con richieste contemporanee.
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly ConcurrentDictionary<string, (ApolloIdentity Who, string Back, DateTime Expires)> Waiting = new();

    public static int UserId(this ClaimsPrincipal user) => int.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public static void AddSuiteAccounts(this WebApplicationBuilder builder, SuiteAccountsOptions options)
    {
        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton<ApolloGate>();
        // Nomi distinti: su localhost i cookie sono comuni a tutte le porte.
        builder.Services.AddAntiforgery(o => o.Cookie.Name = options.Name + ".Antiforgery");
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
        {
            o.Cookie.Name = options.Name + ".Auth";
            o.LoginPath = "/accedi";
            o.ExpireTimeSpan = TimeSpan.FromDays(30);
            o.SlidingExpiration = true;
            o.Events.OnValidatePrincipal = async c =>
            {
                if (await IsCurrentAsync(c.HttpContext.RequestServices, c.Principal!)) return;
                c.RejectPrincipal();
                await c.HttpContext.SignOutAsync();
            };
            o.Events.OnRedirectToLogin = c =>
            {
                if (IsPage(c.Request)) c.Response.Redirect(c.RedirectUri); else c.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
            o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
        });
        // Ogni indirizzo richiede l'accesso, salvo quelli segnati AllowAnonymous.
        builder.Services.AddAuthorizationBuilder().SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
    }

    /// <summary>Da chiamare prima dei file statici; UseAuthorization va subito dopo i file statici.</summary>
    public static void UseSuiteAccounts(this WebApplication app)
    {
        app.UseAuthentication();
        app.Use(async (context, next) =>
        {
            if (context.Request.Path == "/" || context.Request.Path == "/index.html")
            {
                if (context.User.Identity?.IsAuthenticated != true) { context.Response.Redirect("/accedi"); return; }
                context.Response.Headers.CacheControl = "no-store";
            }
            await next();
        });
    }

    public static void MapSuiteAccounts(this WebApplication app)
    {
        string StateCookie(HttpContext http) => http.RequestServices.GetRequiredService<SuiteAccountsOptions>().Name + ".Accesso";
        CookieOptions Short(HttpContext http) => new() { HttpOnly = true, SameSite = SameSiteMode.Lax, Secure = http.Request.IsHttps, MaxAge = TimeSpan.FromMinutes(10), Path = "/" };

        app.MapGet("/accedi", async (HttpContext http, ApolloGate apollo, SuiteAccountsOptions options, string? returnUrl) =>
        {
            var back = IsLocal(returnUrl) ? returnUrl! : "/";
            if (http.User.Identity?.IsAuthenticated == true) return Results.LocalRedirect(back);
            if (!await apollo.IsUpAsync())
                return Page(http, "Apollo è spento", $"""
                    <h1>Apollo è spento</h1>
                    <p class="access-quiet">L'accesso a {E(options.Name)} passa da Apollo, che ora non risponde. Avvialo e riprova.</p>
                    <div class="access-links"><a href="/accedi?returnUrl={E(Uri.EscapeDataString(back))}">Riprova</a></div>
                    """, 503);
            var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            http.Response.Cookies.Append(StateCookie(http), state + back, Short(http));
            http.Response.Headers.CacheControl = "no-store";
            return Results.Redirect($"{apollo.UrlFor(http.Request.Host)}/entra?app={options.AppId}&state={state}");
        }).AllowAnonymous();

        // Ritorno da Apollo. Il codice vale solo nel browser da cui è partito l'accesso.
        app.MapGet("/account/apollo", async (HttpContext http, ApolloGate apollo, SuiteAccountsOptions options, ISuiteUserStore store, string? code, string? state) =>
        {
            var saved = http.Request.Cookies[StateCookie(http)] ?? "";
            http.Response.Cookies.Delete(StateCookie(http));
            if (state is not { Length: 32 } || code is null || saved.Length <= 32 || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(saved[..32]), Encoding.UTF8.GetBytes(state))) return Retry(http);
            var back = IsLocal(saved[32..]) ? saved[32..] : "/";
            ApolloIdentity? who;
            try { who = await apollo.RedeemAsync(code); }
            catch (Exception error) when (error is HttpRequestException or TaskCanceledException) { who = null; }
            if (who is null) return Retry(http);

            await Gate.WaitAsync();
            try
            {
                var users = await store.ListAsync();
                if (users.SingleOrDefault(u => u.ApolloId == who.Id) is { } user) { await EnterAsync(http, store, users, user, who); return Results.LocalRedirect(back); }
                // Con i dati in comune non c'è niente di personale da ritrovare: si riusa la riga con lo stesso nome, o se ne crea una.
                if (options.Shared)
                {
                    if (users.FirstOrDefault(u => u.ApolloId is null && u.UserName.Equals(who.UserName, StringComparison.OrdinalIgnoreCase)) is { } same) await EnterAsync(http, store, users, same, who);
                    else await CreateAsync(http, store, users, who);
                    return Results.LocalRedirect(back);
                }
                // Con utenti già collegati e nessuno in sospeso non c'è niente da chiedere: si parte con dati vuoti.
                if (users.Count > 0 && users.All(u => u.ApolloId is not null)) { await CreateAsync(http, store, users, who); return Results.LocalRedirect(back); }
            }
            finally { Gate.Release(); }
            foreach (var old in Waiting.Where(w => w.Value.Expires < DateTime.UtcNow)) Waiting.TryRemove(old.Key, out _);
            var ticket = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            Waiting[ticket] = (who, back, DateTime.UtcNow.AddMinutes(10));
            http.Response.Cookies.Append(StateCookie(http), ticket, Short(http));
            return Results.Redirect("/collega");
        }).AllowAnonymous();

        // Solo la prima volta: a chi appartengono i dati nati prima del collegamento ad Apollo?
        app.MapGet("/collega", async (HttpContext http, ISuiteUserStore store, SuiteAccountsOptions options, string? errore) =>
        {
            if (Ticket(http) is not { } waiting) return Results.Redirect("/accedi");
            var name = E(options.Name);
            var users = await store.ListAsync();
            if (users.Count == 0)
                return waiting.Who.IsAdmin
                    ? Page(http, "Primo accesso", $"""
                        <h1>Primo accesso a {name}</h1><p class="access-quiet">Ciao {E(waiting.Who.DisplayName)}, qui non c'è ancora nessun utente. {E(options.DataNote)}</p>{Error(errore)}
                        <form method="post" action="/account/collega/nuovo">{Token(http)}<button class="access-primary">Continua</button></form>
                        """)
                    : Page(http, "Non ancora pronta", $"<h1>{name} non è ancora pronta</h1><p class=\"access-quiet\">La prima volta deve entrare un utente di primo livello. Riprova dopo di lui.</p>{Home(http)}", 403);
            var same = users.FirstOrDefault(u => u.ApolloId is null && u.UserName.Equals(waiting.Who.UserName, StringComparison.OrdinalIgnoreCase));
            var fromZero = $"""
                <details class="access-user"><summary><strong>Non avevo un account qui</strong></summary><form method="post" action="/account/collega/nuovo">{Token(http)}
                <p class="access-quiet">Comincerai senza nessun dato in {name}. Dopo non potrai più collegare un vecchio utente.</p>
                <label class="access-check"><input type="checkbox" name="conferma" required>Confermo, comincio da zero</label><button>Comincia da zero</button></form></details>{Home(http)}
                """;
            var password = $"""
                <form method="post" action="/account/collega">{Token(http)}
                <label>Nome utente in {name}<input name="userName" value="{E(same?.UserName)}" required maxlength="60" autocomplete="off" autocapitalize="none"></label>
                <label>Password in {name}<input type="password" name="password" required autocomplete="current-password"></label>
                <button class="access-primary">Collega</button></form>
                """;
            if (OldAdmin(users, waiting.Who) is { } old)
                return Page(http, "Collega il tuo account", $"""
                    <h1>È tuo questo utente di {name}?</h1>
                    <p class="access-quiet">Ora si entra con l'account di Apollo. Qui c'è ancora l'amministratore di prima, <strong>{E(old.DisplayName)}</strong> ({E(old.UserName)}). Se sei tu, collegalo e ritrovi tutto quello che avevi: la vecchia password non serve.</p>{Error(errore)}
                    <form method="post" action="/account/collega/mio">{Token(http)}<input type="hidden" name="id" value="{old.Id}"><button class="access-primary">Sì, è il mio</button></form>
                    {(users.Count(u => u.ApolloId is null) > 1 ? $"<details class=\"access-user\"><summary><strong>No, ne avevo un altro</strong></summary>{password}</details>" : "")}{fromZero}
                    """);
            return Page(http, "Collega il tuo account", $"""
                <h1>Hai già un account in {name}?</h1>
                <p class="access-quiet">Ora si entra con l'account di Apollo. Se qui avevi già un utente, scrivi un'ultima volta i suoi dati: ritrovi tutto quello che avevi.</p>{Error(errore)}{password}{fromZero}
                """);
        }).AllowAnonymous();

        app.MapPost("/account/collega", (HttpContext http, ISuiteUserStore store) => FormAsync(http, async (form, waiting) =>
        {
            var users = await store.ListAsync();
            var name = form["userName"].ToString().Trim();
            var user = users.FirstOrDefault(u => u.ApolloId is null && u.UserName.Equals(name, StringComparison.OrdinalIgnoreCase));
            var valid = Hasher.VerifyHashedPassword("", user is { PasswordHash.Length: > 0 } ? user.PasswordHash : DummyHash, form["password"].ToString()) != PasswordVerificationResult.Failed;
            if (user is not null && !(user.LockedUntilUtc > DateTime.UtcNow))
            {
                if (valid) { await EnterAsync(http, store, users, user, waiting.Who); return; }
                await store.UpdateAsync(user.Id, u => { if (++u.FailedCount >= 5) { u.FailedCount = 0; u.LockedUntilUtc = DateTime.UtcNow.AddMinutes(15); } });
            }
            throw new SuiteUserException("Nome utente o password non corretti. Dopo cinque tentativi errati bisogna aspettare 15 minuti.");
        })).AllowAnonymous();

        app.MapPost("/account/collega/mio", (HttpContext http, ISuiteUserStore store) => FormAsync(http, async (form, waiting) =>
        {
            var users = await store.ListAsync();
            if (users.Any(u => u.ApolloId == waiting.Who.Id)) return;
            if (OldAdmin(users, waiting.Who) is not { } old || form["id"] != old.Id.ToString()) throw new SuiteUserException("Questo utente non si può più collegare così. Usa nome e password.");
            await EnterAsync(http, store, users, old, waiting.Who);
        })).AllowAnonymous();

        app.MapPost("/account/collega/nuovo", (HttpContext http, ISuiteUserStore store) => FormAsync(http, async (form, waiting) =>
        {
            var users = await store.ListAsync();
            if (users.Count == 0 && !waiting.Who.IsAdmin) throw new SuiteUserException("La prima volta deve entrare un utente di primo livello.");
            if (users.Count > 0 && !form.ContainsKey("conferma")) throw new SuiteUserException("Spunta la conferma per cominciare da zero.");
            if (users.Any(u => u.ApolloId == waiting.Who.Id)) return;
            await CreateAsync(http, store, users, waiting.Who);
        })).AllowAnonymous();

        // Password, utenti e uscita si gestiscono in Apollo.
        app.MapGet("/apollo", (HttpContext http, ApolloGate apollo) => Results.Redirect(apollo.UrlFor(http.Request.Host))).AllowAnonymous();
        app.MapGet("/account", (HttpContext http, ApolloGate apollo) => Results.Redirect(apollo.UrlFor(http.Request.Host) + "/account")).AllowAnonymous();
        app.MapGet("/utenti", (HttpContext http, ApolloGate apollo) => Results.Redirect(apollo.UrlFor(http.Request.Host) + "/utenti")).AllowAnonymous();
        app.MapGet("/configura", () => Results.Redirect("/accedi")).AllowAnonymous();
    }

    /// <summary>Regola che ogni archivio applica prima di salvare.</summary>
    public static void Validate(IEnumerable<SuiteUser> users)
    {
        if (users.GroupBy(u => u.UserName, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1)) throw new SuiteUserException("Nome utente già in uso.");
    }

    /// <summary>Falso se l'accesso è stato chiuso in Apollo, o se nel frattempo sono cambiati livello o abilitazione.</summary>
    public static async Task<bool> IsCurrentAsync(IServiceProvider services, ClaimsPrincipal principal) =>
        int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
        && Guid.TryParse(principal.FindFirstValue(IdClaim), out var apolloId) && principal.FindFirstValue(SessionClaim) is { } session
        && await services.GetRequiredService<ApolloGate>().IsValidAsync(session, apolloId, principal.IsInRole("Admin"))
        && await services.GetRequiredService<ISuiteUserStore>().FindAsync(id) is { } user && user.ApolloId == apolloId;

    /// <summary>
    /// L'amministratore di prima, che chi è di primo livello collega senza password: gestisce già il server e può averla dimenticata.
    /// Gli altri utenti vecchi no, perché i loro dati sono di qualcun altro; e nemmeno se gli amministratori sono più d'uno.
    /// </summary>
    private static SuiteUser? OldAdmin(IReadOnlyList<SuiteUser> users, ApolloIdentity who) =>
        who.IsAdmin && users.Where(u => u.ApolloId is null && u.IsAdmin).Take(2).ToList() is [var only] ? only : null;

    private static async Task CreateAsync(HttpContext http, ISuiteUserStore store, IReadOnlyList<SuiteUser> users, ApolloIdentity who)
    {
        var user = new SuiteUser { ApolloId = who.Id, UserName = FreeName(users, null, who.UserName), DisplayName = who.DisplayName, IsAdmin = who.IsAdmin };
        await EnterAsync(http, store, users, await store.CreateAsync(user, first: users.Count == 0), who);
    }

    /// <summary>Allinea l'utente ad Apollo e apre l'accesso.</summary>
    private static async Task EnterAsync(HttpContext http, ISuiteUserStore store, IReadOnlyList<SuiteUser> users, SuiteUser user, ApolloIdentity who)
    {
        var name = FreeName(users, user.Id, who.UserName);
        await store.UpdateAsync(user.Id, u =>
        {
            (u.ApolloId, u.UserName, u.DisplayName, u.IsAdmin, u.IsActive, u.LastLoginUtc) = (who.Id, name, who.DisplayName, who.IsAdmin, true, DateTime.UtcNow);
            (u.PasswordHash, u.MustChangePassword, u.FailedCount, u.LockedUntilUtc) = ("", false, 0, null);
        });
        http.RequestServices.GetRequiredService<ApolloGate>().Forget(who.Session);
        List<Claim> claims = [new(ClaimTypes.NameIdentifier, user.Id.ToString()), new(ClaimTypes.Name, who.DisplayName), new(IdClaim, who.Id.ToString()), new(SessionClaim, who.Session)];
        if (who.IsAdmin) claims.Add(new(ClaimTypes.Role, "Admin"));
        await http.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)), new() { IsPersistent = true });
    }

    /// <summary>Il nome di Apollo, con un numero se qui lo usa già un'altra persona: serve solo a distinguere le righe.</summary>
    private static string FreeName(IReadOnlyList<SuiteUser> users, int? id, string name)
    {
        string Candidate(int n) => n == 1 ? name : name[..Math.Min(name.Length, 55)] + "-" + n;
        return Enumerable.Range(1, users.Count + 1).Select(Candidate).First(c => !users.Any(u => u.Id != id && u.UserName.Equals(c, StringComparison.OrdinalIgnoreCase)));
    }

    private static (ApolloIdentity Who, string Back, DateTime Expires)? Ticket(HttpContext http) =>
        http.Request.Cookies[http.RequestServices.GetRequiredService<SuiteAccountsOptions>().Name + ".Accesso"] is { } id && Waiting.TryGetValue(id, out var waiting) && waiting.Expires > DateTime.UtcNow ? waiting : null;

    /// <summary>Controlla il token del modulo e l'accesso in sospeso, esegue l'azione e apre l'app.</summary>
    private static async Task<IResult> FormAsync(HttpContext http, Func<IFormCollection, (ApolloIdentity Who, string Back, DateTime Expires), Task> action)
    {
        try { await http.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(http); }
        catch (AntiforgeryValidationException) { return Results.LocalRedirect("/collega?errore=" + Uri.EscapeDataString("La pagina era aperta da troppo tempo. Riprova.")); }
        if (Ticket(http) is not { } waiting) return Results.Redirect("/accedi");
        await Gate.WaitAsync();
        try
        {
            await action(await http.Request.ReadFormAsync(), waiting);
            var cookie = http.RequestServices.GetRequiredService<SuiteAccountsOptions>().Name + ".Accesso";
            Waiting.TryRemove(http.Request.Cookies[cookie]!, out _);
            http.Response.Cookies.Delete(cookie);
            return Results.LocalRedirect(waiting.Back);
        }
        catch (SuiteUserException error) { return Results.LocalRedirect("/collega?errore=" + Uri.EscapeDataString(error.Message)); }
        finally { Gate.Release(); }
    }

    private static IResult Retry(HttpContext http) => Page(http, "Accesso non completato", $"<h1>Accesso non completato</h1><p class=\"access-quiet\">È passato troppo tempo, oppure Apollo si è riavviato nel frattempo. Di solito basta riprovare.</p><div class=\"access-links\"><a href=\"/accedi\">Riprova</a>{HomeLink(http)}</div>", 400);
    private static bool IsPage(HttpRequest request) => HttpMethods.IsGet(request.Method) && request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase);
    private static bool IsLocal(string? url) => url is ['/', ..] && !url.StartsWith("//") && !url.StartsWith("/\\") && !url.Any(char.IsControl) && url.Length < 1000;
    private static string E(string? value) => HtmlEncoder.Default.Encode(value ?? "");
    private static string Error(string? text) => text is null ? "" : $"<p class=\"access-notice access-error\" role=\"alert\">{E(text)}</p>";
    private static string HomeLink(HttpContext http) => $"<a href=\"{E(http.RequestServices.GetRequiredService<ApolloGate>().UrlFor(http.Request.Host))}\">← Torna ad Apollo</a>";
    private static string Home(HttpContext http) => $"<div class=\"access-links\">{HomeLink(http)}</div>";
    private static string Token(HttpContext http)
    {
        var tokens = http.RequestServices.GetRequiredService<IAntiforgery>().GetAndStoreTokens(http);
        return $"<input type=\"hidden\" name=\"{tokens.FormFieldName}\" value=\"{E(tokens.RequestToken)}\">";
    }

    private static IResult Page(HttpContext http, string title, string body, int status = 200)
    {
        var options = http.RequestServices.GetRequiredService<SuiteAccountsOptions>();
        http.Response.Headers.CacheControl = "no-store";
        return Results.Content($"""
            <!doctype html><html lang="it"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>{E(options.Name)} · {E(title)}</title><link rel="icon" type="image/svg+xml" href="/favicon.svg">{options.Head}<link rel="stylesheet" href="/access.css?v=1"></head>
            <body class="access"><main><img src="/favicon.svg" alt="" width="44" height="44">{body}</main></body></html>
            """, "text/html; charset=utf-8", statusCode: status);
    }
}
