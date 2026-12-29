namespace Mnemos.Services;

/// <summary>
/// FSRS-6 con i parametri predefiniti, senza variazione casuale degli intervalli.
/// Non conosce database né interfaccia: si può provare e sostituire da solo.
/// </summary>
public static class Fsrs
{
    private static readonly double[] W =
    [
        0.212, 1.2931, 2.3065, 8.2956, 6.4133, 0.8334, 3.0194, 0.001, 1.8722, 0.1666, 0.796,
        1.4835, 0.0614, 0.2629, 1.6483, 0.6014, 1.8729, 0.5425, 0.0912, 0.0658, 0.1542
    ];
    private static readonly TimeSpan[] LearningSteps = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(10)];
    private static readonly TimeSpan[] RelearningSteps = [TimeSpan.FromMinutes(10)];
    private const double Retention = 0.9;
    private const int MaximumDays = 36500;
    private static readonly double Decay = -W[20];
    private static readonly double Factor = Math.Pow(0.9, 1 / Decay) - 1;

    public static Memory Review(Memory? current, Rating rating, DateTime nowUtc)
    {
        double stability, difficulty;
        if (current is null)
        {
            stability = ClampStability(W[(int)rating - 1]);
            difficulty = ClampDifficulty(InitialDifficulty(rating));
        }
        else
        {
            var days = (int)Math.Floor((nowUtc - current.LastReviewUtc).TotalDays);
            stability = days < 1
                ? ShortTermStability(current.Stability, rating)
                : NextStability(current, rating, Retrievability(current.Stability, days));
            difficulty = NextDifficulty(current.Difficulty, rating);
        }

        var state = current?.State ?? CardState.Learning;
        if (state == CardState.Review)
        {
            return rating == Rating.Again
                ? new(CardState.Relearning, 0, stability, difficulty, nowUtc + RelearningSteps[0], nowUtc)
                : ToReview();
        }

        var steps = state == CardState.Learning ? LearningSteps : RelearningSteps;
        var step = current?.Step ?? 0;
        if (rating != Rating.Again && step >= steps.Length) return ToReview();
        return rating switch
        {
            Rating.Again => Stay(0, steps[0]),
            Rating.Hard => Stay(step, step > 0 ? steps[step] : steps.Length == 1 ? steps[0] * 1.5 : (steps[0] + steps[1]) / 2),
            Rating.Good when step + 1 < steps.Length => Stay(step + 1, steps[step + 1]),
            _ => ToReview()
        };

        Memory Stay(int nextStep, TimeSpan wait) => new(state, nextStep, stability, difficulty, nowUtc + wait, nowUtc);
        Memory ToReview() => new(CardState.Review, null, stability, difficulty, nowUtc.AddDays(IntervalDays(stability)), nowUtc);
    }

    /// <summary>Attesa in forma breve, per i pulsanti di valutazione.</summary>
    public static string Describe(TimeSpan wait) => wait.TotalMinutes < 60 ? $"{Math.Max(1, (int)Math.Round(wait.TotalMinutes))} min"
        : wait.TotalDays < 1 ? $"{(int)Math.Round(wait.TotalHours)} h"
        : wait.TotalDays < 30 ? $"{(int)Math.Round(wait.TotalDays)} g"
        : wait.TotalDays < 365 ? $"{wait.TotalDays / 30.4:0.#} mesi"
        : $"{wait.TotalDays / 365.25:0.#} anni";

    private static double Retrievability(double stability, int days) => Math.Pow(1 + Factor * Math.Max(0, days) / stability, Decay);
    private static int IntervalDays(double stability) =>
        (int)Math.Clamp(Math.Round(stability / Factor * (Math.Pow(Retention, 1 / Decay) - 1)), 1, MaximumDays);
    private static double InitialDifficulty(Rating rating) => W[4] - Math.Exp(W[5] * ((int)rating - 1)) + 1;

    private static double NextDifficulty(double difficulty, Rating rating)
    {
        var delta = -(W[6] * ((int)rating - 3));
        var damped = difficulty + (10 - difficulty) * delta / 9;
        return ClampDifficulty(W[7] * InitialDifficulty(Rating.Easy) + (1 - W[7]) * damped);
    }

    private static double ShortTermStability(double stability, Rating rating)
    {
        var increase = Math.Exp(W[17] * ((int)rating - 3 + W[18])) * Math.Pow(stability, -W[19]);
        if (rating != Rating.Again) increase = Math.Max(increase, 1);
        return ClampStability(stability * increase);
    }

    private static double NextStability(Memory memory, Rating rating, double retrievability)
    {
        var (s, d) = (memory.Stability, memory.Difficulty);
        if (rating == Rating.Again)
        {
            var longTerm = W[11] * Math.Pow(d, -W[12]) * (Math.Pow(s + 1, W[13]) - 1) * Math.Exp((1 - retrievability) * W[14]);
            return ClampStability(Math.Min(longTerm, s / Math.Exp(W[17] * W[18])));
        }
        var hard = rating == Rating.Hard ? W[15] : 1;
        var easy = rating == Rating.Easy ? W[16] : 1;
        return ClampStability(s * (1 + Math.Exp(W[8]) * (11 - d) * Math.Pow(s, -W[9]) * (Math.Exp((1 - retrievability) * W[10]) - 1) * hard * easy));
    }

    private static double ClampStability(double value) => Math.Max(value, 0.001);
    private static double ClampDifficulty(double value) => Math.Clamp(value, 1, 10);
}
