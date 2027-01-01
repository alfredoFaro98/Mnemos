namespace Mnemos.Services;

public sealed record FolderDeckImport(string[] Path, string Name, string Mode, string? Description, int NewPerDay, IReadOnlyList<ImportCard> Cards);
public sealed record DeckMoveGroup(int TargetId, string Name, IReadOnlyList<int> CardIds);
public sealed record DeckOperationResult(int DeckId, string Name, int Cards);

public static class DeckOperations
{
    public const int MaxOperationCards = 50_000;
    public static IReadOnlyList<DeckMoveGroup> Split(IReadOnlyList<CardRow> cards, string mode, string prefix, int size, IReadOnlySet<int> selected)
    {
        if (cards.Count == 0) throw new UserException("Il mazzo è vuoto.");
        if (cards.Count > MaxOperationCards) throw new UserException($"Puoi riorganizzare al massimo {MaxOperationCards} carte per volta.");
        prefix = prefix.Trim();
        if (prefix.Length == 0) throw new UserException("Scegli un nome per i nuovi mazzi.");
        IEnumerable<(string Name, IEnumerable<CardRow> Cards)> groups = mode switch
        {
            "manual" => [(prefix, cards.Where(c => selected.Contains(c.Id)))],
            "tags" => cards.GroupBy(c => (c.Tags ?? "").Split([' ', ',', ';', '\t', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "Senza tag", StringComparer.OrdinalIgnoreCase).Select(g => ($"{prefix} · {g.Key}", (IEnumerable<CardRow>)g)),
            "quantity" when size > 0 => cards.OrderBy(c => c.Id).Chunk(size).Select((g, i) => ($"{prefix} · {i + 1}", (IEnumerable<CardRow>)g)),
            _ => throw new UserException("Scegli una modalità di divisione e una quantità maggiore di zero.")
        };
        var result = groups.Select(g => new DeckMoveGroup(0, g.Name, g.Cards.Select(c => c.Id).ToArray())).Where(g => g.CardIds.Count > 0).ToArray();
        if (result.Length == 0) throw new UserException("Seleziona almeno una carta.");
        if (result.Length > 200) throw new UserException("La divisione crea più di 200 mazzi. Aumenta le carte per parte o scegli meno tag.");
        if (result.Any(g => g.Name.Length > 120)) throw new UserException("Un nome supera i 120 caratteri: accorcia il nome di base o i tag.");
        return result;
    }
}
