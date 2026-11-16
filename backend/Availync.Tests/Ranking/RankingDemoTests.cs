using System.Globalization;
using Availync.Core.Models;
using Availync.Engine.Ranking;
using Xunit;
using Xunit.Abstractions;

namespace Availync.Tests.Ranking;

/// <summary>
/// A readable demo of the ranking module. It prints a table, so a person can SEE
/// what the engine does. It also asserts, so it still fails if the ranking breaks.
/// </summary>
public class RankingDemoTests
{
    private readonly ITestOutputHelper _out;
    public RankingDemoTests(ITestOutputHelper output) => _out = output;

    private const int Category = 1;
    private const double CustLat = 31.5204, CustLon = 74.3587; // Lahore centre, used as the customer

    private static Provider P(int id, string name, double latOffset, double lonOffset,
        double rating, int reviews, int jobs, int? years,
        PricingModel model, decimal? price, params int[] skills)
    {
        var p = new Provider
        {
            Id = id,
            Name = name,
            Latitude = CustLat + latOffset,
            Longitude = CustLon + lonOffset,
            ServiceRadiusKm = 20,
            RatingAvg = rating,
            ReviewCount = reviews,
            CompletedJobs = jobs,
            ClaimedExperienceYears = years
        };
        p.Services[Category] = new ProviderServiceListing(id, Category, "Electrician", model, price,
            new HashSet<int>(skills));
        return p;
    }

    private static SearchQuery Query(int topK) => new()
    {
        CategoryId = Category,
        RequiredSkillIds = new HashSet<int> { 1 },   // the customer needs skill 1
        CustomerLatitude = CustLat,
        CustomerLongitude = CustLon,
        SearchRadiusKm = 10,
        Budget = 1000,
        TopK = topK
    };

    [Fact]
    public void Demo_ranking_with_eight_providers()
    {
        var providers = new List<Provider>
        {
            P(1, "Ali Electric",   0.020, 0.000, 4.7, 38, 38,   4, PricingModel.Fixed,    800,  1, 2, 3, 4),
            P(2, "Bilal Sparks",   0.005, 0.000, 5.0,  2,  2,  10, PricingModel.Fixed,    700,  1, 2),
            P(3, "Chand Services", 0.040, 0.000, 4.2, 15, 12,   8, PricingModel.Starting, 600,  1, 2, 3),
            P(4, "Danish Pro",     0.010, 0.000, 4.9, 60, 70,  12, PricingModel.Fixed,    1500, 1, 2, 3, 4, 5),
            P(5, "Ehsan Quote",    0.030, 0.000, 4.5, 20, 25,   6, PricingModel.Quote,    null, 1, 2),
            P(6, "Farhan Hourly",  0.000, 0.020, 3.8,  8,  5,   2, PricingModel.Hourly,   400,  1),
            P(7, "Gul New",        0.015, 0.000, 0.0,  0,  0, null, PricingModel.Fixed,    500,  1),
            P(8, "Hamid Far",      0.080, 0.000, 4.8, 30, 40,  15, PricingModel.Fixed,    900,  1, 2, 3),
        };
        var names = providers.ToDictionary(p => p.Id, p => p.Name);
        var inv = CultureInfo.InvariantCulture;

        _out.WriteLine("CUSTOMER: needs skill 1, radius 10 km, budget 1000 PKR, wants the top 5");
        _out.WriteLine("");

        // Step 1: who is removed before ranking? (U1 only removes OverBudget.)
        _out.WriteLine("STEP 1 - REMOVED BEFORE RANKING");
        foreach (var p in providers)
        {
            var status = BudgetClassifier.Classify(p.Services[Category], 1000);
            if (status == BudgetStatus.OverBudget)
                _out.WriteLine($"  {p.Name}: price {p.Services[Category].PriceAmount} is over the budget of 1000");
        }
        _out.WriteLine("");

        // Step 2: rank. The engine scores every remaining provider and keeps the best 5 with the heap.
        var engine = new RankingEngine();
        var response = engine.Search(Query(topK: 5), providers);

        _out.WriteLine("STEP 2 - TOP 5 (best first)");
        int rank = 1;
        foreach (var m in response.Results)
        {
            _out.WriteLine(string.Format(inv, "  #{0} {1}  score {2:F3}  {3:F2} km  {4}",
                rank++, names[m.ProviderId].PadRight(15), m.RankingScore, m.DistanceKm, m.BudgetStatus));
            foreach (var reason in m.ScoreExplanations)
                _out.WriteLine("       - " + reason);
        }
        _out.WriteLine("");

        // Step 3: prove the heap agrees with "score everyone, sort everything, take 5".
        var fullOrder = engine.Search(Query(topK: 1000), providers).Results.Select(r => r.ProviderId).ToList();
        var heapTop = response.Results.Select(r => r.ProviderId).ToList();
        var sortedTop = fullOrder.Take(5).ToList();

        _out.WriteLine("STEP 3 - HEAP VERSUS FULL SORT");
        _out.WriteLine("  Heap top 5 : " + string.Join(", ", heapTop.Select(id => names[id])));
        _out.WriteLine("  Sort top 5 : " + string.Join(", ", sortedTop.Select(id => names[id])));
        _out.WriteLine("  Same result: " + heapTop.SequenceEqual(sortedTop));

        // Asserts: the demo fails if the module breaks.
        Assert.Equal(5, response.Results.Count);
        Assert.DoesNotContain(response.Results, m => m.ProviderId == 4);  // Danish is over budget
        Assert.Equal(sortedTop, heapTop);
        Assert.Equal(1, response.Results[0].ProviderId);                  // Ali beats Bilal's 10 claimed years
    }
}