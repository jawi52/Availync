using Availync.Core.Models;

namespace Availync.Engine.Ranking;

/// <summary>The six 0..1 components of one provider, plus the weighted total.</summary>
public record ScoreComponents(
    double Skill,
    double Distance,
    double Rating,
    double CompletedJobs,
    double Experience,
    double Budget,
    double Total);

/// <summary>
/// Pure math: no I/O, no state except the weights. Same input always gives the same output.
/// </summary>
public class ScoreCalculator
{
    private readonly RankingWeights _w;

    public ScoreCalculator(RankingWeights weights)
    {
        weights.Validate(); // fail early on a bad configuration
        _w = weights;
    }

    // Keeps any value inside 0..1 so bad input can never push the total outside the range.
    private static double Clamp01(double x) => double.IsNaN(x) ? 0 : Math.Min(1, Math.Max(0, x));

    /// Reward EXTRA skills beyond the required ones. Required skills are already guaranteed
    /// by the index stage, so they add nothing here. Linear up to a cap.
    public double SkillScore(int extraSkills) =>
        Clamp01((double)Math.Max(0, extraSkills) / _w.ExtraSkillsCap);

    /// Linear: 0 km gives 1.0, exactly at the search radius gives 0.0.
    /// Chosen because it is easy to explain. Exponential decay would be smoother but harder to justify.
    public double DistanceScore(double distanceKm, double searchRadiusKm)
    {
        if (searchRadiusKm <= 0) return distanceKm <= 0 ? 1.0 : 0.0; // avoid divide by zero
        return Clamp01(1.0 - distanceKm / searchRadiusKm);
    }

    /// Bayesian average on the 1..5 scale: (v*R + m*C) / (v + m).
    /// v = review count, R = provider average, m = prior strength, C = global mean.
    public double BayesianRating(double ratingAvg, int reviewCount)
    {
        int v = Math.Max(0, reviewCount);
        double denominator = v + _w.PriorStrength;
        if (denominator <= 0) return _w.GlobalMeanRating; // no reviews and m = 0
        return (v * ratingAvg + _w.PriorStrength * _w.GlobalMeanRating) / denominator;
    }

    /// Converts the Bayesian 1..5 rating to 0..1.
    public double RatingScore(double ratingAvg, int reviewCount) =>
        Clamp01((BayesianRating(ratingAvg, reviewCount) - 1.0) / 4.0);

    /// Saturating log curve: early jobs matter more than later ones.
    /// ln(1+n) / ln(1+cap), so n = 0 gives 0 and n >= cap gives 1.
    public double CompletedJobsScore(int completedJobs)
    {
        int n = Math.Max(0, completedJobs);
        return Clamp01(Math.Log(1 + n) / Math.Log(1 + _w.CompletedJobsCap));
    }

    /// Self-reported and unverified: capped, and it gets a low weight. Null counts as 0.
    public double ExperienceScore(int? claimedYears)
    {
        int years = Math.Max(0, claimedYears ?? 0);
        return Clamp01((double)Math.Min(years, _w.ExperienceCapYears) / _w.ExperienceCapYears);
    }

    /// OverBudget is excluded before ranking, so its 0 is only a safety net.
    public double BudgetScore(BudgetStatus status) => status switch
    {
        BudgetStatus.WithinBudget => _w.WithinBudgetScore,
        BudgetStatus.PotentiallyWithinBudget => _w.PotentiallyWithinBudgetScore,
        BudgetStatus.QuoteRequired => _w.QuoteRequiredScore,
        _ => 0.0
    };

    /// Weighted sum of all six components. Rounded to 6 decimals so two scores that are
    /// mathematically equal cannot differ in the 15th digit and silently skip the tie-break.
    public ScoreComponents Calculate(
        int extraSkills, double distanceKm, double searchRadiusKm,
        double ratingAvg, int reviewCount, int completedJobs,
        int? claimedYears, BudgetStatus budgetStatus)
    {
        double skill = SkillScore(extraSkills);
        double distance = DistanceScore(distanceKm, searchRadiusKm);
        double rating = RatingScore(ratingAvg, reviewCount);
        double jobs = CompletedJobsScore(completedJobs);
        double experience = ExperienceScore(claimedYears);
        double budget = BudgetScore(budgetStatus);

        double total = _w.Skill * skill + _w.Distance * distance + _w.Rating * rating
                     + _w.CompletedJobs * jobs + _w.Experience * experience + _w.Budget * budget;

        return new ScoreComponents(skill, distance, rating, jobs, experience, budget,
                                   Math.Round(Clamp01(total), 6));
    }
}