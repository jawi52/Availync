using Availync.Core.Models;
using Availync.Engine.Ranking;
using Xunit;

namespace Availync.Tests.Ranking;

public class ScoreCalculatorTests
{
    private readonly ScoreCalculator _calc = new(new RankingWeights());

    [Fact]
    public void Default_weights_are_valid_and_sum_to_one()
    {
        var w = new RankingWeights();
        w.Validate(); // must not throw
        Assert.Equal(1.0, w.WeightSum, 9);
    }

    [Fact]
    public void Bad_weights_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => new RankingWeights { Distance = 0.5 }.Validate());
        Assert.Throws<ArgumentException>(() => new RankingWeights { Skill = -0.1, Distance = 0.35 }.Validate());
        Assert.Throws<ArgumentException>(() => new RankingWeights { GlobalMeanRating = 9 }.Validate());
        Assert.Throws<ArgumentException>(() => new ScoreCalculator(new RankingWeights { Rating = 0.9 }));
    }

    [Fact]
    public void All_components_and_total_stay_within_zero_and_one()
    {
        var rnd = new Random(42);
        var statuses = new[] { BudgetStatus.WithinBudget, BudgetStatus.PotentiallyWithinBudget,
                               BudgetStatus.QuoteRequired, BudgetStatus.OverBudget };

        for (int i = 0; i < 2000; i++)
        {
            // Deliberately includes nonsense: negatives and huge numbers.
            var s = _calc.Calculate(
                extraSkills: rnd.Next(-5, 100),
                distanceKm: rnd.NextDouble() * 200 - 20,
                searchRadiusKm: rnd.Next(0, 50),
                ratingAvg: rnd.NextDouble() * 8 - 1,
                reviewCount: rnd.Next(-5, 5000),
                completedJobs: rnd.Next(-5, 100000),
                claimedYears: rnd.Next(0, 3) == 0 ? null : rnd.Next(-5, 80),
                budgetStatus: statuses[rnd.Next(statuses.Length)]);

            foreach (var v in new[] { s.Skill, s.Distance, s.Rating, s.CompletedJobs,
                                      s.Experience, s.Budget, s.Total })
                Assert.InRange(v, 0.0, 1.0);
        }
    }

    [Fact]
    public void One_five_star_review_does_not_beat_forty_reviews_averaging_4_7()
    {
        double few = _calc.RatingScore(5.0, 1);
        double many = _calc.RatingScore(4.7, 40);
        Assert.True(many > few);
    }

    [Fact]
    public void No_reviews_gives_the_global_mean()
    {
        Assert.Equal(4.0, _calc.BayesianRating(0.0, 0), 9);
    }

    [Fact]
    public void Distance_score_is_linear_and_handles_zero_radius()
    {
        Assert.Equal(1.0, _calc.DistanceScore(0, 10), 9);
        Assert.Equal(0.5, _calc.DistanceScore(5, 10), 9);
        Assert.Equal(0.0, _calc.DistanceScore(10, 10), 9);
        Assert.Equal(0.0, _calc.DistanceScore(15, 10), 9);   // beyond the radius is clamped
        Assert.Equal(0.0, _calc.DistanceScore(3, 0), 9);      // no divide by zero
    }

    [Fact]
    public void Completed_jobs_curve_saturates()
    {
        Assert.Equal(0.0, _calc.CompletedJobsScore(0), 9);
        Assert.Equal(1.0, _calc.CompletedJobsScore(50), 9);
        Assert.Equal(1.0, _calc.CompletedJobsScore(500), 9);
        // Early jobs matter more than later ones:
        double early = _calc.CompletedJobsScore(5) - _calc.CompletedJobsScore(0);
        double late = _calc.CompletedJobsScore(50) - _calc.CompletedJobsScore(45);
        Assert.True(early > late);
    }

    [Fact]
    public void Experience_is_capped_and_null_counts_as_zero()
    {
        Assert.Equal(_calc.ExperienceScore(10), _calc.ExperienceScore(40), 9);
        Assert.Equal(_calc.ExperienceScore(0), _calc.ExperienceScore(null), 9);
    }

    [Fact]
    public void Ten_claimed_years_and_two_jobs_does_not_beat_four_years_and_thirty_eight_jobs()
    {
        // Same distance, skills and budget for both. Only the trust signals differ.
        var experiencedButUnproven = _calc.Calculate(3, 2.3, 10, 5.0, 2, 2, 10, BudgetStatus.WithinBudget);
        var proven = _calc.Calculate(3, 2.3, 10, 4.7, 38, 38, 4, BudgetStatus.WithinBudget);
        Assert.True(proven.Total > experiencedButUnproven.Total);
    }
}