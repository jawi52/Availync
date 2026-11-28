using System.Text.RegularExpressions;
using Availync.Data.Catalogue;

namespace Availync.Api.Search;

public sealed record ProblemCategorySuggestion(
    int CategoryId,
    string CategoryName,
    int MatchScore,
    IReadOnlyList<string> MatchedTerms,
    IReadOnlyList<string> MatchingSkills);

public static partial class ProblemDescriptionMatcher
{
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "and", "are", "at", "for", "from", "help", "i", "in", "is",
        "it", "me", "my", "of", "on", "or", "please", "problem", "the", "this",
        "to", "want", "with", "need", "issue"
    };

    public static IReadOnlyList<ProblemCategorySuggestion> Suggest(
        string description,
        IReadOnlyList<CatalogueName> categories,
        IReadOnlyDictionary<int, IReadOnlyList<CatalogueName>> skillsByCategory,
        int maxResults = 5)
    {
        ArgumentNullException.ThrowIfNull(description);
        ArgumentNullException.ThrowIfNull(categories);
        ArgumentNullException.ThrowIfNull(skillsByCategory);

        if (maxResults < 1)
            throw new ArgumentOutOfRangeException(nameof(maxResults));

        var problemTerms = Tokenize(description);
        if (problemTerms.Count == 0)
            return Array.Empty<ProblemCategorySuggestion>();

        return categories
            .Select(category =>
            {
                var categoryTerms = Tokenize(category.Name);
                skillsByCategory.TryGetValue(category.Id, out var skills);
                skills ??= Array.Empty<CatalogueName>();

                var matchedCategoryTerms = categoryTerms
                    .Where(problemTerms.Contains)
                    .OrderBy(term => term, StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                var matchingSkills = skills
                    .Where(skill => Tokenize(skill.Name).Any(problemTerms.Contains))
                    .Select(skill => skill.Name)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                var matchedTerms = matchedCategoryTerms
                    .Concat(matchingSkills.SelectMany(Tokenize))
                    .Where(problemTerms.Contains)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(term => term, StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                // Category-name matches receive a small tie-break weight; skills provide the detail.
                int score = matchedTerms.Length + matchedCategoryTerms.Length;

                return new ProblemCategorySuggestion(
                    category.Id,
                    category.Name,
                    score,
                    matchedTerms,
                    matchingSkills);
            })
            .Where(suggestion => suggestion.MatchScore > 0)
            .OrderByDescending(suggestion => suggestion.MatchScore)
            .ThenBy(suggestion => suggestion.CategoryId)
            .Take(maxResults)
            .ToArray();
    }

    private static HashSet<string> Tokenize(string value)
    {
        return TokenRegex().Matches(value)
            .Select(match => match.Value.ToLowerInvariant())
            .Where(term => !StopWords.Contains(term))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"[\p{L}\p{N}]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex TokenRegex();
}
