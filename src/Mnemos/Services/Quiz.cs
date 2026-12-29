using System.Text.Json;
namespace Mnemos.Services;

public sealed record Quiz(int Id, string Name, string? Description, int Questions, int? FolderId, decimal? LastScore, int LastMax, bool InProgress)
{
    public int? LastPercent => LastScore is { } score ? QuizResult.PercentOf(score, LastMax) : null;
}
/// <summary>Correct contiene le posizioni delle risposte giuste, da 0. Con IsMultiple se ne possono scegliere più di una.</summary>
public sealed record Question(int Id, string Text, IReadOnlyList<string> Options, IReadOnlyList<int> Correct, bool IsMultiple, string? Explanation, string? Tags, bool LastWrong = false)
{
    public const int MaxOptions = 10;

    /// <summary>Il motivo per cui la domanda non è valida, o null se va bene.</summary>
    public string? Problem() =>
        string.IsNullOrWhiteSpace(Text) ? "manca la domanda"
        : Text.Length > 2000 ? "la domanda supera i 2000 caratteri"
        : Options.Count is < 2 or > MaxOptions ? $"servono da 2 a {MaxOptions} risposte"
        : Options.Any(string.IsNullOrWhiteSpace) ? "c'è una risposta vuota"
        : Options.Any(o => o.Length > 1000) ? "una risposta supera i 1000 caratteri"
        : Options.Distinct(StringComparer.OrdinalIgnoreCase).Count() != Options.Count ? "ci sono due risposte uguali"
        : Correct.Count == 0 ? "manca la risposta corretta"
        : Correct.Any(c => c < 0 || c >= Options.Count) ? "la risposta corretta non è tra quelle elencate"
        : !IsMultiple && Correct.Count > 1 ? "ha più risposte corrette ma se ne può scegliere una sola"
        : Explanation?.Length > 2000 ? "la spiegazione supera i 2000 caratteri"
        : Tags?.Length > 300 ? "i tag superano i 300 caratteri" : null;

    public string CorrectText => string.Join("; ", Correct.Select(c => Options[c]));
}

public sealed record QuizSettings(bool IsExam, int Count, int? Minutes, decimal Penalty, bool ShuffleOptions, bool OnlyWrong);
public sealed record Attempt(int Id, bool IsExam, DateTime StartedAtUtc, DateTime FinishedAtUtc, decimal Score, int MaxScore, int Correct, int Wrong);

/// <summary>Un tentativo in corso. Si salva a ogni risposta, così si può riprendere.</summary>
public sealed class QuizRun
{
    public bool IsExam { get; set; }
    public decimal Penalty { get; set; }
    public DateTime StartedAtUtc { get; set; }
    public DateTime? DeadlineUtc { get; set; }
    public int Current { get; set; }
    public List<QuizItem> Items { get; set; } = [];

    public static QuizRun Create(IReadOnlyList<Question> questions, QuizSettings settings, DateTime nowUtc, Random random)
    {
        var pool = questions.Where(q => !settings.OnlyWrong || q.LastWrong).ToArray();
        random.Shuffle(pool);
        return new()
        {
            IsExam = settings.IsExam,
            // Allenandosi non si perde niente e non c'è fretta.
            Penalty = settings.IsExam ? Math.Clamp(settings.Penalty, 0, 1) : 0,
            StartedAtUtc = nowUtc,
            DeadlineUtc = settings.IsExam && settings.Minutes is > 0 and var minutes ? nowUtc.AddMinutes(minutes) : null,
            Items = [.. pool.Take(Math.Clamp(settings.Count, 1, Math.Max(1, pool.Length))).Select(q => new QuizItem { QuestionId = q.Id, Order = Arrange(q, settings.ShuffleOptions, random) })]
        };
    }

    private static int[] Arrange(Question question, bool shuffle, Random random)
    {
        var order = Enumerable.Range(0, question.Options.Count).ToArray();
        // Vero e Falso restano sempre in quest'ordine.
        if (shuffle && !(order.Length == 2 && question.Options[0].Equals("vero", StringComparison.OrdinalIgnoreCase))) random.Shuffle(order);
        return order;
    }

