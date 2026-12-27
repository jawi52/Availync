using Availync.Core.Models;

namespace Availync.Engine.Indexing;

public static class SearchQueryValidator
{
    public static IReadOnlyList<string> Validate(SearchQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        var errors = new List<string>();

        if (query.CategoryId <= 0)
            errors.Add("CategoryId must be greater than 0.");

        if (query.RequiredSkillIds is null)
        {
            errors.Add("RequiredSkillIds cannot be null.");
        }
        else if (query.RequiredSkillIds.Any(id => id <= 0))
        {
            errors.Add("All required skill IDs must be greater than 0.");
        }

        if (!double.IsFinite(query.CustomerLatitude) ||
            query.CustomerLatitude < -90 ||
            query.CustomerLatitude > 90)
        {
            errors.Add("CustomerLatitude must be between -90 and 90.");
        }

        if (!double.IsFinite(query.CustomerLongitude) ||
            query.CustomerLongitude < -180 ||
            query.CustomerLongitude > 180)
        {
            errors.Add("CustomerLongitude must be between -180 and 180.");
        }

        if (!double.IsFinite(query.SearchRadiusKm) ||
            query.SearchRadiusKm <= 0 ||
            query.SearchRadiusKm > 200)
        {
            errors.Add("SearchRadiusKm must be greater than 0 and no more than 200.");
        }

        if (query.Budget.HasValue && query.Budget.Value < 0)
            errors.Add("Budget cannot be negative.");

        if (query.MinRating.HasValue &&
            (!double.IsFinite(query.MinRating.Value) ||
             query.MinRating.Value < 0 ||
             query.MinRating.Value > 5))
        {
            errors.Add("MinRating must be between 0 and 5.");
        }

        if (query.MinExperienceYears.HasValue &&
            query.MinExperienceYears.Value < 0)
        {
            errors.Add("MinExperienceYears cannot be negative.");
        }

        if (query.TopK < 1 || query.TopK > 100)
            errors.Add("TopK must be between 1 and 100.");

        if (query.AvailabilityToleranceMinutes is < 0 or > 120)
            errors.Add("AvailabilityToleranceMinutes must be between 0 and 120.");

        bool hasStart = query.RequestedStartUtc.HasValue;
        bool hasEnd = query.RequestedEndUtc.HasValue;

        if (hasStart != hasEnd)
        {
            errors.Add(
                "RequestedStartUtc and RequestedEndUtc must either both be supplied or both be omitted.");
        }
        else if (query.RequestedStartUtc is { } start &&
                 query.RequestedEndUtc is { } end)
        {
            if (start.Kind != DateTimeKind.Utc ||
                end.Kind != DateTimeKind.Utc)
            {
                errors.Add(
                    "RequestedStartUtc and RequestedEndUtc must have DateTimeKind.Utc.");
            }

            if (end <= start)
                errors.Add("RequestedEndUtc must be later than RequestedStartUtc.");
        }

        return errors;
    }

    public static bool IsValid(SearchQuery query)
    {
        return Validate(query).Count == 0;
    }
}
