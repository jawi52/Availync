using Availync.Core.Contracts;
using Availync.Core.Models;

namespace Availync.Benchmarks.Baseline;

/// <summary>
/// Naive full-scan baseline search engine.
/// Evaluates every candidate provider sequentially without indexed pruning or spatial hierarchies.
/// 
/// DSA / Architectural Highlights:
/// - Baseline Control Group:
///   Serves as the algorithmic ground truth to verify the indexed engine's correctness.
/// - Exact Constraints:
///   Implements identical logic for category, skills, Haversine dual-radius boundaries,
///   weekly schedule rules, dated exceptions, active job overlaps, rating, experience, and budget.
/// - Time Complexity:
///   O(N * (S + R + E + J) + C log K) where:
///   N = total providers scanned,
///   S = skills count, R = rules count, E = exceptions count, J = booked jobs,
///   C = surviving candidates, K = TopK.
/// - Space Complexity:
///   O(C) memory to hold intermediate matching candidates.
/// </summary>
public class NaiveBaselineSearch : IRankingEngine
{
    private const double EarthRadiusKm = 6371.0;

    public SearchResponse Search(SearchQuery query, IEnumerable<Provider> candidates)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(candidates);

        var stageCounts = new List<StageCount>();
        var candidateList = candidates as IReadOnlyList<Provider> ?? candidates.ToList();
        stageCounts.Add(new StageCount("Total", candidateList.Count));

        var surviving = new List<(Provider Provider, ProviderServiceListing Service, double DistanceKm, BudgetStatus BudgetStatus)>();

        int passedCategory = 0;
        int passedSkills = 0;
        int passedSpatial = 0;
        int passedAvailability = 0;
        int passedRating = 0;
        int passedExperience = 0;
        int passedBudget = 0;

        foreach (var p in candidateList)
        {
            // 1. Category Constraint
            if (!p.Services.TryGetValue(query.CategoryId, out var service) || service == null)
            {
                continue;
            }
            passedCategory++;

            // 2. Skills Constraint (Provider must satisfy all requested skill IDs)
            if (query.RequiredSkillIds.Count > 0 && !query.RequiredSkillIds.IsSubsetOf(service.SkillIds))
            {
                continue;
            }
            passedSkills++;

            // 3. Spatial Constraint (Dual-radius Haversine check)
            double distance = ComputeHaversineDistance(
                query.CustomerLatitude, query.CustomerLongitude,
                p.Latitude, p.Longitude);

            if (distance > query.SearchRadiusKm || distance > p.ServiceRadiusKm)
            {
                continue;
            }
            passedSpatial++;

            // 4. Availability Constraint (Schedule, Exceptions, Booked Jobs)
            if (query.RequestedStartUtc.HasValue && query.RequestedEndUtc.HasValue)
            {
                var startUtc = query.RequestedStartUtc.Value;
                var endUtc = query.RequestedEndUtc.Value;

                if (!IsProviderAvailable(p, startUtc, endUtc))
                {
                    continue;
                }
            }
            passedAvailability++;

            // 5. Rating Constraint
            if (query.MinRating.HasValue && p.RatingAvg < query.MinRating.Value)
            {
                continue;
            }
            passedRating++;

            // 6. Experience Constraint
            if (query.MinExperienceYears.HasValue && (p.ClaimedExperienceYears ?? 0) < query.MinExperienceYears.Value)
            {
                continue;
            }
            passedExperience++;

            // 7. Budget Classification
            var (budgetStatus, isWithinBudgetFilter) = EvaluateBudget(service, query.Budget);
            if (!isWithinBudgetFilter)
            {
                continue;
            }
            passedBudget++;

            surviving.Add((p, service, distance, budgetStatus));
        }

        stageCounts.Add(new StageCount("Category", passedCategory));
        stageCounts.Add(new StageCount("Skills", passedSkills));
        stageCounts.Add(new StageCount("Spatial", passedSpatial));
        stageCounts.Add(new StageCount("Availability", passedAvailability));
        stageCounts.Add(new StageCount("Rating", passedRating));
        stageCounts.Add(new StageCount("Experience", passedExperience));
        stageCounts.Add(new StageCount("Budget", passedBudget));

