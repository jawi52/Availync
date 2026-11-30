using System.Globalization;
using Availync.Core.Contracts;
using Availync.Core.Models;
using Availync.Engine.Spatial;

namespace Availync.Engine.Ranking;

public class RankingEngine : IRankingEngine
{
    private readonly ScoreCalculator _calc;
    private readonly RankingWeights _w;

    public RankingEngine() : this(new RankingWeights()) { }

    public RankingEngine(RankingWeights weights)
    {
        _w = weights;
        _calc = new ScoreCalculator(weights);
    }

    public SearchResponse Search(SearchQuery query, IEnumerable<Provider> candidates)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(candidates);

        HaversineDistance.CalculateKm(
            query.CustomerLatitude, query.CustomerLongitude,
            query.CustomerLatitude, query.CustomerLongitude);

        var response = new SearchResponse();
        var scored = new List<(RankedCandidate Key, ProviderMatch Match)>();

        foreach (var p in candidates)
        {

            if (!p.Services.TryGetValue(query.CategoryId, out var listing)) continue;

            var status = BudgetClassifier.Classify(listing, query.Budget);
            if (status == BudgetStatus.OverBudget) continue;

            double distance;
            try
            {
                distance = HaversineDistance.CalculateKm(
                    query.CustomerLatitude, query.CustomerLongitude, p.Latitude, p.Longitude);
            }
            catch (ArgumentOutOfRangeException)
            {
                continue;
            }

            int extraSkills = listing.SkillIds.Count(id => !query.RequiredSkillIds.Contains(id));

            var s = _calc.Calculate(extraSkills, distance, query.SearchRadiusKm,
                p.RatingAvg, p.ReviewCount, p.CompletedJobs, p.ClaimedExperienceYears, status);

            var match = new ProviderMatch
            {
                ProviderId = p.Id,
                RankingScore = s.Total,
                DistanceKm = Math.Round(distance, 2),
                BudgetStatus = status,
                QuotedPrice = listing.PriceAmount,
                ScoreExplanations = BuildReasons(p, listing, query, distance, extraSkills, status)
            };

            scored.Add((new RankedCandidate(p.Id, s.Total, distance, p.CompletedJobs), match));
        }

        var byId = scored.ToDictionary(x => x.Key.ProviderId, x => x.Match);
        var top = TopKSelector.Select(scored.Select(x => x.Key), query.TopK,
                                      new RankedCandidateComparer());

        response.Results = top.Select(k => byId[k.ProviderId]).ToList();
        return response;
    }

    private List<string> BuildReasons(Provider p, ProviderServiceListing listing, SearchQuery q,
                                      double distance, int extraSkills, BudgetStatus status)
    {
        var inv = CultureInfo.InvariantCulture;
        var reasons = new List<string>();

        reasons.Add(string.Format(inv, "{0:F1} km away", distance));

        if (p.ReviewCount > 0)
            reasons.Add(string.Format(inv, "{0:F1} average rating from {1} reviews",
                p.RatingAvg, p.ReviewCount));
        else
            reasons.Add("No reviews yet, so the rating is pulled toward the platform average");

        if (p.CompletedJobs > 0)
            reasons.Add($"{p.CompletedJobs} jobs completed on Availync");
        else
            reasons.Add("No completed Availync jobs yet");

        if (extraSkills > 0)
            reasons.Add($"{extraSkills} extra relevant skill(s) beyond the ones you asked for");

        if (p.ClaimedExperienceYears is > 0)
            reasons.Add($"{p.ClaimedExperienceYears} years of experience (reported by the provider, not verified)");

        if (q.Budget is not null)
        {
            reasons.Add(status switch
            {
                BudgetStatus.WithinBudget => "Price is within your budget",
                BudgetStatus.PotentiallyWithinBudget => "Starting or hourly price fits your budget; the final cost may be higher",
                BudgetStatus.QuoteRequired => "Price on request: ask for a quote",
                _ => ""
            });
        }
        else if (status == BudgetStatus.QuoteRequired)
        {
            reasons.Add("Price on request: ask for a quote");
        }

        return reasons;
    }
}
