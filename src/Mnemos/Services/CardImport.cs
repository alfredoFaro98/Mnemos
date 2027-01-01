using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace Mnemos.Services;

public sealed record ImportCard(string Front, string Back, string? Tags);
/// <summary>Risultato della lettura: le carte valide e, per ciascuna scartata, il motivo.</summary>
public sealed record ImportDraft(string? Name, string? Description, int? NewPerDay, IReadOnlyList<ImportCard> Cards, IReadOnlyList<string> Problems, int Duplicates);
public sealed record ImportResult(int DeckId, int Added, int Skipped);

/// <summary>Legge e scrive mazzi in JSON, CSV e testo. Non tocca il database.</summary>
public static partial class CardImport
{
    public const int MaxCards = 5000;
    public const int MaxFileBytes = 5 * 1024 * 1024;
    internal static readonly JsonSerializerOptions Output = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static ImportDraft Parse(string text)
    {
        text = text.TrimStart('\uFEFF');
        if (string.IsNullOrWhiteSpace(text)) throw new UserException("Non c'è niente da leggere: incolla le carte o scegli un file.");
        var draft = text.TrimStart() is ['{' or '[', ..] ? ParseJson(text) : ParseRows(text);
        if (draft.Cards.Count + draft.Problems.Count == 0) throw new UserException("Non ho trovato carte.");
        if (draft.Cards.Count > MaxCards) throw new UserException($"Troppe carte: {draft.Cards.Count}. Il massimo per importazione è {MaxCards}, dividi il file.");
        return draft;
    }

    /// <summary>UTF-8 o UTF-16; i CSV salvati da Excel in italiano sono spesso in Windows-1252.</summary>
    public static string Decode(byte[] bytes)
    {
        if (bytes is [0xFF, 0xFE, ..]) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes is [0xFE, 0xFF, ..]) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        try { return new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { return CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetString(bytes); }
    }

    public static byte[] ToJson(Deck deck, IEnumerable<CardRow> cards) => JsonSerializer.SerializeToUtf8Bytes(new
    {
        nome = deck.Name,
        descrizione = deck.Description,
        nuoveAlGiorno = deck.NewPerDay,
        carte = cards.Select(c => new { fronte = c.Front, retro = c.Back, tag = c.Tags })
    }, Output);

