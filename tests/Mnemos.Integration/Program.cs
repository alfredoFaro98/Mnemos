// Prova schema e stored procedure su un database temporaneo, che viene eliminato alla fine.
// Il database Mnemos non viene toccato. Serve il permesso di creare database.
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Mnemos.Services;

var server = args.FirstOrDefault() ?? "localhost";
var database = "Mnemos_Test_" + Guid.NewGuid().ToString("N");
var connection = new SqlConnectionStringBuilder { DataSource = server, InitialCatalog = database, IntegratedSecurity = true, TrustServerCertificate = true }.ConnectionString;
var passed = 0;
try
{
    await DatabaseMigrator.RunAsync(connection, NullLogger.Instance);
    await DatabaseMigrator.RunAsync(connection, NullLogger.Instance);
    Check(true, "schema creato, secondo avvio senza effetti");

    IMnemosStore store = new SqlMnemosStore(new ConfigurationBuilder().AddInMemoryCollection([new("ConnectionStrings:Mnemos", connection)]).Build());
    var accounts = new Accounts(store);
    await accounts.CreateAsync("alfa", "Alfa", "password-di-prova", true, firstOnly: true);
    await Fails(() => accounts.CreateAsync("beta", "Beta", "password-di-prova", true, firstOnly: true), "un solo primo amministratore");
    await accounts.CreateAsync("beta", "Beta", "password-di-prova", false);
    await Fails(() => accounts.CreateAsync("beta", "Beta", "password-di-prova", false), "nome utente univoco");
    var a = (await store.GetUserAsync("alfa"))!;
    var b = (await store.GetUserAsync("beta"))!;
    Check(a.IsAdmin && !b.IsAdmin && (await store.ListUsersAsync()).Count == 2, "utenti");
    Check(await accounts.SignInAsync("alfa", "password-di-prova") is not null, "accesso");
    for (var i = 0; i < 5; i++) await accounts.SignInAsync("beta", "errata");
    Check(await accounts.SignInAsync("beta", "password-di-prova") is null, "blocco dopo cinque errori");
    await accounts.ResetPasswordAsync(b.Id, "password-cambiata");
    Check(await accounts.SignInAsync("beta", "password-cambiata") is not null, "password reimpostata e blocco rimosso");
    await Fails(() => store.SetActiveAsync(a.Id, false), "amministratore non disattivabile");

    var deck = await store.SaveDeckAsync(a.Id, 0, "Reti", null, 2);
    await Fails(() => store.SaveDeckAsync(a.Id, 0, "Reti", null, 2), "nome del mazzo univoco per utente");
    for (var i = 1; i <= 3; i++) await store.SaveCardAsync(a.Id, 0, deck, $"Domanda {i} 100%", $"Risposta {i}", "tag");
    Check(await store.GetDeckAsync(a.Id, deck) is { Total: 3, Due: 0, New: 2 }, "limite di carte nuove");
    Check((await store.ListCardsAsync(a.Id, deck, "2 100%", 1)).Total == 1 && (await store.ListCardsAsync(a.Id, null, "_", 1)).Total == 0, "ricerca letterale");
    Check((await store.ListCardsAsync(a.Id, null, null, 2, 2)) is { Total: 3, Items.Count: 1 }, "paginazione");

    Check(await store.GetDeckAsync(b.Id, deck) is null && (await store.ListCardsAsync(b.Id, deck, null, 1)).Total == 0 && await store.NextCardAsync(b.Id, deck, 9) is null, "un utente non legge i dati di un altro");
    await Fails(() => store.SaveCardAsync(b.Id, 0, deck, "x", "y", null), "un utente non scrive nei mazzi di un altro");
    await Fails(() => store.DeleteDeckAsync(b.Id, deck), "un utente non elimina i mazzi di un altro");

    var first = (await store.NextCardAsync(a.Id, deck, 2))!;
    var easy = Fsrs.Review(first.Memory, Rating.Easy, DateTime.UtcNow);
    await store.SaveReviewAsync(a.Id, first, Rating.Easy, easy, 1200);
    await Fails(() => store.SaveReviewAsync(a.Id, first, Rating.Easy, easy, 1200), "doppio clic ignorato");
    Check(await store.GetDeckAsync(a.Id, deck) is { Due: 0, New: 1 }, "carta rimandata e nuove di oggi scalate");
    var second = (await store.NextCardAsync(a.Id, deck, 1))!;
    Check(second.Id != first.Id && second.Memory is null, "carta successiva");
    var again = Fsrs.Review(null, Rating.Again, DateTime.UtcNow.AddMinutes(-2));
    await store.SaveReviewAsync(a.Id, second, Rating.Again, again, 900);
    var back = await store.NextCardAsync(a.Id, deck, 0);
    Check(back?.Id == second.Id && back.Reps == 1 && back.Memory == again, "ritorno della carta sbagliata, memoria riletta identica");

    await store.DeleteCardAsync(a.Id, first.Id);
    await store.DeleteDeckAsync(a.Id, deck);
    Check((await store.ListDecksAsync(a.Id)).Count == 0, "eliminazione con i progressi");
    Console.WriteLine($"\nTutto a posto: {passed} verifiche superate.");
    return 0;
}
catch (Exception ex) { Console.Error.WriteLine($"\nERRORE dopo {passed} verifiche: {ex}"); return 1; }
finally
{
    SqlConnection.ClearAllPools();
    try
    {
        await using var c = new SqlConnection(new SqlConnectionStringBuilder(connection) { InitialCatalog = "master" }.ConnectionString);
        await c.OpenAsync();
        await using var drop = new SqlCommand($"IF DB_ID(N'{database}') IS NOT NULL BEGIN ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}]; END", c);
        await drop.ExecuteNonQueryAsync();
    }
    catch (Exception ex) { Console.Error.WriteLine($"Database temporaneo {database} non rimosso: {ex.Message}"); }
}

void Check(bool ok, string name) { if (!ok) throw new Exception("Verifica fallita: " + name); passed++; Console.WriteLine("ok  " + name); }
async Task Fails(Func<Task> action, string name)
{
    try { await action(); } catch (UserException) { Check(true, name); return; }
    Check(false, name);
}
