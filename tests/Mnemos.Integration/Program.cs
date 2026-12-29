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
    Check((await store.GetUserAsync("beta"))!.MustChangePassword && !(await store.GetUserAsync("alfa"))!.MustChangePassword, "password provvisoria da cambiare");
    b = await accounts.ChangePasswordAsync(b.Id, "password-cambiata", "password-tutta-mia");
    Check(!b.MustChangePassword, "password personale scelta");
    await Fails(() => accounts.UpdateAsync(a.Id, "alfa", "Alfa", false, true), "resta almeno un amministratore attivo");
    await Fails(() => accounts.UpdateAsync(b.Id, "alfa", "Beta", false, true), "nome utente già usato");
    await accounts.UpdateAsync(b.Id, "beta2", "Beta", true, true);
    Check(await store.GetUserAsync("beta2") is { IsAdmin: true } promoted && promoted.SecurityStamp != b.SecurityStamp, "utente promosso, sessioni vecchie scadute");
    await accounts.UpdateAsync(b.Id, "beta", "Beta", false, true);
    await Fails(() => store.DeleteUserAsync(b.Id, a.Id), "solo un amministratore elimina");
    await Fails(() => store.DeleteUserAsync(a.Id, a.Id), "nessuno elimina sé stesso");

    var deck = await store.SaveDeckAsync(a.Id, 0, null, "Reti", null, 2);
    await Fails(() => store.SaveDeckAsync(a.Id, 0, null, "Reti", null, 2), "nome del mazzo univoco nella cartella");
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
    var again = Fsrs.Review(null, Rating.Again, DateTime.UtcNow.AddMinutes(-20));
    await store.SaveReviewAsync(a.Id, second, Rating.Again, again, 900);
    var back = await store.NextCardAsync(a.Id, deck, 0);
    Check(back?.Id == second.Id && back.Reps == 1 && back.Memory == again, "ritorno della carta sbagliata, memoria riletta identica");

    var cards = CardImport.Parse("Domanda 1 100% ; già presente\nNuova è qui ; con \"virgolette\" ; a b\nTerza ; ok").Cards;
    var added = await store.ImportAsync(a.Id, deck, null, "", null, 20, cards);
    Check(added is { Added: 2, Skipped: 1 } && added.DeckId == deck, "importazione in un mazzo esistente, doppioni saltati");
    var created = await store.ImportAsync(a.Id, 0, null, "Importato", "prova", 5, cards);
    var imported = (await store.ListCardsAsync(a.Id, created.DeckId, null, 1)).Items.Reverse().ToList();
    Check(created.Added == 3 && imported.Select(c => (c.Front, c.Back, c.Tags)).SequenceEqual(cards.Select(c => (c.Front, c.Back, c.Tags))), "nuovo mazzo importato, testo e ordine identici");
    await Fails(() => store.ImportAsync(a.Id, 0, null, "Importato", null, 5, cards), "importazione con un nome già usato");
    await Fails(() => store.ImportAsync(b.Id, deck, null, "", null, 5, cards), "un utente non importa nei mazzi di un altro");
    await store.DeleteDeckAsync(a.Id, created.DeckId);

    var subject = await store.SaveFolderAsync(a.Id, 0, null, "Informatica");
    var topic = await store.SaveFolderAsync(a.Id, 0, subject, "Reti");
    await Fails(() => store.SaveFolderAsync(a.Id, 0, null, "Informatica"), "nome della cartella univoco nello stesso livello");
    await Fails(() => store.SaveFolderAsync(a.Id, subject, topic, "Informatica"), "una cartella non entra in una sua sottocartella");
    await Fails(() => store.SaveFolderAsync(b.Id, 0, subject, "x"), "un utente non crea cartelle dentro quelle di un altro");
    await store.SaveDeckAsync(a.Id, deck, topic, "Reti", null, 2);
    var twin = await store.SaveDeckAsync(a.Id, 0, subject, "Reti", null, 2);
    var library = await Library.LoadAsync(store, a.Id);
    Check(library.DecksIn(topic).Single().Id == deck && library.DecksUnder(subject).Count() == 2 && library.PathName(topic) == "Informatica / Reti", "mazzi spostati nelle cartelle, stesso nome in cartelle diverse");
    var placed = await store.ImportAsync(a.Id, 0, topic, "Importato", null, 5, cards);
    Check((await store.GetDeckAsync(a.Id, placed.DeckId))!.FolderId == topic, "importazione in una cartella");
    await Fails(() => store.DeleteFolderAsync(a.Id, topic), "una cartella piena non si elimina");
    await Fails(() => store.DeleteFolderAsync(b.Id, topic), "un utente non elimina le cartelle di un altro");
    await store.DeleteDeckAsync(a.Id, placed.DeckId);
    await store.DeleteDeckAsync(a.Id, twin);
    await store.SaveDeckAsync(a.Id, deck, null, "Reti", null, 2);
    await store.DeleteFolderAsync(a.Id, topic);
    await store.DeleteFolderAsync(a.Id, subject);
    Check((await store.ListFoldersAsync(a.Id)).Count == 0, "cartelle vuote eliminate, mazzo di nuovo al livello principale");

    var bulk = await store.ImportAsync(a.Id, 0, null, "Pausa", null, 100, [.. Enumerable.Range(1, 45).Select(i => new ImportCard($"P{i}", "x", null))]);
    var ago = DateTime.UtcNow.AddDays(-40);
    for (var i = 0; i < 45; i++)
    {
        var next = (await store.NextCardAsync(a.Id, bulk.DeckId, 100))!;
        await store.SaveReviewAsync(a.Id, next, Rating.Good, new Memory(CardState.Review, null, 1 + i, 5, DateTime.UtcNow.AddDays(5), ago), 100);
    }
    await store.PauseDeckAsync(a.Id, bulk.DeckId, true);
    Check(await store.GetDeckAsync(a.Id, bulk.DeckId) is { IsPaused: true, Due: 0, New: 0, Total: 45 } && await store.NextCardAsync(a.Id, bulk.DeckId, 9) is null, "mazzo in pausa fuori dai conteggi e dallo studio");
    await store.PauseDeckAsync(a.Id, bulk.DeckId, false);
    Check(await store.GetDeckAsync(a.Id, bulk.DeckId) is { IsPaused: false, Due: 0 }, "alla ripresa le scadenze future non cambiano");
    await using (var c = new SqlConnection(connection))
    {
        await c.OpenAsync();
        await using var late = new SqlCommand("UPDATE s SET DueUtc=DATEADD(DAY,-1,SYSUTCDATETIME()) FROM dbo.CardStates s JOIN dbo.Cards k ON k.Id=s.CardId WHERE k.DeckId=" + bulk.DeckId, c);
        await late.ExecuteNonQueryAsync();
    }
    await store.PauseDeckAsync(a.Id, bulk.DeckId, true);
    await store.PauseDeckAsync(a.Id, bulk.DeckId, false);
    Check(await store.GetDeckAsync(a.Id, bulk.DeckId) is { Due: 20 } && (await store.ListCardsAsync(a.Id, bulk.DeckId, null, 1)).Items.Single(k => k.Front == "P1").DueUtc < DateTime.UtcNow, "ripassi accumulati: 20 oggi, prima i più a rischio");
    var hidden = (await store.NextCardAsync(a.Id, bulk.DeckId, 0))!;
    await store.SuspendCardAsync(a.Id, hidden.Id, true);
    Check(await store.GetDeckAsync(a.Id, bulk.DeckId) is { Due: 19, Total: 45 } && (await store.NextCardAsync(a.Id, bulk.DeckId, 0))!.Id != hidden.Id, "carta nascosta");
    await store.SuspendCardAsync(a.Id, hidden.Id, false);
    Check(await store.GetDeckAsync(a.Id, bulk.DeckId) is { Due: 20 }, "carta di nuovo mostrata");
    await Fails(() => store.PauseDeckAsync(b.Id, bulk.DeckId, true), "un utente non mette in pausa i mazzi di un altro");
    await Fails(() => store.SuspendCardAsync(b.Id, hidden.Id, true), "un utente non nasconde le carte di un altro");
    await store.DeleteDeckAsync(a.Id, bulk.DeckId);

    await store.CreateShareAsync(a.Id, deck, b.Id, "Ciao!");
    await Fails(() => store.CreateShareAsync(a.Id, deck, b.Id, null), "una sola richiesta in attesa");
    await Fails(() => store.CreateShareAsync(b.Id, deck, a.Id, null), "un utente non condivide i mazzi di un altro");
    var share = (await store.ListSharesAsync(b.Id)).Single();
    Check(share is { Incoming: true, Person: "Alfa", Message: "Ciao!", IsQuiz: false, ItemName: "Reti", Items: 5 } && await store.CountSharesAsync(b.Id) == 1 && (await store.PreviewShareAsync(b.Id, share.Id)).Count == 3 && (await store.PreviewShareAsync(a.Id, share.Id)).Count == 0, "richiesta ricevuta con anteprima");
    await Fails(() => store.AcceptShareAsync(a.Id, share.Id, null, "Reti"), "accetta solo il destinatario");
    var copy = await store.AcceptShareAsync(b.Id, share.Id, null, "Reti di Alfa");
    Check(await store.GetDeckAsync(b.Id, copy) is { Total: 5, Due: 0 } && await store.CountSharesAsync(b.Id) == 0, "copia creata, progressi da zero");
    await store.DeleteCardAsync(b.Id, (await store.ListCardsAsync(b.Id, copy, null, 1)).Items[0].Id);
    Check(await store.GetNewsAsync(b.Id, copy) is { Total: 0 }, "una carta eliminata non torna come novità");
    await store.SaveCardAsync(a.Id, 0, deck, "Aggiunta dopo", "sì", null);
    Check(await store.GetNewsAsync(b.Id, copy) is { Total: 1, Person: "Alfa" } && await store.PullNewsAsync(b.Id, copy) == 1 && await store.PullNewsAsync(b.Id, copy) == 0, "carte nuove prese una volta sola");
    await Fails(() => store.CreateShareAsync(a.Id, deck, b.Id, null), "non si rimanda un mazzo che ha già");
    await store.RemoveShareAsync(a.Id, share.Id);
    Check(await store.GetNewsAsync(b.Id, copy) is null, "aggiornamenti interrotti");
    await Fails(() => store.PullNewsAsync(b.Id, copy), "senza condivisione niente carte nuove");
    await store.CreateShareAsync(b.Id, copy, a.Id, null);
    await store.DeclineShareAsync(a.Id, (await store.ListSharesAsync(a.Id)).Single(s => s.Incoming).Id);
    Check((await store.ListSharesAsync(b.Id)).Single() is { Incoming: false, Status: ShareStatus.Declined }, "richiesta rifiutata");

    var draft = QuizImport.TryParse("""
        {"tipo":"quiz","nome":"Quiz reti","domande":[
          {"domanda":"Porta di HTTPS?","risposte":["80","443","22"],"corretta":2,"spiegazione":"È così.","tag":"porte"},
          {"domanda":"Quali sono protocolli di trasporto?","risposte":["TCP","HTTP","UDP"],"corretta":[1,3]},
          {"domanda":"UDP è affidabile?","corretta":false}]}
        """)!;
    var shelf = await store.SaveFolderAsync(a.Id, 0, null, "Quiz");
    var quiz = (await store.ImportQuizAsync(a.Id, 0, shelf, draft.Name!, null, draft.Questions)).DeckId;
    var questions = await store.ListQuestionsAsync(a.Id, quiz);
    Check(questions.Count == 3 && questions[0] is { Text: "Porta di HTTPS?", Explanation: "È così.", Tags: "porte", IsMultiple: false, LastWrong: false } && questions[1].IsMultiple && questions[1].Correct.SequenceEqual([0, 2]) && questions[2].Options.SequenceEqual(["Vero", "Falso"]), "quiz importato");
    Check(await store.ImportQuizAsync(a.Id, quiz, null, "", null, draft.Questions) is { Added: 0, Skipped: 3 }, "le domande già presenti non si duplicano");
    await Fails(() => store.ImportQuizAsync(a.Id, 0, shelf, "Quiz reti", null, draft.Questions), "nome di quiz ripetuto nella stessa cartella");
    await Fails(() => store.DeleteFolderAsync(a.Id, shelf), "una cartella con un quiz non si elimina");
    await store.SaveQuizAsync(a.Id, quiz, null, "Quiz reti", "Porte e protocolli");
    await store.DeleteFolderAsync(a.Id, shelf);
    Check((await store.ListQuizzesAsync(a.Id)).Single() is { FolderId: null, Description: "Porte e protocolli", Questions: 3, LastPercent: null, InProgress: false } && (await store.ListQuizzesAsync(b.Id)).Count == 0, "quiz spostato e visto solo dal proprietario");
    await store.SaveQuestionAsync(a.Id, quiz, new Question(0, "Di troppo", ["sì", "no"], [0], false, null, null));
    var spare = (await store.ListQuestionsAsync(a.Id, quiz))[^1];
    await store.SaveQuestionAsync(a.Id, quiz, spare with { Text = "Di troppo, corretta" });
    Check((await store.ListQuestionsAsync(a.Id, quiz))[^1].Text == "Di troppo, corretta", "domanda modificata");
    await Fails(() => store.SaveQuestionAsync(a.Id, quiz, spare with { Correct = [5] }), "domanda senza una risposta giusta valida");
    await Fails(() => store.SaveQuestionAsync(b.Id, quiz, spare), "un utente non modifica i quiz di un altro");
    await Fails(() => store.DeleteQuestionAsync(b.Id, spare.Id), "un utente non elimina le domande di un altro");
    var run = QuizRun.Create(await store.ListQuestionsAsync(a.Id, quiz), new(true, 4, 10, 0.25m, true, false), DateTime.UtcNow, new Random(1));
    await Fails(() => store.StartAttemptAsync(b.Id, quiz, run), "un utente non svolge i quiz di un altro");
    await store.StartAttemptAsync(a.Id, quiz, run);
    var attempt = await store.StartAttemptAsync(a.Id, quiz, run);
    foreach (var item in run.Items)
    {
        var question = (await store.ListQuestionsAsync(a.Id, quiz)).First(q => q.Id == item.QuestionId);
        // Giuste le prime due, sbagliata la terza, in bianco l'ultima.
        var picks = question.Id == questions[2].Id ? [0] : question.Id == spare.Id ? [] : question.Correct;
        foreach (var pick in picks) run.Choose(item, question, pick);
    }
    await store.SaveAttemptAsync(a.Id, attempt, run);
    await store.DeleteQuestionAsync(a.Id, spare.Id);
    questions = await store.ListQuestionsAsync(a.Id, quiz);
    var open = (await store.GetOpenAttemptAsync(a.Id, quiz))!.Value;
    var resumed = QuizRun.Restore(open.State, questions);
    Check(open.Id == attempt && resumed.Items.Count == 3 && resumed.DeadlineUtc == run.DeadlineUtc && (await store.ListQuizzesAsync(a.Id)).Single().InProgress && await store.GetOpenAttemptAsync(b.Id, quiz) is null, "tentativo ripreso, senza la domanda eliminata");
    await Fails(() => store.SaveAttemptAsync(b.Id, attempt, run), "un utente non tocca i tentativi di un altro");
    var graded = resumed.Grade(questions);
    await store.FinishAttemptAsync(a.Id, attempt, graded);
    Check((await store.ListAttemptsAsync(a.Id, quiz)).Single() is { IsExam: true, Score: 1.75m, MaxScore: 3, Correct: 2, Wrong: 1 } && (await store.ListQuizzesAsync(a.Id)).Single() is { LastPercent: 58, InProgress: false }, "risultato con punti tolti");
    Check((await store.ListQuestionsAsync(a.Id, quiz)).Where(q => q.LastWrong).Select(q => q.Id).SequenceEqual([questions[2].Id]), "domande sbagliate da ripetere");
    await Fails(() => store.FinishAttemptAsync(a.Id, attempt, graded), "un tentativo si consegna una volta sola");
    await store.StartAttemptAsync(a.Id, quiz, run);
    await store.DiscardAttemptAsync(a.Id, quiz);
    Check(await store.GetOpenAttemptAsync(a.Id, quiz) is null && (await store.ListAttemptsAsync(a.Id, quiz)).Count == 1, "tentativo abbandonato");
    await store.CreateQuizShareAsync(a.Id, quiz, b.Id, "Prova questo");
    await Fails(() => store.CreateQuizShareAsync(a.Id, quiz, b.Id, null), "una sola richiesta in attesa per quiz");
    await store.CreateShareAsync(a.Id, deck, b.Id, null);
    var offer = (await store.ListSharesAsync(b.Id)).Single(s => s.IsQuiz && s.Incoming);
    Check(offer is { ItemName: "Quiz reti", Items: 3, Message: "Prova questo", Person: "Alfa" } && (await store.PreviewShareAsync(b.Id, offer.Id)).Select(p => p.Front).SequenceEqual(questions.Select(q => q.Text)) && await store.CountSharesAsync(b.Id) == 2, "richieste di quiz e mazzi insieme");
    await Fails(() => store.AcceptShareAsync(b.Id, offer.Id, null, "Quiz reti"), "un quiz non si accetta come mazzo");
    var quizCopy = await store.AcceptQuizShareAsync(b.Id, offer.Id, null, "Quiz di Alfa");
    Check((await store.ListQuestionsAsync(b.Id, quizCopy)) is { Count: 3 } copied && copied.All(q => !q.LastWrong) && (await store.ListQuizzesAsync(b.Id)).Single() is { LastPercent: null }, "copia del quiz senza risultati");
    await store.DeclineShareAsync(b.Id, (await store.ListSharesAsync(b.Id)).Single(s => s.Incoming).Id);
    var otherRun = QuizRun.Create(await store.ListQuestionsAsync(b.Id, quizCopy), new(false, 3, null, 0, false, false), DateTime.UtcNow, new Random(2));
    await store.FinishAttemptAsync(b.Id, await store.StartAttemptAsync(b.Id, quizCopy, otherRun), otherRun.Grade(await store.ListQuestionsAsync(b.Id, quizCopy)));
    await Fails(() => store.DeleteQuizAsync(b.Id, quiz), "un utente non elimina i quiz di un altro");
    await store.DeleteQuizAsync(a.Id, quiz);
    Check((await store.ListQuizzesAsync(a.Id)).Count == 0 && (await store.ListQuestionsAsync(b.Id, quizCopy)).Count == 3, "quiz eliminato con i risultati, la copia data resta");

    await store.DeleteCardAsync(a.Id, first.Id);
    await store.DeleteDeckAsync(a.Id, deck);
    Check((await store.ListDecksAsync(a.Id)).Count == 0 && await store.GetDeckAsync(b.Id, copy) is not null, "eliminazione con i progressi, la copia data resta");
    var inner = await store.SaveFolderAsync(b.Id, 0, await store.SaveFolderAsync(b.Id, 0, null, "Fuori"), "Dentro");
    await store.SaveDeckAsync(b.Id, copy, inner, "Reti di Alfa", null, 5);
    var studied = (await store.NextCardAsync(b.Id, copy, 5))!;
    await store.SaveReviewAsync(b.Id, studied, Rating.Good, Fsrs.Review(null, Rating.Good, DateTime.UtcNow), 500);
    await store.DeleteUserAsync(a.Id, b.Id);
    Check((await store.ListUsersAsync()).Count == 1, "utente eliminato con mazzi, quiz, cartelle e progressi");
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
