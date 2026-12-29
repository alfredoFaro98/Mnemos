using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Mnemos.Services;
namespace Mnemos.Components;

/// <summary>Base delle pagine interattive: utente corrente e gestione uniforme degli errori.</summary>
public abstract class AppPage : ComponentBase
{
    // Senza prerender i dati si caricano una volta sola e i moduli non perdono ciò che si sta scrivendo.
    public static readonly InteractiveServerRenderMode Interactive = new(prerender: false);

    [Inject] protected IMnemosStore Store { get; set; } = null!;
    [Inject] private ILogger<AppPage> Logger { get; set; } = null!;
    [CascadingParameter] private Task<AuthenticationState> Authentication { get; set; } = null!;
    [Inject] protected LibraryChanges Changes { get; set; } = null!;
    protected int UserId { get; private set; }
    protected string? Error { get; set; }
    protected string? Message { get; set; }
    protected bool Busy { get; private set; }

    protected override async Task OnInitializedAsync()
    {
        UserId = int.Parse((await Authentication).User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        loadedKey = RouteKey;
        await RunAsync(LoadAsync);
    }

    /// <summary>Il parametro dell'indirizzo da cui dipendono i dati: se cambia, la pagina si ricarica.</summary>
    protected virtual int? RouteKey => null;
    private int? loadedKey;
    protected override async Task OnParametersSetAsync()
    {
        if (loadedKey == RouteKey) return;
        loadedKey = RouteKey;
        await RunAsync(LoadAsync);
    }

    protected virtual Task LoadAsync() => Task.CompletedTask;

    protected async Task<bool> RunAsync(Func<Task> action)
    {
        if (Busy) return false;
        (Busy, Error, Message) = (true, null, null);
        try { await action(); return true; }
        catch (UserException ex) { Error = ex.Message; }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Operazione non riuscita");
            Error = "Operazione non riuscita. Controlla che SQL Server sia attivo e riprova.";
        }
        finally { Busy = false; }
        return false;
    }
}
