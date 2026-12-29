using System.Text.Json;
namespace Mnemos.Services;

public sealed record QuizDraft(string? Name, string? Description, IReadOnlyList<Question> Questions, IReadOnlyList<string> Problems, int Duplicates);

/// <summary>Legge e scrive quiz in JSON. Le risposte corrette nel file si contano da 1.</summary>
public static class QuizImport
{
    public const int MaxQuestions = 1000;

    /// <summary>Null se il testo non è un quiz: allora si prova a leggerlo come mazzo.</summary>
    public static QuizDraft? TryParse(string text)
    {
        if (text.TrimStart('\uFEFF').TrimStart() is not ['{', ..]) return null;
        using var document = CardImport.Open(text);
        var root = document.RootElement;
        var list = CardImport.Field(root, "domande", "questions");
        var isQuiz = CardImport.Text(CardImport.Field(root, "tipo", "type"))?.Trim().Equals("quiz", StringComparison.OrdinalIgnoreCase) == true;
        if (list is null && !isQuiz) return null;
        if (list is not { ValueKind: JsonValueKind.Array } items) throw new UserException("Nel quiz manca l'elenco \"domande\".");

        var (questions, problems, seen) = (new List<Question>(), new List<string>(), new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        var (number, duplicates) = (0, 0);
        foreach (var item in items.EnumerateArray())
        {
            number++;
            if (item.ValueKind != JsonValueKind.Object) { problems.Add($"Domanda {number}: non è un oggetto con \"domanda\" e \"risposte\"."); continue; }
            var question = Read(item);
            if (question.Problem() is { } problem) problems.Add($"Domanda {number}: {problem}.");
            else if (!seen.Add(question.Text)) duplicates++;
            else questions.Add(question);
        }
        if (number == 0) throw new UserException("Il quiz non contiene domande.");
        if (questions.Count > MaxQuestions) throw new UserException($"Troppe domande: {questions.Count}. Il massimo per importazione è {MaxQuestions}, dividi il file.");
        return new(CardImport.Text(CardImport.Field(root, "nome", "name"))?.Trim(), CardImport.Text(CardImport.Field(root, "descrizione", "description"))?.Trim(), questions, problems, duplicates);
    }

    public static byte[] ToJson(Quiz quiz, IEnumerable<Question> questions) => JsonSerializer.SerializeToUtf8Bytes(new
    {
        tipo = "quiz",
        nome = quiz.Name,
        descrizione = quiz.Description,
        domande = questions.Select(q => new
        {
            domanda = q.Text,
            risposte = q.Options,
            corretta = q.IsMultiple ? (object)q.Correct.Select(c => c + 1) : q.Correct[0] + 1,
            spiegazione = q.Explanation,
            tag = q.Tags
        })
    }, CardImport.Output);

    private static Question Read(JsonElement item)
    {
        var options = CardImport.Field(item, "risposte", "opzioni", "options", "answers") is { ValueKind: JsonValueKind.Array } list
            ? list.EnumerateArray().Select(o => Clean(CardImport.Text(o)) ?? "").ToList() : [];
        var answer = CardImport.Field(item, "corretta", "corrette", "correct");
        // Per un vero o falso basta "corretta": true, senza elencare le risposte.
        if (options.Count == 0 && (answer?.ValueKind is JsonValueKind.True or JsonValueKind.False || Clean(CardImport.Text(answer))?.ToLowerInvariant() is "vero" or "falso")) options = ["Vero", "Falso"];
        var multiple = answer?.ValueKind == JsonValueKind.Array;
        var correct = (multiple ? answer!.Value.EnumerateArray().ToList() : answer is { } one ? [one] : []).Select(a => Position(a, options)).Distinct().Order().ToList();
        return new(0, Clean(CardImport.Text(CardImport.Field(item, "domanda", "testo", "question"))) ?? "", options, correct, multiple,
            Clean(CardImport.Text(CardImport.Field(item, "spiegazione", "explanation"))), Clean(CardImport.Text(CardImport.Field(item, "tag", "tags"))));
    }

    /// <summary>La risposta giusta si indica con il numero o ripetendone il testo. Restituisce -1 se non corrisponde.</summary>
    private static int Position(JsonElement answer, List<string> options)
    {
        if (answer.ValueKind is JsonValueKind.True or JsonValueKind.False) return options.FindIndex(o => o.Equals(answer.GetBoolean() ? "Vero" : "Falso", StringComparison.OrdinalIgnoreCase));
        if (answer.ValueKind == JsonValueKind.Number) return answer.TryGetInt32(out var number) && number >= 1 && number <= options.Count ? number - 1 : -1;
        var text = Clean(CardImport.Text(answer));
        return text is null ? -1 : options.FindIndex(o => o.Equals(text, StringComparison.OrdinalIgnoreCase));
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Replace("\r\n", "\n").Trim();
}