        // 8. Deterministic Scoring & Top-K Ranking
        var rankedMatches = surviving
            .Select(s =>
            {
                double score = ComputeRankingScore(s.Provider, s.DistanceKm, query.SearchRadiusKm, s.BudgetStatus);
                var explanations = GenerateExplanations(s.Provider, s.DistanceKm, s.BudgetStatus, s.Service);

                return new ProviderMatch
                {
                    ProviderId = s.Provider.Id,
                    RankingScore = Math.Round(score, 3),
                    DistanceKm = Math.Round(s.DistanceKm, 2),
                    BudgetStatus = s.BudgetStatus,
                    QuotedPrice = s.Service.PriceModel == PricingModel.Quote ? null : s.Service.PriceAmount,
                    ScoreExplanations = explanations
                };
            })
            .OrderByDescending(m => m.RankingScore)
            .ThenBy(m => m.DistanceKm)
            .ThenBy(m => m.ProviderId) // Deterministic tie-breaker
            .Take(Math.Max(1, query.TopK))
            .ToList();

        // 9. Failure Diagnosis if no results found
        var diagnoses = GenerateDiagnoses(stageCounts, query);

        return new SearchResponse
        {
            Results = rankedMatches,
            StageCounts = stageCounts,
            FailureDiagnoses = diagnoses
        };
    }

    /// <summary>
    /// Computes straight-line great-circle distance between two geographic coordinates using the Haversine formula.
    /// </summary>
    public static double ComputeHaversineDistance(double lat1, double lon1, double lat2, double lon2)
    {
        double dLat = ToRadians(lat2 - lat1);
        double dLon = ToRadians(lon2 - lon1);

        double a = Math.Sin(dLat / 2.0) * Math.Sin(dLat / 2.0) +
                   Math.Cos(ToRadians(lat1)) * Math.Cos(ToRadians(lat2)) *
                   Math.Sin(dLon / 2.0) * Math.Sin(dLon / 2.0);

        double c = 2.0 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1.0 - a));
        return EarthRadiusKm * c;
    }

    private static double ToRadians(double degrees) => degrees * (Math.PI / 180.0);

    /// <summary>
    /// Checks availability across booked jobs, dated exceptions, and weekly recurring rules.
    /// </summary>
    public static bool IsProviderAvailable(Provider provider, DateTime startUtc, DateTime endUtc)
    {
        var requestedInterval = new TimeInterval(startUtc, endUtc);

        // a. Check collisions with existing active bookings
        foreach (var job in provider.BookedJobs)
        {
            if (requestedInterval.Overlaps(job))
            {
                return false; // Provider is already booked
            }
        }

        // b. Check dated exceptions (UTC)
        foreach (var exc in provider.Exceptions)
        {
            var excInterval = new TimeInterval(exc.StartsAtUtc, exc.EndsAtUtc);
            if (requestedInterval.Overlaps(excInterval))
            {
                if (!exc.IsAvailable)
                {
                    return false; // Unavailable exception (e.g. holiday) always takes precedence
                }
            }
        }

        // Check if an available exception fully covers the requested window
        bool coveredByPositiveException = provider.Exceptions.Any(e =>
            e.IsAvailable && e.StartsAtUtc <= startUtc && e.EndsAtUtc >= endUtc);

        if (coveredByPositiveException)
        {
            return true;
        }

        // c. Check recurring weekly rules in Pakistan local time (UTC+5)
        var startLocal = startUtc.AddHours(5);
        var endLocal = endUtc.AddHours(5);

        // Standard service slots are within the same calendar day
        int dayOfWeek = (int)startLocal.DayOfWeek;
        int startMin = startLocal.Hour * 60 + startLocal.Minute;
        int endMin = (endLocal.Date > startLocal.Date)
            ? 1440
            : endLocal.Hour * 60 + endLocal.Minute;

        bool coveredByRule = provider.WeeklyRules.Any(rule =>
            rule.DayOfWeek == dayOfWeek &&
            rule.StartMinute <= startMin &&
            rule.EndMinute >= endMin);

        return coveredByRule;
    }

    private static (BudgetStatus Status, bool PassesFilter) EvaluateBudget(ProviderServiceListing service, decimal? budget)
    {
        if (service.PriceModel == PricingModel.Quote)
        {
            return (BudgetStatus.QuoteRequired, true);
        }

        if (!budget.HasValue)
        {
            return (BudgetStatus.WithinBudget, true);
        }

        decimal price = service.PriceAmount ?? 0m;

        if (service.PriceModel == PricingModel.Fixed)
        {
            return price <= budget.Value
                ? (BudgetStatus.WithinBudget, true)
                : (BudgetStatus.OverBudget, false);
        }

        if (service.PriceModel == PricingModel.Starting)
        {
            return price <= budget.Value
                ? (BudgetStatus.PotentiallyWithinBudget, true)
                : (BudgetStatus.OverBudget, false);
        }

        if (service.PriceModel == PricingModel.Hourly)
        {
            return price <= budget.Value
                ? (BudgetStatus.WithinBudget, true)
                : (BudgetStatus.OverBudget, false);
        }

        return (BudgetStatus.QuoteRequired, true);
    }

    private static double ComputeRankingScore(Provider p, double distanceKm, double maxRadiusKm, BudgetStatus budgetStatus)
    {
        // 1. Rating component: up to 35 points
        double ratingScore = (p.RatingAvg / 5.0) * 35.0;

        // 2. Completed jobs reliability: up to 25 points (logarithmic saturation at 50 jobs)
        double jobScore = Math.Min(p.CompletedJobs / 50.0, 1.0) * 25.0;

        // 3. Proximity score: up to 25 points (closer gives higher score)
        double proximityFraction = maxRadiusKm > 0 ? Math.Max(0.0, 1.0 - (distanceKm / maxRadiusKm)) : 1.0;
        double proximityScore = proximityFraction * 25.0;

        // 4. Budget score: up to 15 points
        double budgetScore = budgetStatus switch
        {
            BudgetStatus.WithinBudget => 15.0,
            BudgetStatus.PotentiallyWithinBudget => 10.0,
            BudgetStatus.QuoteRequired => 8.0,
            _ => 0.0
        };

        return ratingScore + jobScore + proximityScore + budgetScore;
    }

    private static List<string> GenerateExplanations(Provider p, double distanceKm, BudgetStatus budgetStatus, ProviderServiceListing service)
    {
        var explanations = new List<string>(4)
        {
            $"{p.RatingAvg:F1}/5.0 average rating ({p.ReviewCount} reviews)",
            $"{p.CompletedJobs} completed jobs on Availync",
            $"{distanceKm:F1} km away (within service area)",
            budgetStatus switch
            {
                BudgetStatus.WithinBudget => $"Within budget ({service.PriceModel}: PKR {service.PriceAmount:N0})",
                BudgetStatus.PotentiallyWithinBudget => $"Starting from PKR {service.PriceAmount:N0}",
                BudgetStatus.QuoteRequired => "Custom quote required",
                _ => "Price exceeds requested budget"
            }
        };

        return explanations;
    }

    private static List<string> GenerateDiagnoses(List<StageCount> stageCounts, SearchQuery query)
    {
        var diagnoses = new List<string>();

        var total = stageCounts.FirstOrDefault(s => s.Stage == "Total")?.CandidatesPassed ?? 0;
        var category = stageCounts.FirstOrDefault(s => s.Stage == "Category")?.CandidatesPassed ?? 0;
        var skills = stageCounts.FirstOrDefault(s => s.Stage == "Skills")?.CandidatesPassed ?? 0;
        var spatial = stageCounts.FirstOrDefault(s => s.Stage == "Spatial")?.CandidatesPassed ?? 0;
        var avail = stageCounts.FirstOrDefault(s => s.Stage == "Availability")?.CandidatesPassed ?? 0;
        var budget = stageCounts.FirstOrDefault(s => s.Stage == "Budget")?.CandidatesPassed ?? 0;

        if (category == 0 && total > 0)
        {
            diagnoses.Add($"No active providers currently offer services in Category #{query.CategoryId}.");
        }
        else if (skills == 0 && category > 0)
        {
            diagnoses.Add($"Providers exist in this category, but none match all {query.RequiredSkillIds.Count} requested skills.");
        }
        else if (spatial == 0 && skills > 0)
        {
            diagnoses.Add($"Providers were found for this category and skills, but none are within your {query.SearchRadiusKm:F1} km radius.");
        }
        else if (avail == 0 && spatial > 0)
        {
            diagnoses.Add("Providers match location and skills, but none are available during the requested time window.");
        }
        else if (budget == 0 && avail > 0)
        {
            diagnoses.Add($"Providers match all criteria, but their rates exceed your budget limit of PKR {query.Budget:N0}.");
        }

        return diagnoses;
    }
}
