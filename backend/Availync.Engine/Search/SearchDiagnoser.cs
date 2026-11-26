using Availync.Core.Models;

namespace Availync.Engine.Search;

/// <summary>
/// Explains an EMPTY result using the cumulative funnel and the independent counts together.
/// - The funnel shows where the search ran out, but its numbers depend on the order of the checks.
/// - An independent count of 0 means that requirement ALONE removes every provider in the category.
/// Pure function: no state, same input gives the same output.
/// </summary>
public static class SearchDiagnoser
{
    /// <summary>Returns null when there are results, because there is nothing to explain.</summary>
    public static SearchDiagnosis? Diagnose(
        SearchQuery query,
        IReadOnlyList<StageCount> funnel,
        IReadOnlyList<IndependentCount> independent,
        int hitCount)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(funnel);
        ArgumentNullException.ThrowIfNull(independent);

        if (hitCount > 0) return null;

        // Case 1: nobody offers this category.
        int categoryCount = CountAt(funnel, SearchConstraint.Category);
        if (categoryCount == 0)
        {
            return new SearchDiagnosis(
                new[] { SearchConstraint.Category },
                "No provider is currently listed in this category.");
        }

        // Unexpected: providers passed every filter but nothing came back. Say so honestly.
        if (funnel.Count > 0 && funnel[^1].CandidatesPassed > 0)
        {
            return new SearchDiagnosis(
                Array.Empty<SearchConstraint>(),
                "Providers passed every filter, but none could be ranked. This should not happen and may be a bug.");
        }

        string offer = categoryCount == 1
            ? "1 provider offers this category"
            : $"{categoryCount} providers offer this category";

        var active = independent.Where(c => c.Constraint != SearchConstraint.Category).ToList();

        // Case 2: one or more requirements remove EVERYONE even on their own.
        var soleBlockers = active.Where(c => c.PassingAlone == 0).Select(c => c.Constraint).ToList();
        if (soleBlockers.Count > 0)
        {
            string reasons = string.Join(", and ", soleBlockers.Select(c => Reason(c, query)));
            return new SearchDiagnosis(soleBlockers, $"{offer}, but {reasons}.");
        }

        // Case 3: each requirement alone is met by someone, but nobody meets all of them.
        if (active.Count > 0)
        {
            int strictest = active.Min(c => c.PassingAlone);
            var limiting = active.Where(c => c.PassingAlone == strictest).Select(c => c.Constraint).ToList();
            string names = JoinWithAnd(limiting.Select(Name));

            string where = FirstEmptyStage(funnel) is { } stage
                ? $" The search ran out of providers at the {stage} check, but that point depends on the order the checks run in."
                : "";

            return new SearchDiagnosis(limiting, FormattableString.Invariant(
                $"{offer}. Each of your requirements is met by at least one of them on its own, but no provider meets all of them together. The strictest on its own is {names} (met by {strictest} of {categoryCount}).{where}"));
        }

        // Fallback: independent counts are switched off, so only the funnel is available.
        if (FirstEmptyStage(funnel) is { } emptyStage)
        {
            return new SearchDiagnosis(new[] { emptyStage }, FormattableString.Invariant(
                $"{offer}, but the search ran out of providers at the {emptyStage} check. Because the checks run one after another, an earlier check may also be too strict. Turn on independent counts for a clearer answer."));
        }

        return new SearchDiagnosis(
            Array.Empty<SearchConstraint>(),
            "No provider matched, but the reason could not be determined.");
    }

    private static int CountAt(IReadOnlyList<StageCount> funnel, SearchConstraint constraint) =>
        funnel.FirstOrDefault(f => f.Stage == constraint.ToString())?.CandidatesPassed ?? 0;

    private static SearchConstraint? FirstEmptyStage(IReadOnlyList<StageCount> funnel)
    {
        foreach (var stage in funnel)
        {
            if (stage.CandidatesPassed == 0 && Enum.TryParse<SearchConstraint>(stage.Stage, out var constraint))
                return constraint;
        }
        return null;
    }

    // Text that continues the sentence "N providers offer this category, but ..."
    private static string Reason(SearchConstraint constraint, SearchQuery query) => constraint switch
    {
        SearchConstraint.Skills => FormattableString.Invariant(
            $"none offers all {query.RequiredSkillIds.Count} skill(s) you asked for"),
        SearchConstraint.Location => FormattableString.Invariant(
            $"none is within {query.SearchRadiusKm:0.##} km of you and inside their own service area"),
        SearchConstraint.Availability => "none is free for the time you asked for",
        SearchConstraint.MinRating => FormattableString.Invariant(
            $"none has an average rating of at least {query.MinRating:0.0#} (providers with no reviews do not count)"),
        SearchConstraint.MinExperience => FormattableString.Invariant(
            $"none reports at least {query.MinExperienceYears} years of experience"),
        SearchConstraint.Budget => FormattableString.Invariant(
            $"none fits your budget of PKR {query.Budget:N0}"),
        _ => "none matches"
    };

    // Short customer-facing name of a requirement.
    private static string Name(SearchConstraint constraint) => constraint switch
    {
        SearchConstraint.Skills => "your skills",
        SearchConstraint.Location => "your location and radius",
        SearchConstraint.Availability => "your requested time",
        SearchConstraint.MinRating => "your minimum rating",
        SearchConstraint.MinExperience => "your minimum experience",
        SearchConstraint.Budget => "your budget",
        _ => constraint.ToString()
    };

    private static string JoinWithAnd(IEnumerable<string> items)
    {
        var list = items.ToList();
        return list.Count switch
        {
            0 => "",
            1 => list[0],
            _ => string.Join(", ", list.Take(list.Count - 1)) + " and " + list[^1]
        };
    }
}