namespace Availync.Engine.Ranking;

/// <summary>
/// All tunable numbers of the ranking formula in one place.
/// The weights are a judgement call, NOT learned from data (say this in the viva).
/// </summary>
public record RankingWeights
{
    // ---- Weights: how much each component contributes. Must sum to 1. ----
    public double Skill { get; init; } = 0.10;          // extra relevant skills (modest)
    public double Distance { get; init; } = 0.25;
    public double Rating { get; init; } = 0.25;
    public double CompletedJobs { get; init; } = 0.20;  // real Availync jobs
    public double Experience { get; init; } = 0.05;     // self-reported, so LOW weight
    public double Budget { get; init; } = 0.15;

    // ---- Constants used by the component formulas ----

    // Bayesian rating: pulls providers with few reviews toward the global mean.
    public double GlobalMeanRating { get; init; } = 4.0;  // a guess, not computed from data
    public double PriorStrength { get; init; } = 5;       // "m": like 5 imaginary reviews at the mean

    // Caps make each curve saturate, so one huge number cannot dominate.
    public int ExtraSkillsCap { get; init; } = 5;
    public int CompletedJobsCap { get; init; } = 50;
    public int ExperienceCapYears { get; init; } = 10;

    // Budget component values (OverBudget never reaches the ranker).
    public double WithinBudgetScore { get; init; } = 1.0;
    public double PotentiallyWithinBudgetScore { get; init; } = 0.6;
    public double QuoteRequiredScore { get; init; } = 0.4;

    public double WeightSum => Skill + Distance + Rating + CompletedJobs + Experience + Budget;

    /// <summary>Fails fast on a bad configuration instead of silently producing wrong scores.</summary>
    public void Validate()
    {
        double[] weights = { Skill, Distance, Rating, CompletedJobs, Experience, Budget };
        if (weights.Any(w => !double.IsFinite(w)))
            throw new ArgumentException("Ranking weights must all be finite numbers.");

        if (weights.Any(w => w < 0))
            throw new ArgumentException("Ranking weights must not be negative.");

        // Tolerance because doubles like 0.1 + 0.2 are not exact.
        if (Math.Abs(WeightSum - 1.0) > 1e-9)
            throw new ArgumentException($"Ranking weights must sum to 1, but sum to {WeightSum}.");

        if (!double.IsFinite(GlobalMeanRating) || !double.IsFinite(PriorStrength))
            throw new ArgumentException("GlobalMeanRating and PriorStrength must be finite numbers.");

        if (PriorStrength < 0 || ExtraSkillsCap <= 0 || CompletedJobsCap <= 0 || ExperienceCapYears <= 0)
            throw new ArgumentException("Caps must be positive and PriorStrength must not be negative.");

        if (GlobalMeanRating < 1 || GlobalMeanRating > 5)
            throw new ArgumentException("GlobalMeanRating must be between 1 and 5.");

        double[] budgetScores =
        {
            WithinBudgetScore,
            PotentiallyWithinBudgetScore,
            QuoteRequiredScore
        };

        if (budgetScores.Any(score => !double.IsFinite(score)))
            throw new ArgumentException("Budget scoring values must all be finite numbers.");

        if (budgetScores.Any(score => score < 0 || score > 1))
            throw new ArgumentException("Budget scores must be between 0 and 1.");
    }
}
