namespace Availync.Core.Models;

public enum PricingModel { Fixed, Starting, Hourly, Quote }
public enum BudgetStatus { WithinBudget, PotentiallyWithinBudget, QuoteRequired, OverBudget }
public enum JobStatus { Accepted, InProgress, Completed, Cancelled }
public enum RequestStatus { Open, Negotiating, Accepted, Cancelled }

// Half-open interval [Start, End)
public record TimeInterval(DateTime Start, DateTime End)
{
    public bool Overlaps(TimeInterval other) => Start < other.End && other.Start < End;
}

// Weekly recurring rule in local Pakistan time (UTC+5), minutes since midnight (0..1440)
public record WeeklyAvailabilityRule(int DayOfWeek, int StartMinute, int EndMinute);

// One-off dated exception in UTC
public record AvailabilityException(DateTime StartsAtUtc, DateTime EndsAtUtc, bool IsAvailable);

public record ProviderServiceListing(
    int ProviderServiceId,
    int CategoryId,
    string Title,
    PricingModel PriceModel,
    decimal? PriceAmount,
    HashSet<int> SkillIds
);

public class Provider
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public double ServiceRadiusKm { get; set; }
    public int? ClaimedExperienceYears { get; set; } // Self-reported
    public int CompletedJobs { get; set; }          // Real Availync completed jobs
    public double RatingAvg { get; set; }           // Real average rating
    public int ReviewCount { get; set; }
    public int PortfolioCount { get; set; }

    // Per-category service listings with skills and pricing
    public Dictionary<int, ProviderServiceListing> Services { get; set; } = new();

    // Availability rules
    public List<WeeklyAvailabilityRule> WeeklyRules { get; set; } = new();
    public List<AvailabilityException> Exceptions { get; set; } = new();
    public List<TimeInterval> BookedJobs { get; set; } = new();
}

public class SearchQuery
{
    public int CategoryId { get; set; }
    public HashSet<int> RequiredSkillIds { get; set; } = new();
    public double CustomerLatitude { get; set; }
    public double CustomerLongitude { get; set; }
    public double SearchRadiusKm { get; set; }
    public DateTime? RequestedStartUtc { get; set; }
    public DateTime? RequestedEndUtc { get; set; }
    public decimal? Budget { get; set; }
    public double? MinRating { get; set; }
    public int? MinExperienceYears { get; set; }
    public int TopK { get; set; } = 10;
}

public record StageCount(string Stage, int CandidatesPassed);

public class ProviderMatch
{
    public int ProviderId { get; set; }
    public double RankingScore { get; set; }
    public double DistanceKm { get; set; }
    public BudgetStatus BudgetStatus { get; set; }
    public decimal? QuotedPrice { get; set; }
    public List<string> ScoreExplanations { get; set; } = new();
}

public class SearchResponse
{
    public List<ProviderMatch> Results { get; set; } = new();
    public List<StageCount> StageCounts { get; set; } = new();
    public List<string> FailureDiagnoses { get; set; } = new();
}
