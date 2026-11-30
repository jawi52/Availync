using Availync.Core.Models;

namespace Availync.Engine.Search;

public static class QueryOverrides
{

    public static SearchQuery Apply(SearchQuery query, SearchOverrides? overrides)
    {
        ArgumentNullException.ThrowIfNull(query);

        var copy = Clone(query);
        if (overrides is null) return copy;

        if (overrides.SearchRadiusKm is { } radius) copy.SearchRadiusKm = radius;
        if (overrides.MinRating is { } minRating) copy.MinRating = minRating;
        if (overrides.Budget is { } budget) copy.Budget = budget;
        return copy;
    }

    public static SearchQuery WithoutTimeWindow(SearchQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        var copy = Clone(query);
        copy.RequestedStartUtc = null;
        copy.RequestedEndUtc = null;
        return copy;
    }

    private static SearchQuery Clone(SearchQuery q) => new()
    {
        CategoryId = q.CategoryId,
        RequiredSkillIds = new HashSet<int>(q.RequiredSkillIds),
        CustomerLatitude = q.CustomerLatitude,
        CustomerLongitude = q.CustomerLongitude,
        SearchRadiusKm = q.SearchRadiusKm,
        RequestedStartUtc = q.RequestedStartUtc,
        RequestedEndUtc = q.RequestedEndUtc,
        Budget = q.Budget,
        MinRating = q.MinRating,
        MinExperienceYears = q.MinExperienceYears,
        TopK = q.TopK
    };
}
