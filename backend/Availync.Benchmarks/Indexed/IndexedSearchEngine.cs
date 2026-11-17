using Availync.Benchmarks.Baseline;
using Availync.Core.Contracts;
using Availync.Core.Models;
using Availync.Engine.Spatial;

namespace Availync.Benchmarks.Indexed;

public class IndexedSearchEngine : IRankingEngine
{
    private readonly UniformSpatialGrid _spatialGrid;
    private readonly Dictionary<int, HashSet<int>> _categoryIndex = new();
    private readonly Dictionary<(int CategoryId, int SkillId), HashSet<int>> _skillIndex = new();
    private readonly Dictionary<int, Provider> _providers = new();

    public IndexedSearchEngine(double cellSizeDegrees = UniformSpatialGrid.DefaultCellSizeDegrees)
    {
        _spatialGrid = new UniformSpatialGrid(cellSizeDegrees);
    }

    public int ProviderCount => _providers.Count;

    public void Index(IEnumerable<Provider> providers)
    {
        foreach (var provider in providers)
        {
            Insert(provider);
        }
    }

    public void Insert(Provider provider)
    {
        Remove(provider.Id);

        _providers[provider.Id] = provider;
        _spatialGrid.Insert(provider.Id, provider.Latitude, provider.Longitude);

        foreach (var (categoryId, service) in provider.Services)
        {
            if (!_categoryIndex.TryGetValue(categoryId, out var catSet))
            {
                catSet = new HashSet<int>();
                _categoryIndex[categoryId] = catSet;
            }
            catSet.Add(provider.Id);

            foreach (var skillId in service.SkillIds)
            {
                var skillKey = (categoryId, skillId);
                if (!_skillIndex.TryGetValue(skillKey, out var skillSet))
                {
                    skillSet = new HashSet<int>();
                    _skillIndex[skillKey] = skillSet;
                }
                skillSet.Add(provider.Id);
            }
        }
    }

    public void Remove(int providerId)
    {
        if (!_providers.Remove(providerId, out var provider))
            return;

        _spatialGrid.Remove(providerId);

        foreach (var (categoryId, service) in provider.Services)
        {
            if (_categoryIndex.TryGetValue(categoryId, out var catSet))
            {
                catSet.Remove(providerId);
                if (catSet.Count == 0) _categoryIndex.Remove(categoryId);
            }

            foreach (var skillId in service.SkillIds)
            {
                var skillKey = (categoryId, skillId);
                if (_skillIndex.TryGetValue(skillKey, out var skillSet))
                {
                    skillSet.Remove(providerId);
                    if (skillSet.Count == 0) _skillIndex.Remove(skillKey);
                }
            }
        }
    }

    public void UpdateLocation(int providerId, double lat, double lon)
    {
        if (_providers.TryGetValue(providerId, out var provider))
        {
            provider.Latitude = lat;
            provider.Longitude = lon;
            _spatialGrid.Update(providerId, lat, lon);
        }
    }

