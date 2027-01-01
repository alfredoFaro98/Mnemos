using System.Diagnostics;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.WebUtilities;

/// <summary>
/// Pagine di errore comuni della suite (400, 403, 404, 500, 503…). Copia distribuita da Apollo: si modifica in ui-kit/dotnet.
/// Risponde solo a chi apre una pagina: le chiamate dei componenti e le risposte che hanno già un contenuto restano com'erano.
/// La pagina non usa database, layout o componenti, così si vede anche quando il resto dell'app non parte.
/// </summary>
public static class SuiteErrors
{
    /// <param name="themeKey">Chiave di localStorage in cui l'app salva il tema.</param>
    /// <param name="defaultTheme">Tema dell'app quando non c'è una scelta: light, dark o system.</param>
    public static WebApplication UseSuiteErrors(this WebApplication app, string name, string themeKey, string defaultTheme = "light")
    {
        app.Use(async (context, next) =>
        {
            if (!context.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase)) { await next(context); return; }
            Exception? error = null;
            try { await next(context); }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { return; }
            catch (Exception exception) when (!context.Response.HasStarted)
            {
                error = exception;
                app.Logger.LogError(exception, "Errore non gestito su {Method} {Path}", context.Request.Method, context.Request.Path);
                context.Response.Clear();
                context.Response.StatusCode = exception is BadHttpRequestException bad ? bad.StatusCode : StatusCodes.Status500InternalServerError;
            }
            var response = context.Response;
            if (response.StatusCode < 400 || response.HasStarted || response.ContentLength is > 0 || !string.IsNullOrEmpty(response.ContentType)) return;
            var html = Page(name, themeKey, defaultTheme, response.StatusCode, context, app.Environment.IsDevelopment() ? error : null);
            response.ContentLength = null;
            response.ContentType = "text/html; charset=utf-8";
            response.Headers.CacheControl = "no-store";
            response.Headers.ContentSecurityPolicy = "default-src 'self'; style-src 'self' 'unsafe-inline'; script-src 'unsafe-inline'; img-src 'self' data:; base-uri 'none'; form-action 'none'";
            if (!HttpMethods.IsHead(context.Request.Method)) await response.WriteAsync(html);
        });
        return app;
    }

    private static (string Title, string Text) Message(int status) => status switch
    {
        400 => ("Richiesta non valida", "I dati inviati non sono completi, oppure la pagina era aperta da troppo tempo. Torna indietro, ricaricala e riprova."),
        401 => ("Serve l'accesso", "Per aprire questa pagina devi prima entrare con il tuo account."),
        403 => ("Accesso non consentito", "Non puoi aprire questa pagina. Le app si aprono solo dal computer su cui sono installate e, dove ci sono gli account, ognuno vede le sue cose."),
        404 => ("Pagina non trovata", "L'indirizzo è sbagliato, oppure quello che cercavi è stato spostato o eliminato."),
        405 => ("Azione non disponibile", "Questo indirizzo esiste, ma non si può aprire in questo modo."),
        408 => ("Tempo scaduto", "La richiesta ci ha messo troppo. Riprova."),
        409 => ("Dati cambiati nel frattempo", "Qualcosa è stato modificato mentre lavoravi. Ricarica la pagina e riprova."),
        413 => ("File troppo grande", "Il file supera la dimensione accettata. Scegline uno più piccolo."),
        415 => ("Formato non accettato", "Questo tipo di file non si può usare qui."),
        429 => ("Troppe richieste", "Aspetta qualche secondo e riprova."),
        502 or 504 => ("Servizio che non risponde", "Un servizio usato da questa app non ha risposto. Riprova tra poco."),
        503 => ("App non ancora pronta", "Si sta avviando, oppure il suo database non risponde. Aspetta qualche secondo e riprova."),
        >= 500 => ("Qualcosa non ha funzionato", "L'errore è nell'app, non in quello che hai fatto. Riprova; se succede ancora, riavviala da Apollo."),
        _ => ("Non è stato possibile aprire la pagina", "Torna indietro e riprova.")
    };

    private static string Page(string name, string themeKey, string defaultTheme, int status, HttpContext context, Exception? error)
    {
        static string E(string? text) => HtmlEncoder.Default.Encode(text ?? "");
        static string J(string text) => System.Text.Json.JsonSerializer.Serialize(text);
        var (title, text) = Message(status);
        var address = context.Request.PathBase + context.Request.Path + context.Request.QueryString.ToString();
        // Un indirizzo che comincia con due barre porterebbe a un altro sito.
        var retry = HttpMethods.IsGet(context.Request.Method) && status is not (403 or 404 or 405) && !address.StartsWith("//") ? $"""<a class="secondary" href="{E(address)}">Riprova</a>""" : "";
        var details = status >= 500
            ? $"""<details><summary>Dettagli</summary><p>{E(ReasonPhrases.GetReasonPhrase(status))} · {E(DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss"))}</p><p>Riferimento per i log: <code>{E(Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier)}</code></p>{(error is null ? "" : $"<pre>{E($"{error.GetType().Name}: {error.Message}")}</pre>")}</details>"""
            : "";
        return $$"""
            <!DOCTYPE html>
            <html lang="it">
            <head>
            <meta charset="utf-8" /><meta name="viewport" content="width=device-width, initial-scale=1" /><meta name="robots" content="noindex" />
            <title>{{status}} · {{E(title)}} · {{E(name)}}</title>
            <link rel="icon" type="image/svg+xml" href="/favicon.svg" />
            <link rel="stylesheet" href="/suite-ui/light-tokens.css" /><link rel="stylesheet" href="/suite-ui/palettes.css" /><link rel="stylesheet" href="/suite-ui/dark-tokens.css" />
            <script>
            (() => { const root = document.documentElement; let theme = {{J(defaultTheme)}};
              try { const saved = localStorage.getItem({{J(themeKey)}}); if (saved) theme = saved[0] === '{' ? JSON.parse(saved).theme || theme : saved; const palette = localStorage.getItem('suite-palette'); if (palette) root.dataset.palette = palette; } catch {}
              root.dataset.theme = theme === 'system' ? (matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light') : theme; })();
            </script>
            <style>
            @font-face{font-family:Manrope;font-weight:400 800;font-display:swap;src:url('/suite-ui/fonts/manrope-latin.woff2') format('woff2')}
            *{box-sizing:border-box}
            body{margin:0;min-height:100vh;display:grid;place-items:center;padding:24px;background:var(--suite-page,#EDEFEC);color:var(--suite-ink,#1C2421);font:400 16px/1.55 Manrope,system-ui,sans-serif}
            main{width:100%;max-width:560px;padding:40px;background:var(--suite-surface,#fff);border:1px solid var(--suite-panel-border,#C6CDC9);border-radius:16px;box-shadow:var(--suite-panel-shadow,0 1px 3px #1c24211a)}
            .app{margin:0;font-weight:700;font-size:14px;color:var(--suite-surface-muted,#56615B)}
            .code{margin:20px 0 0;font-weight:800;font-size:72px;line-height:1;letter-spacing:-.03em;color:var(--suite-accent,#2C5545)}
            h1{margin:12px 0 0;font-size:26px;line-height:1.25;text-wrap:balance}
            .text{margin:12px 0 0;color:var(--suite-surface-muted,#56615B)}
            .address{margin:16px 0 0;font-size:14px;color:var(--suite-surface-muted,#56615B);overflow-wrap:anywhere}
            .actions{display:flex;flex-wrap:wrap;gap:10px;margin-top:28px}
            .actions a{display:inline-flex;align-items:center;min-height:44px;padding:0 18px;border:1px solid var(--suite-accent,#2C5545);border-radius:10px;font-weight:700;font-size:15px;text-decoration:none}
            .primary{background:var(--suite-accent,#2C5545);color:var(--suite-on-accent,#fff)}.primary:hover{background:var(--suite-accent-hover,#1B3A2E)}
            .actions .secondary{border-color:var(--suite-control-border,#BCC4C0);color:var(--suite-ink,#1C2421)}.secondary:hover{background:var(--suite-toolbar,#F4F6F4)}
            :is(a,summary):focus-visible{outline:2px solid var(--suite-accent,#2C5545);outline-offset:2px}
            details{margin-top:28px;padding-top:16px;border-top:1px solid var(--suite-panel-border,#C6CDC9);font-size:14px;color:var(--suite-surface-muted,#56615B)}
            summary{cursor:pointer;font-weight:700}details p{margin:10px 0 0;overflow-wrap:anywhere}pre{margin:10px 0 0;padding:12px;border-radius:8px;background:var(--suite-toolbar,#F4F6F4);color:var(--suite-ink,#1C2421);white-space:pre-wrap;overflow-wrap:anywhere}
            @media(max-width:480px){main{padding:28px 22px}.code{font-size:56px} }
            </style>
            </head>
            <body><main>
            <p class="app">{{E(name)}}</p>
            <p class="code">{{status}}</p>
            <h1>{{E(title)}}</h1>
            <p class="text">{{E(text)}}</p>
            {{(status == 404 ? $"""<p class="address">Indirizzo richiesto: {E(context.Request.Path)}</p>""" : "")}}
            <div class="actions"><a class="primary" href="/">Torna all'inizio</a>{{retry}}</div>
            {{details}}
            </main></body>
            </html>
            """;
    }
}