    public string Serialize() => JsonSerializer.Serialize(this);

    /// <summary>Riprende un tentativo, togliendo le domande eliminate o con un numero di risposte cambiato nel frattempo.</summary>
    public static QuizRun Restore(string state, IReadOnlyList<Question> questions)
    {
        var run = JsonSerializer.Deserialize<QuizRun>(state)!;
        var sizes = questions.ToDictionary(q => q.Id, q => q.Options.Count);
        run.Items.RemoveAll(i => sizes.GetValueOrDefault(i.QuestionId) != i.Order.Length);
        run.Current = Math.Clamp(run.Current, 0, Math.Max(0, run.Items.Count - 1));
        return run;
    }

    public void Choose(QuizItem item, Question question, int option)
    {
        if (item.Confirmed) return;
        if (question.IsMultiple) item.Chosen = item.Chosen.Contains(option) ? [.. item.Chosen.Where(c => c != option)] : [.. item.Chosen, option];
        // Una seconda scelta sulla stessa risposta la toglie: con le penalità si può voler lasciare in bianco.
        else item.Chosen = item.Chosen.Contains(option) ? [] : [option];
    }

    public QuizResult Grade(IReadOnlyList<Question> questions)
    {
        var byId = questions.ToDictionary(q => q.Id);
        var answers = Items.Where(i => byId.ContainsKey(i.QuestionId)).Select(i =>
        {
            var question = byId[i.QuestionId];
            return new QuizAnswer(question, i, i.Chosen.Length == 0 ? null : question.Correct.Order().SequenceEqual(i.Chosen.Order()));
        }).ToList();
        var (correct, wrong) = (answers.Count(a => a.IsCorrect == true), answers.Count(a => a.IsCorrect == false));
        return new(answers, correct, wrong, Math.Max(0, Math.Round(correct - wrong * Penalty, 2)), answers.Count);
    }
}

public sealed class QuizItem
{
    public int QuestionId { get; set; }
    /// <summary>Ordine in cui si mostrano le risposte. Chosen usa invece le posizioni originali.</summary>
    public int[] Order { get; set; } = [];
    public int[] Chosen { get; set; } = [];
    public bool Confirmed { get; set; }
}

/// <summary>IsCorrect è null se la risposta è stata lasciata in bianco.</summary>
public sealed record QuizAnswer(Question Question, QuizItem Item, bool? IsCorrect);
public sealed record QuizResult(IReadOnlyList<QuizAnswer> Answers, int Correct, int Wrong, decimal Score, int MaxScore)
{
    public int Percent => PercentOf(Score, MaxScore);
    public int Thirtieths => ThirtiethsOf(Score, MaxScore);
    public static string Tally(int correct, int wrong, int max) => $"{correct} {(correct == 1 ? "giusta" : "giuste")}, {wrong} {(wrong == 1 ? "sbagliata" : "sbagliate")}, {max - correct - wrong} in bianco";
    public static int PercentOf(decimal score, int max) => max == 0 ? 0 : (int)Math.Round(score * 100 / max, MidpointRounding.AwayFromZero);
    public static int ThirtiethsOf(decimal score, int max) => max == 0 ? 0 : (int)Math.Round(score * 30 / max, MidpointRounding.AwayFromZero);

    /// <summary>Risultati per tag, dai più deboli. Vuoto se i tag non distinguono almeno due argomenti.</summary>
    public IReadOnlyList<(string Tag, int Correct, int Total)> Topics
    {
        get
        {
            var topics = Answers.SelectMany(a => (a.Question.Tags ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct().Select(tag => (tag, a.IsCorrect)))
                .GroupBy(x => x.tag).Select(g => (Tag: g.Key, Correct: g.Count(x => x.IsCorrect == true), Total: g.Count()))
                .OrderBy(t => (double)t.Correct / t.Total).ThenByDescending(t => t.Total).ThenBy(t => t.Tag).ToList();
            return topics.Count > 1 ? topics : [];
        }
    }
}
