using Availync.Core.Models;

namespace Availync.Engine.Ranking;

public record ScoreComponents(
    double Skill,
    double Distance,
    double Rating,
    double CompletedJobs,
    double Experience,
    double Budget,
    double Total);

public class ScoreCalculator
{
    private readonly RankingWeights _w;

    public ScoreCalculator(RankingWeights weights)
    {
        weights.Validate();
        _w = weights;
    }

    private static double Clamp01(double x) => double.IsNaN(x) ? 0 : Math.Min(1, Math.Max(0, x));

    public double SkillScore(int extraSkills) =>
        Clamp01((double)Math.Max(0, extraSkills) / _w.ExtraSkillsCap);

    public double DistanceScore(double distanceKm, double searchRadiusKm)
    {
        if (searchRadiusKm <= 0) return distanceKm <= 0 ? 1.0 : 0.0;
        return Clamp01(1.0 - distanceKm / searchRadiusKm);
    }

    public double BayesianRating(double ratingAvg, int reviewCount)
    {
        int v = Math.Max(0, reviewCount);
        double denominator = v + _w.PriorStrength;
        if (denominator <= 0) return _w.GlobalMeanRating;
        return (v * ratingAvg + _w.PriorStrength * _w.GlobalMeanRating) / denominator;
    }

    public double RatingScore(double ratingAvg, int reviewCount) =>
        Clamp01((BayesianRating(ratingAvg, reviewCount) - 1.0) / 4.0);

    public double CompletedJobsScore(int completedJobs)
    {
        int n = Math.Max(0, completedJobs);
        return Clamp01(Math.Log(1 + n) / Math.Log(1 + _w.CompletedJobsCap));
    }

    public double ExperienceScore(int? claimedYears)
    {
        int years = Math.Max(0, claimedYears ?? 0);
        return Clamp01((double)Math.Min(years, _w.ExperienceCapYears) / _w.ExperienceCapYears);
    }

    public double BudgetScore(BudgetStatus status) => status switch
    {
        BudgetStatus.WithinBudget => _w.WithinBudgetScore,
        BudgetStatus.PotentiallyWithinBudget => _w.PotentiallyWithinBudgetScore,
        BudgetStatus.QuoteRequired => _w.QuoteRequiredScore,
        _ => 0.0
    };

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
