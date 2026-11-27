using Availync.Data.Availability;

namespace Availync.Api.Controllers;

/// <summary>Validates and canonicalizes weekly windows before persistence.</summary>
public static class AvailabilityRuleMerger
{
    public static (IReadOnlyList<WeeklyRuleDto>? Rules, string? Error) ValidateAndMerge(
        IReadOnlyCollection<WeeklyRuleDto> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        foreach (var rule in rules)
        {
            if (rule.DayOfWeek is < 0 or > 6)
                return (null, "dayOfWeek must be between 0 (Sunday) and 6 (Saturday).");
            if (rule.StartMinute is < 0 or > 1439 || rule.EndMinute is < 1 or > 1440 || rule.StartMinute >= rule.EndMinute)
                return (null, "Each rule must satisfy 0 <= startMinute < endMinute <= 1440.");
        }

        // Sorting makes the merge O(n log n); touching intervals are joined because [a,b) U [b,c) = [a,c).
        var ordered = rules.OrderBy(r => r.DayOfWeek).ThenBy(r => r.StartMinute).ThenBy(r => r.EndMinute).ToArray();
        var merged = new List<WeeklyRuleDto>(ordered.Length);
        foreach (var rule in ordered)
        {
            if (merged.Count > 0)
            {
                var last = merged[^1];
                if (last.DayOfWeek == rule.DayOfWeek && rule.StartMinute <= last.EndMinute)
                {
                    merged[^1] = last with { EndMinute = Math.Max(last.EndMinute, rule.EndMinute) };
                    continue;
                }
            }
            merged.Add(rule);
        }
        return (merged, null);
    }
}
