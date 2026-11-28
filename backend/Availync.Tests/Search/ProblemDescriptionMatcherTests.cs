using Availync.Api.Search;
using Availync.Data.Catalogue;

namespace Availync.Tests.Search;

public sealed class ProblemDescriptionMatcherTests
{
    [Fact]
    public void Suggest_PrioritizesCategoryWithMatchingCatalogueSkills()
    {
        var categories = new[]
        {
            new CatalogueName(1, "Plumbing"),
            new CatalogueName(2, "Electrical")
        };

        IReadOnlyDictionary<int, IReadOnlyList<CatalogueName>> skills =
            new Dictionary<int, IReadOnlyList<CatalogueName>>
            {
                [1] = new[]
                {
                    new CatalogueName(10, "Pipe leak repair"),
                    new CatalogueName(11, "Faucet installation")
                },
                [2] = new[]
                {
                    new CatalogueName(20, "Wiring repair")
                }
            };

        var suggestions = ProblemDescriptionMatcher.Suggest(
            "There is a pipe leak under my kitchen sink",
            categories,
            skills);

        var best = Assert.Single(suggestions);
        Assert.Equal(1, best.CategoryId);
        Assert.Equal("Plumbing", best.CategoryName);
        Assert.Contains("Pipe leak repair", best.MatchingSkills);
        Assert.Contains("pipe", best.MatchedTerms);
        Assert.Contains("leak", best.MatchedTerms);
    }

    [Fact]
    public void Suggest_ReturnsNoResultsWhenNoCatalogueTermsMatch()
    {
        var suggestions = ProblemDescriptionMatcher.Suggest(
            "Please help with something unusual",
            new[] { new CatalogueName(1, "Plumbing") },
            new Dictionary<int, IReadOnlyList<CatalogueName>>
            {
                [1] = new[] { new CatalogueName(10, "Pipe leak repair") }
            });

        Assert.Empty(suggestions);
    }
}
