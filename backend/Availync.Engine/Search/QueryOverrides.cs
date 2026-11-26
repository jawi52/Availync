using Availync.Core.Models;

namespace Availync.Engine.Search;

/// <summary>
/// Builds a COPY of a query with some values changed. The original query is never modified,
/// which is a project rule: a suggestion must never change what the customer asked for.
/// </summary>
public static class QueryOverrides
{
    /// <summary>Copies the query, then applies the overrides to the copy.</summary>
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

    /// <summary>A copy with the time window removed, used to see how many providers would match.</summary>
    public static SearchQuery WithoutTimeWindow(SearchQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        var copy = Clone(query);
        copy.RequestedStartUtc = null;
        copy.RequestedEndUtc = null;
        return copy;
    }

    // Every property is copied by hand. A test checks (with reflection) that none is forgotten,
    // so a field added to SearchQuery later cannot be silently dropped.
    private static SearchQuery Clone(SearchQuery q) => new()
    {
        CategoryId = q.CategoryId,
        RequiredSkillIds = new HashSet<int>(q.RequiredSkillIds), // new set, so the copy cannot change the original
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