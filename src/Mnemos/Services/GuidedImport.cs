using System.Text.Json;
namespace Mnemos.Services;

public sealed record ImportMapping(string Format, string ArrayPath, string Separator, bool Header, string Front, string Back, string Tags);
public sealed record GuidedDraft(ImportMapping Mapping, IReadOnlyList<string> Arrays, IReadOnlyList<string> Fields, ImportDraft Draft);

/// <summary>Interpreta strutture esterne senza inventare contenuti. La stessa mappa può essere riutilizzata su più file.</summary>
public static class GuidedImport
{
    private static readonly string[] FrontNames = ["fronte", "front", "question", "domanda", "prompt", "term", "termine", "q"];
    private static readonly string[] BackNames = ["retro", "back", "answer", "risposta", "definition", "definizione", "a"];
    private static readonly string[] TagNames = ["tag", "tags", "category", "categoria"];

    public static GuidedDraft Read(string content, ImportMapping? mapping = null, bool suggestFields = false)
    {
        if (string.IsNullOrWhiteSpace(content)) throw new UserException("Il file è vuoto. Inserisci domande e risposte oppure escludilo.");
        var format = mapping?.Format ?? (content.TrimStart('\uFEFF', ' ', '\r', '\n', '\t').StartsWith('{') || content.TrimStart('\uFEFF', ' ', '\r', '\n', '\t').StartsWith('[') ? "json" : "rows");
        var arrays = new List<string>();
        var rows = new List<Dictionary<string, string?>>();
        var arrayPath = mapping?.ArrayPath ?? "";
        var separator = mapping?.Separator ?? CardImport.Separator(null, content).ToString();
        var header = mapping?.Header ?? false;
        string? name = null, description = null;
        int? perDay = null;
        if (format == "json")
        {
            using var document = CardImport.Open(content);
            var root = document.RootElement;
            FindArrays(root, "", arrays, 0);
            if (mapping is null)
                arrayPath = arrays.OrderByDescending(p => ArrayScore(Resolve(root, p), p)).FirstOrDefault() ?? "$object";
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (CardImport.Text(CardImport.Field(root, "tipo", "type"))?.Trim().Equals("quiz", StringComparison.OrdinalIgnoreCase) == true)
                    throw new UserException("Questo file contiene un quiz: usa la pagina Importa per caricarlo come quiz.");
                name = CardImport.Text(CardImport.Field(root, "nome", "name", "title"));
                description = CardImport.Text(CardImport.Field(root, "descrizione", "description"));
                if (CardImport.Field(root, "nuoveAlGiorno", "newPerDay") is { ValueKind: JsonValueKind.Number } n && n.TryGetInt32(out var count)) perDay = Math.Clamp(count, 0, 999);
            }
            if (arrayPath == "$object" && root.ValueKind == JsonValueKind.Object) rows.Add(Flatten(root));
            else
            {
                var list = Resolve(root, arrayPath);
                if (list.ValueKind != JsonValueKind.Array) throw new UserException("Scegli l'elenco JSON che contiene le carte.");
                if (list.GetArrayLength() > CardImport.MaxCards) throw new UserException($"Il file supera le {CardImport.MaxCards} carte: dividilo in più file.");
                foreach (var item in list.EnumerateArray()) rows.Add(Flatten(item));
            }
            if (arrays.Count == 0) arrays.Add("$object");
        }
        else
        {
            if (separator.Length != 1) throw new UserException("Scegli un separatore di una sola lettera o simbolo.");
            var parsed = CardImport.ReadRows(content.TrimStart('\uFEFF'), separator[0], 1).Where(r => r.Fields.Any(f => !string.IsNullOrWhiteSpace(f))).ToList();
            if (mapping is null && parsed.Count > 0) header = parsed[0].Fields.Any(f => FrontNames.Contains(f.Trim(), StringComparer.OrdinalIgnoreCase)) && parsed[0].Fields.Any(f => BackNames.Contains(f.Trim(), StringComparer.OrdinalIgnoreCase));
            if (parsed.Count - (header ? 1 : 0) > CardImport.MaxCards) throw new UserException($"Il file supera le {CardImport.MaxCards} carte: dividilo in più file.");
            var width = parsed.Select(r => r.Fields.Count).DefaultIfEmpty().Max();
            var names = Enumerable.Range(0, width).Select(i => header ? $"{i + 1}: {parsed[0].Fields.ElementAtOrDefault(i)?.Trim()}" : $"Colonna {i + 1}").ToArray();
            foreach (var row in parsed.Skip(header ? 1 : 0))
                rows.Add(names.Select((key, i) => (key, value: row.Fields.ElementAtOrDefault(i))).ToDictionary(p => p.key, p => p.value));
        }
        var fields = rows.SelectMany(r => r.Keys).Distinct(StringComparer.Ordinal).ToList();
        string Guess(string[] aliases, int fallback) => fields.FirstOrDefault(f => aliases.Contains(Leaf(f), StringComparer.OrdinalIgnoreCase)) ?? fields.ElementAtOrDefault(fallback) ?? "";
        var front = mapping is null || suggestFields ? Guess(FrontNames, 0) : mapping.Front;
        var back = mapping is null || suggestFields ? Guess(BackNames, 1) : mapping.Back;
        var tags = mapping is null || suggestFields ? fields.FirstOrDefault(f => TagNames.Contains(Leaf(f), StringComparer.OrdinalIgnoreCase)) ?? "" : mapping.Tags;
        var collector = new CardImport.Collector();
        if (front == back || !fields.Contains(front) || !fields.Contains(back))
            collector.Problem("Campi", "scegli due campi diversi per fronte e retro");
        else
            for (var i = 0; i < rows.Count; i++) collector.Add($"Carta {i + 1}", rows[i].GetValueOrDefault(front), rows[i].GetValueOrDefault(back), rows[i].GetValueOrDefault(tags));
        var draft = collector.Draft() with { Name = name, Description = description, NewPerDay = perDay };
        if (rows.Count == 0) draft = draft with { Problems = ["L'elenco scelto non contiene carte."] };
        return new(new(format, arrayPath, separator, header, front, back, tags), arrays, fields, draft);
    }

    private static string Leaf(string key) => key.Contains(':') ? key[(key.IndexOf(':') + 1)..].Trim() : key.Split('/').Last();
    private static int ArrayScore(JsonElement list, string path)
    {
        if (list.GetArrayLength() == 0) return 0;
        var fields = Flatten(list[0]).Keys.Select(Leaf).ToArray();
        return (path.EndsWith("/carte", StringComparison.OrdinalIgnoreCase) || path.EndsWith("/cards", StringComparison.OrdinalIgnoreCase) ? 100 : 0)
            + (fields.Intersect(FrontNames, StringComparer.OrdinalIgnoreCase).Any() ? 200 : 0)
            + (fields.Intersect(BackNames, StringComparer.OrdinalIgnoreCase).Any() ? 200 : 0)
            + (fields.Length >= 2 ? 10 : 1);
    }
    private static string Escape(string key) => key.Replace("~", "~0").Replace("/", "~1");
    private static void FindArrays(JsonElement value, string path, List<string> arrays, int depth)
    {
        if (depth > 12) return;
        if (value.ValueKind == JsonValueKind.Array) arrays.Add(path);
        else if (value.ValueKind == JsonValueKind.Object)
            foreach (var p in value.EnumerateObject()) FindArrays(p.Value, path + "/" + Escape(p.Name), arrays, depth + 1);
    }
    private static JsonElement Resolve(JsonElement value, string path)
    {
        foreach (var part in path.Split('/').Skip(1))
        {
            var key = part.Replace("~1", "/").Replace("~0", "~");
            if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(key, out var next)) throw new UserException("L'elenco scelto non esiste in questo file.");
            value = next;
        }
        return value;
    }
    private static Dictionary<string, string?> Flatten(JsonElement value)
    {
        var row = new Dictionary<string, string?>();
        void Visit(JsonElement v, string path, int depth)
        {
            if (depth > 12) return;
            if (v.ValueKind == JsonValueKind.Object)
                foreach (var p in v.EnumerateObject()) Visit(p.Value, path + "/" + Escape(p.Name), depth + 1);
            else if (v.ValueKind == JsonValueKind.Array && path == "")
                foreach (var item in v.EnumerateArray().Select((v, i) => (v, i))) Visit(item.v, $"/{item.i}", depth + 1);
            else row[path] = CardImport.Text(v);
        }
        Visit(value, "", 0);
        return row;
    }
}
