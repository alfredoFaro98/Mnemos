using Microsoft.Data.SqlClient;
using Mnemos.Services;

internal static class FolderOperationChecks
{
    public static async Task RunAsync(IMnemosStore store, int owner, int other, string connection, Action<bool, string> check, Func<Func<Task>, string, Task> fails)
    {
        var foreign = GuidedImport.Read("""{"title":"Esterno","data":{"notes":[{"answer":"443","question":"HTTPS?","category":["reti","porte"]}]}}""");
        check(foreign.Mapping.ArrayPath == "/data/notes" && foreign.Draft.Cards.Single() == new ImportCard("HTTPS?", "443", "reti porte") && foreign.Draft.Name == "Esterno", "JSON esterno: elenco annidato, alias e tag");
        var multi = GuidedImport.Read("""{"metadata":[],"cards":[{"q":"Uno","a":"Due"}]}""");
        check(multi.Draft.Cards.Single().Front == "Uno", "l'elenco carte prevale sui metadati JSON");
        check(GuidedImport.Read("""{"metadata":[{"id":1}],"questions":[{"question":"D","answer":"R"}]}""").Draft.Cards.Single().Back == "R", "elenco questions esterno riconosciuto come flashcard");
        await fails(() => Task.FromResult(GuidedImport.Read("""{"tipo":"quiz","domande":[]}""")), "quiz esplicito indirizzato all'importazione dei quiz");
        var custom = GuidedImport.Read("""[{"x":"Risposta","y":"Domanda"}]""");
        var mapped = GuidedImport.Read("""[{"x":"Risposta","y":"Domanda"}]""", custom.Mapping with { Front = "/y", Back = "/x" });
        check(mapped.Draft.Cards.Single() == new ImportCard("Domanda", "Risposta", null), "associazione manuale dei campi JSON");
        var nested = GuidedImport.Read("""{"c/a":[{"question":{"text":"D"},"answer":{"value":"R"}}]}""");
        check(nested.Mapping.ArrayPath == "/c~1a" && nested.Draft.Cards.Single() == new ImportCard("D", "R", null), "percorsi JSON con slash e campi annidati");
        check(GuidedImport.Read("""[["F","R"],["F2","R2"]]""").Draft.Cards.Count == 2, "JSON con carte come coppie di valori");
        var csv = GuidedImport.Read("answer;question;tags\n\"Risposta; con separatore\";Domanda;uno\n\"Più\nrighe\";Seconda;due");
        check(csv.Mapping.Header && csv.Draft.Cards[0] == new ImportCard("Domanda", "Risposta; con separatore", "uno") && csv.Draft.Cards[1].Back == "Più\nrighe", "CSV con intestazioni invertite, virgolette e più righe");
        var pipe = GuidedImport.Read("D|R", new("rows", "", "|", false, "Colonna 1", "Colonna 2", ""));
        check(pipe.Draft.Cards.Single().Back == "R", "separatore personalizzato");
        var invalid = GuidedImport.Read("D;R\nD;altra risposta\nSenza risposta\n;Solo retro");
        check(invalid.Draft.Cards.Count == 1 && invalid.Draft.Duplicates == 1 && invalid.Draft.Problems.Count == 2, "problemi e doppioni visibili senza inventare carte");
        await fails(() => Task.FromResult(GuidedImport.Read("{\"cards\":[}")), "JSON danneggiato: errore leggibile");
        await fails(() => Task.FromResult(GuidedImport.Read("")), "file vuoto segnalato");
        var wrongFields = GuidedImport.Read("D;R", new("rows", "", ";", false, "inesistente", "Colonna 2", ""));
        check(wrongFields.Draft.Cards.Count == 0 && wrongFields.Draft.Problems.Count == 1, "mappa incompatibile bloccata");
        var fixedFile = GuidedImport.Read("""{"cards":[{"question":"Riparato","answer":"ok"}]}""");
        check(fixedFile.Draft.Cards.Count == 1, "contenuto corretto riletto");

        var requests = new FolderDeckImport[]
        {
            new(["Corso cartella"], "Capitolo", "append", null, 3, [new("D1", "R1", "a")]),
            new(["Corso cartella", "Sottocartella"], "Capitolo", "append", "descrizione", 4, [new("D2", "R2", null)])
        };
        var imported = await store.ImportFolderAsync(owner, null, requests);
        var folders = await store.ListFoldersAsync(owner);
        var root = folders.Single(f => f.Name == "Corso cartella");
        var child = folders.Single(f => f.Name == "Sottocartella" && f.ParentId == root.Id);
        check(imported.Count == 2 && imported.Sum(r => r.Added) == 2 && (await store.GetDeckAsync(owner, imported[1].DeckId))!.FolderId == child.Id, "cartella e sottocartella importate con lo stesso nome di mazzo");
        var repeated = await store.ImportFolderAsync(owner, null, requests);
        check(repeated.All(r => r.Added == 0 && r.Skipped == 1) && (await store.ListFoldersAsync(owner)).Count == folders.Count, "ricaricare la cartella riutilizza le destinazioni senza doppioni");
        var counts = ((await store.ListFoldersAsync(owner)).Count, (await store.ListDecksAsync(owner)).Count);
        await fails(() => store.ImportFolderAsync(owner, null,
        [new(["Non salvare"], "Temporaneo", "new", null, 2, [new("X", "Y", null)]), requests[0] with { Mode = "new" }]), "conflitto in un file: importazione annullata");
        check(((await store.ListFoldersAsync(owner)).Count, (await store.ListDecksAsync(owner)).Count) == counts, "rollback comprende anche cartelle e mazzi già preparati");
        await fails(() => store.ImportFolderAsync(other, child.Id, requests), "cartella di destinazione di un altro utente rifiutata");
        await fails(() => store.ImportFolderAsync(owner, null, [requests[0] with { Path = [".."] }]), "percorsi non validi rifiutati");
        await fails(() => store.ImportFolderAsync(owner, null, [requests[0] with { Cards = [new("", "R", null)] }]), "carte incomplete non raggiungono il database");

        var source = await store.ImportAsync(owner, 0, root.Id, "Da dividere", null, 7,
            [new("Stesso fronte", "R1", "a b"), new("Seconda", "R2", "b"), new("Terza", "R3", null), new("Quarta", "R4", "a")]);
        var card = (await store.NextCardAsync(owner, source.DeckId, 7))!;
        var memory = Fsrs.Review(null, Rating.Good, DateTime.UtcNow.AddDays(-3));
        await store.SaveReviewAsync(owner, card, Rating.Good, memory, 800);
        await store.SuspendCardAsync(owner, card.Id, true);
        var rows = (await store.ListCardsAsync(owner, source.DeckId, null, 1)).Items;
        var byTags = DeckOperations.Split(rows, "tags", "Gruppo", 1, new HashSet<int>());
        check(byTags.Count == 3 && byTags.Sum(g => g.CardIds.Count) == 4 && byTags.SelectMany(g => g.CardIds).Distinct().Count() == 4, "divisione per primo tag, senza tag e senza duplicare carte");
        var manual = DeckOperations.Split(rows, "manual", "Scelte", 1, new HashSet<int> { card.Id });
        check(manual.Single().CardIds.SequenceEqual([card.Id]), "divisione manuale seleziona solo le carte indicate");
        var quantity = DeckOperations.Split(rows, "quantity", "Parte", 2, new HashSet<int>());
        check(quantity.Count == 2 && quantity.All(g => g.CardIds.Count == 2), "divisione per quantità");
        await fails(() => Task.FromResult(DeckOperations.Split(rows, "manual", "Vuoto", 1, new HashSet<int>())), "divisione senza carte rifiutata");
        var parts = await store.ReorganizeDecksAsync(owner, [source.DeckId], root.Id, 7, true, true, quantity);
        check(parts.Count == 2 && await store.GetDeckAsync(owner, source.DeckId) is null && (await store.GetDeckAsync(owner, parts[0].DeckId)) is { IsPaused: true, NewPerDay: 7 }, "nuovi mazzi divisi in pausa e origine vuota rimossa");
        var all = new List<CardRow>();
        foreach (var part in parts) all.AddRange((await store.ListCardsAsync(owner, part.DeckId, null, 1)).Items);
        check(all.Select(c => c.Id).Order().SequenceEqual(rows.Select(c => c.Id).Order()) && all.Single(c => c.Id == card.Id) is { IsSuspended: true } kept && kept.DueUtc == memory.DueUtc, "identità, scadenza e sospensione conservate nella divisione");
        await using (var c = new SqlConnection(connection))
        {
            await c.OpenAsync();
            await using var q = new SqlCommand("SELECT COUNT(*) FROM dbo.Reviews WHERE CardId=@id AND UserId=@owner", c);
            q.Parameters.AddWithValue("@id", card.Id); q.Parameters.AddWithValue("@owner", owner);
            check((int)(await q.ExecuteScalarAsync())! == 1, "cronologia del ripasso conservata");
        }
        var target = await store.ImportAsync(owner, 0, root.Id, "Unito", null, 11, [new("Stesso fronte", "Risposta differente", null)]);
        await store.CreateShareAsync(owner, parts[0].DeckId, other, null);
        var share = (await store.ListSharesAsync(other)).Single(s => s.Incoming && s.ItemName == parts[0].Name);
        var copy = await store.AcceptShareAsync(other, share.Id, null, "Copia prima dell'unione");
        var merged = await store.ReorganizeDecksAsync(owner, parts.Select(p => p.DeckId).ToArray(), null, 0, false, true,
            [new(target.DeckId, "", all.Select(c => c.Id).ToArray())]);
        check(merged.Single().DeckId == target.DeckId && (await store.GetDeckAsync(owner, target.DeckId)) is { Total: 5, NewPerDay: 11, IsPaused: false }, "unione in un mazzo esistente: tutte le carte, impostazioni della destinazione");
        check((await store.ListCardsAsync(owner, target.DeckId, null, 1)).Items.Count(c => c.Front == "Stesso fronte") == 2, "unione conserva carte con fronti uguali e risposte diverse");
        check((await store.GetDeckAsync(other, copy))!.Total == 2 && await store.GetNewsAsync(other, copy) is null && await store.GetDeckAsync(owner, parts[0].DeckId) is null, "condivisione interrotta, copia ricevuta conservata");
        var movedRows = (await store.ListCardsAsync(owner, target.DeckId, null, 1)).Items;
        var moved = DeckOperations.Split(movedRows, "manual", "Scelta singola", 1, new HashSet<int> { card.Id });
        var single = await store.ReorganizeDecksAsync(owner, [target.DeckId], root.Id, 3, false, true, moved);
        check((await store.GetDeckAsync(owner, target.DeckId))!.Total == 4 && single.Single().Cards == 1, "divisione parziale lascia le altre carte nell'origine");
        await store.SuspendCardAsync(owner, card.Id, false);
        var restored = await store.NextCardAsync(owner, single[0].DeckId, 10);
        check(restored is not null && restored.Id == card.Id && restored.Reps == 1 && restored.Memory == memory, "memoria FSRS identica dopo divisione e unione");
        var beforeDecks = (await store.ListDecksAsync(owner)).Count;
        await fails(() => store.ReorganizeDecksAsync(owner, [target.DeckId], root.Id, 3, false, true,
            [new(0, "Non creare", [movedRows.First(c => c.Id != card.Id).Id]), new(0, "Unito", [movedRows.Last(c => c.Id != card.Id).Id])]), "errore nella seconda destinazione annulla tutta la riorganizzazione");
        check((await store.ListDecksAsync(owner)).Count == beforeDecks && (await store.GetDeckAsync(owner, target.DeckId))!.Total == 4, "rollback della divisione conserva carte e mazzi");
        await fails(() => store.ReorganizeDecksAsync(other, [target.DeckId], null, 3, false, true, [new(0, "Rubato", [movedRows[0].Id])]), "riorganizzazione dei mazzi di un altro utente rifiutata");
        await fails(() => store.ReorganizeDecksAsync(owner, [target.DeckId], null, 3, false, false, [new(copy, "", [movedRows.First(c => c.Id != card.Id).Id])]), "destinazione di un altro utente rifiutata");
        await fails(() => store.ReorganizeDecksAsync(owner, [target.DeckId], null, 3, false, false, [new(0, "Obsoleta", [card.Id])]), "anteprima obsoleta rifiutata quando una carta è già stata spostata");
        await fails(() => store.ReorganizeDecksAsync(owner, [target.DeckId], null, 3, false, false, [new(0, "A", [movedRows[0].Id]), new(0, "B", [movedRows[0].Id])]), "una carta non può finire in due destinazioni");
    }
}