    public SearchResponse Search(SearchQuery query, IEnumerable<Provider>? candidates = null)
    {
        ArgumentNullException.ThrowIfNull(query);

        var stageCounts = new List<StageCount>
        {
            new("Total", _providers.Count)
        };

        if (!_categoryIndex.TryGetValue(query.CategoryId, out var categoryCandidates) || categoryCandidates.Count == 0)
        {
            stageCounts.Add(new("Category", 0));
            return new SearchResponse { Results = [], StageCounts = stageCounts };
        }

        HashSet<int> candidateIds = new(categoryCandidates);
        stageCounts.Add(new("Category", candidateIds.Count));

        if (query.RequiredSkillIds.Count > 0)
        {
            foreach (var skillId in query.RequiredSkillIds)
            {
                var key = (query.CategoryId, skillId);
                if (_skillIndex.TryGetValue(key, out var skillCandidates))
                {
                    candidateIds.IntersectWith(skillCandidates);
                    if (candidateIds.Count == 0) break;
                }
                else
                {
                    candidateIds.Clear();
                    break;
                }
            }
        }
        stageCounts.Add(new("Skills", candidateIds.Count));

        if (candidateIds.Count == 0)
        {
            return new SearchResponse { Results = [], StageCounts = stageCounts };
        }

        var spatialCandidates = _spatialGrid.QueryRadius(query.CustomerLatitude, query.CustomerLongitude, query.SearchRadiusKm);
        candidateIds.IntersectWith(spatialCandidates);
        stageCounts.Add(new("SpatialGrid", candidateIds.Count));

        var surviving = new List<(Provider Provider, ProviderServiceListing Service, double DistanceKm, BudgetStatus BudgetStatus)>();

        int passedExactSpatial = 0;
        int passedAvailability = 0;
        int passedRating = 0;
        int passedExperience = 0;
        int passedBudget = 0;

        foreach (var id in candidateIds)
        {
            if (!_providers.TryGetValue(id, out var p))
                continue;

            if (!p.Services.TryGetValue(query.CategoryId, out var service))
                continue;

            double dist = NaiveBaselineSearch.ComputeHaversineDistance(
                query.CustomerLatitude, query.CustomerLongitude, p.Latitude, p.Longitude);

            if (dist > query.SearchRadiusKm || dist > p.ServiceRadiusKm)
                continue;
            passedExactSpatial++;

            if (query.RequestedStartUtc.HasValue && query.RequestedEndUtc.HasValue)
            {
                if (!IsAvailable(p, query.RequestedStartUtc.Value, query.RequestedEndUtc.Value))
                    continue;
            }
            passedAvailability++;

            if (query.MinRating.HasValue && p.RatingAvg < query.MinRating.Value)
                continue;
            passedRating++;

            if (query.MinExperienceYears.HasValue && (p.ClaimedExperienceYears ?? 0) < query.MinExperienceYears.Value)
                continue;
            passedExperience++;

            var (budgetStatus, passesBudget) = EvaluateBudget(service, query.Budget);
            if (!passesBudget)
                continue;
            passedBudget++;

            surviving.Add((p, service, dist, budgetStatus));
        }

        stageCounts.Add(new("SpatialExact", passedExactSpatial));
        stageCounts.Add(new("Availability", passedAvailability));
        stageCounts.Add(new("Rating", passedRating));
        stageCounts.Add(new("Experience", passedExperience));
        stageCounts.Add(new("Budget", passedBudget));

        var ranked = surviving
            .Select(s => new ProviderMatch
            {
                ProviderId = s.Provider.Id,
                RankingScore = Math.Round(ComputeScore(s.Provider, s.DistanceKm, query.SearchRadiusKm, s.BudgetStatus), 3),
                DistanceKm = Math.Round(s.DistanceKm, 2),
                BudgetStatus = s.BudgetStatus,
                QuotedPrice = s.Service.PriceModel == PricingModel.Quote ? null : s.Service.PriceAmount
            })
            .OrderByDescending(m => m.RankingScore)
            .ThenBy(m => m.DistanceKm)
            .ThenBy(m => m.ProviderId)
            .Take(Math.Max(1, query.TopK))
            .ToList();

        return new SearchResponse
        {
            Results = ranked,
            StageCounts = stageCounts
        };
    }

    private static double ComputeScore(Provider p, double distanceKm, double maxRadiusKm, BudgetStatus budgetStatus)
    {
        double ratingScore = (p.RatingAvg / 5.0) * 35.0;
        double jobScore = Math.Min(p.CompletedJobs / 50.0, 1.0) * 25.0;
        double proximityFraction = maxRadiusKm > 0 ? Math.Max(0.0, 1.0 - (distanceKm / maxRadiusKm)) : 1.0;
        double proximityScore = proximityFraction * 25.0;

        double budgetScore = budgetStatus switch
        {
            BudgetStatus.WithinBudget => 15.0,
            BudgetStatus.PotentiallyWithinBudget => 10.0,
            BudgetStatus.QuoteRequired => 8.0,
            _ => 0.0
        };

        return ratingScore + jobScore + proximityScore + budgetScore;
    }

    private static bool IsAvailable(Provider provider, DateTime startUtc, DateTime endUtc)
    {
        foreach (var job in provider.BookedJobs)
        {
            if (job.Start < endUtc && startUtc < job.End)
                return false;
        }

        foreach (var exc in provider.Exceptions)
        {
            if (!exc.IsAvailable && exc.StartsAtUtc < endUtc && startUtc < exc.EndsAtUtc)
                return false;
        }

        foreach (var exc in provider.Exceptions)
        {
            if (exc.IsAvailable && exc.StartsAtUtc <= startUtc && exc.EndsAtUtc >= endUtc)
                return true;
        }

        var startLocal = startUtc.AddHours(5);
        var endLocal = endUtc.AddHours(5);
        int day = (int)startLocal.DayOfWeek;
        int startMin = startLocal.Hour * 60 + startLocal.Minute;
        int endMin = (endLocal.Date > startLocal.Date) ? 1440 : endLocal.Hour * 60 + endLocal.Minute;

        foreach (var rule in provider.WeeklyRules)
        {
            if (rule.DayOfWeek == day && rule.StartMinute <= startMin && rule.EndMinute >= endMin)
                return true;
        }

        return false;
    }

    private static (BudgetStatus Status, bool PassesFilter) EvaluateBudget(ProviderServiceListing service, decimal? budget)
    {
        if (service.PriceModel == PricingModel.Quote)
            return (BudgetStatus.QuoteRequired, true);

        if (!budget.HasValue)
            return (BudgetStatus.WithinBudget, true);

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
}