    internal static JsonDocument Open(string text)
    {
        try { return JsonDocument.Parse(text.TrimStart('\uFEFF'), new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }); }
        catch (JsonException ex) { throw new UserException($"Il JSON non è valido: c'è un errore alla riga {ex.LineNumber + 1}. Controlla virgolette, virgole e parentesi."); }
    }

    private static ImportDraft ParseJson(string text)
    {
        using (var document = Open(text))
        {
            var root = document.RootElement;
            JsonElement? list = root.ValueKind == JsonValueKind.Array ? root : Field(root, "carte", "cards");
            if (list is not { ValueKind: JsonValueKind.Array } items) throw new UserException("Nel JSON manca l'elenco \"carte\".");
            var collector = new Collector();
            var number = 0;
            foreach (var item in items.EnumerateArray())
            {
                var label = $"Carta {++number}";
                if (item.ValueKind != JsonValueKind.Object) { collector.Problem(label, "non è un oggetto con \"fronte\" e \"retro\""); continue; }
                collector.Add(label, Text(Field(item, "fronte", "front")), Text(Field(item, "retro", "back")), Text(Field(item, "tag", "tags")));
            }
            if (root.ValueKind == JsonValueKind.Array) return collector.Draft();
            var perDay = Field(root, "nuoveAlGiorno", "newPerDay") is { ValueKind: JsonValueKind.Number } n && n.TryGetInt32(out var value) ? Math.Clamp(value, 0, 999) : (int?)null;
            return collector.Draft() with { Name = Text(Field(root, "nome", "name"))?.Trim(), Description = Text(Field(root, "descrizione", "description"))?.Trim(), NewPerDay = perDay };
        }
    }

    internal static JsonElement? Field(JsonElement parent, params string[] names)
    {
        foreach (var property in parent.EnumerateObject())
            if (names.Contains(property.Name, StringComparer.OrdinalIgnoreCase)) return property.Value;
        return null;
    }

    internal static string? Text(JsonElement? value) => value switch
    {
        { ValueKind: JsonValueKind.String } v => v.GetString(),
        { ValueKind: JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False } v => v.GetRawText(),
        { ValueKind: JsonValueKind.Array } v => string.Join(' ', v.EnumerateArray().Select(x => Text(x)).Where(x => !string.IsNullOrWhiteSpace(x))),
        _ => null
    };

    private static ImportDraft ParseRows(string text)
    {
        // Le esportazioni di testo di Anki iniziano con righe come "#separator:tab" o "#tags column:3".
        var anki = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var (start, firstLine) = (0, 1);
        while (AnkiHeader().Match(text, start) is { Success: true } match && match.Index == start)
        {
            anki[match.Groups[1].Value.Trim()] = match.Groups[2].Value.Trim();
            (start, firstLine) = (match.Index + match.Length, firstLine + 1);
        }
        var body = text[start..];
        var separator = Separator(anki.GetValueOrDefault("separator"), body);
        var html = anki.GetValueOrDefault("html") == "true";
        int Column(string name) => int.TryParse(anki.GetValueOrDefault(name + " column"), out var c) ? c - 1 : -1;
        var tagsColumn = Column("tags");
        int[] skipped = [Column("guid"), Column("notetype"), Column("deck"), tagsColumn];

        var collector = new Collector();
        var first = true;
        foreach (var (line, fields) in ReadRows(body, separator, firstLine))
        {
            if (fields.All(string.IsNullOrWhiteSpace)) continue;
            var values = fields.Where((_, i) => !skipped.Contains(i)).ToList();
            if (first && values.Count >= 2 && values[0].Trim().ToLowerInvariant() is "fronte" or "front" && values[1].Trim().ToLowerInvariant() is "retro" or "back") { first = false; continue; }
            first = false;
            // Nei file di Anki i campi oltre i primi due variano con il tipo di nota.
            var maximum = tagsColumn >= 0 ? 2 : 3;
            var extra = values.Skip(maximum).Any(v => !string.IsNullOrWhiteSpace(v));
            if (values.Count < 2) { collector.Problem($"Riga {line}", $"manca il retro (separatore: {Describe(separator)})"); continue; }
            if (extra) { collector.Problem($"Riga {line}", $"ha troppe colonne; se il testo contiene {Describe(separator)}, racchiudilo tra virgolette"); continue; }
            var tags = tagsColumn >= 0 ? fields.ElementAtOrDefault(tagsColumn) : values.ElementAtOrDefault(2);
            collector.Add($"Riga {line}", Clean(values[0]), Clean(values[1]), tags);
        }
        return collector.Draft();

        string Clean(string value) => !html ? value : WebUtility.HtmlDecode(HtmlTag().Replace(HtmlBreak().Replace(value, "\n"), "")).Replace('\u00A0', ' ');
    }

    internal static char Separator(string? declared, string body)
    {
        switch (declared?.ToLowerInvariant())
        {
            case "tab": return '\t';
            case "comma": return ',';
            case "semicolon": return ';';
            case "pipe": return '|';
            case { Length: 1 } other: return other[0];
        }
        // Vince il separatore presente in più righe; a parità tabulazione, punto e virgola, virgola.
        var sample = body.Split('\n').Where(l => !string.IsNullOrWhiteSpace(l)).Take(20).ToList();
        return new[] { '\t', ';', ',' }.MaxBy(c => sample.Count(l => l.Contains(c)));
    }

    private static string Describe(char separator) => separator switch { '\t' => "una tabulazione", ';' => "un punto e virgola", ',' => "una virgola", _ => $"\"{separator}\"" };

    internal static IEnumerable<(int Line, List<string> Fields)> ReadRows(string text, char separator, int line)
    {
        var position = 0;
        while (position < text.Length)
        {
            var (fields, startLine, more) = (new List<string>(), line, true);
            while (more)
            {
                string value;
                if (Quoted(text, position, separator) is { } quoted) (value, position) = quoted;
                else
                {
                    var end = position;
                    while (end < text.Length && text[end] != separator && text[end] is not ('\n' or '\r')) end++;
                    (value, position) = (text[position..end], end);
                }
                line += value.Count(c => c == '\n');
                fields.Add(value);
                more = position < text.Length && text[position] == separator;
                if (more) position++;
            }
            if (position < text.Length && text[position] == '\r') position++;
            if (position < text.Length && text[position] == '\n') position++;
            line++;
            yield return (startLine, fields);
        }
    }

    /// <summary>Campo tra virgolette. Se dopo la chiusura c'è altro testo, le virgolette fanno parte della frase e il campo si legge così com'è.</summary>
    private static (string Value, int End)? Quoted(string text, int position, char separator)
    {
        while (position < text.Length && text[position] == ' ') position++;
        if (position >= text.Length || text[position] != '"') return null;
        var value = new StringBuilder();
        for (var i = position + 1; i < text.Length; i++)
        {
            if (text[i] != '"') { value.Append(text[i]); continue; }
            if (i + 1 < text.Length && text[i + 1] == '"') { value.Append('"'); i++; continue; }
            var end = i + 1;
            while (end < text.Length && text[end] == ' ') end++;
            return end == text.Length || text[end] == separator || text[end] is '\n' or '\r' ? (value.ToString(), end) : null;
        }
        return null;
    }

    internal sealed class Collector
    {
        private readonly List<ImportCard> cards = [];
        private readonly List<string> problems = [];
        private readonly HashSet<string> fronts = new(StringComparer.OrdinalIgnoreCase);
        private int duplicates;

        public void Problem(string label, string reason) => problems.Add($"{label}: {reason}.");
        public void Add(string label, string? front, string? back, string? tags)
        {
            (front, back, tags) = (Normalize(front), Normalize(back), Normalize(tags));
            if (front.Length == 0) Problem(label, "manca il fronte");
            else if (back.Length == 0) Problem(label, "manca il retro");
            else if (front.Length > 2000) Problem(label, "il fronte supera i 2000 caratteri");
            else if (back.Length > 4000) Problem(label, "il retro supera i 4000 caratteri");
            else if (tags.Length > 300) Problem(label, "i tag superano i 300 caratteri");
            else if (!fronts.Add(front)) duplicates++;
            else cards.Add(new(front, back, tags.Length == 0 ? null : tags));
        }
        public ImportDraft Draft() => new(null, null, null, cards, problems, duplicates);
        private static string Normalize(string? value) => (value ?? "").Replace("\r\n", "\n").Trim();
    }

    [GeneratedRegex(@"\G#([a-z ]+):([^\r\n]*)(?:\r?\n|$)", RegexOptions.IgnoreCase)] private static partial Regex AnkiHeader();
    [GeneratedRegex(@"<br\s*/?>|</(?:div|p|li)>\s*(?=\S)", RegexOptions.IgnoreCase)] private static partial Regex HtmlBreak();
    [GeneratedRegex(@"</?[a-z][^>]*>", RegexOptions.IgnoreCase)] private static partial Regex HtmlTag();
}
