
using Availync.Engine.Indexing;
using Xunit;

namespace Availync.Tests.Indexing;

public class ProviderServiceIndexTests
{
    [Fact]
    public void IndexProvider_CategoryOnly_ReturnsProvider()
    {
        var index = new ProviderServiceIndex();

        index.IndexProvider(1, 10, Array.Empty<int>());

        var result = index.GetCandidates(10, new HashSet<int>());

        Assert.Contains(1, result);
        Assert.Single(result);
    }

    [Fact]
    public void GetCandidates_RequiresAllRequestedSkills()
    {
        var index = new ProviderServiceIndex();

        index.IndexProvider(1, 10, new[] { 1, 2, 3 });
        index.IndexProvider(2, 10, new[] { 1, 2 });
        index.IndexProvider(3, 10, new[] { 1, 3 });

        var result = index.GetCandidates(
            10,
            new HashSet<int> { 1, 2 });

        Assert.Equal(new[] { 1, 2 }, result.OrderBy(x => x));
    }

    [Fact]
    public void GetCandidates_DifferentCategoryDoesNotMatch()
    {
        var index = new ProviderServiceIndex();

        index.IndexProvider(1, 10, new[] { 1 });
        index.IndexProvider(2, 20, new[] { 1 });

        var result = index.GetCandidates(
            10,
            new HashSet<int> { 1 });

        Assert.Single(result);
        Assert.Contains(1, result);
        Assert.DoesNotContain(2, result);
    }

    [Fact]
    public void GetCandidates_MissingSkillReturnsEmpty()
    {
        var index = new ProviderServiceIndex();

        index.IndexProvider(1, 10, new[] { 1, 2 });

        var result = index.GetCandidates(
            10,
            new HashSet<int> { 99 });

        Assert.Empty(result);
    }

    [Fact]
    public void ReindexProvider_ReplacesOldSkills()
    {
        var index = new ProviderServiceIndex();

        index.IndexProvider(1, 10, new[] { 1, 2 });

        // Replace the provider's category 10 listing.
        index.IndexProvider(1, 10, new[] { 2, 3 });

        Assert.Empty(index.GetCandidates(
            10, new HashSet<int> { 1 }));

        Assert.Contains(1, index.GetCandidates(
            10, new HashSet<int> { 2 }));

        Assert.Contains(1, index.GetCandidates(
            10, new HashSet<int> { 3 }));
    }

    [Fact]
    public void ReindexProvider_PreservesOtherCategories()
    {
        var index = new ProviderServiceIndex();

        index.IndexProvider(1, 10, new[] { 1 });
        index.IndexProvider(1, 20, new[] { 2 });

        index.IndexProvider(1, 10, new[] { 3 });

        Assert.Contains(1, index.GetCandidates(
            10, new HashSet<int> { 3 }));

        Assert.Contains(1, index.GetCandidates(
            20, new HashSet<int> { 2 }));
    }

    [Fact]
    public void RemoveProvider_RemovesAllMemberships()
    {
        var index = new ProviderServiceIndex();

        index.IndexProvider(1, 10, new[] { 1, 2 });
        index.IndexProvider(1, 20, new[] { 3 });

        index.RemoveProvider(1);

        Assert.Empty(index.GetCandidates(
            10, new HashSet<int>()));

        Assert.Empty(index.GetCandidates(
            20, new HashSet<int>()));

        Assert.Empty(index.GetCandidates(
            10, new HashSet<int> { 1 }));
    }

    [Fact]
    public void RemoveProvider_DoesNotRemoveOtherProviders()
    {
        var index = new ProviderServiceIndex();

        index.IndexProvider(1, 10, new[] { 1 });
        index.IndexProvider(2, 10, new[] { 1 });

        index.RemoveProvider(1);

        var result = index.GetCandidates(
            10, new HashSet<int> { 1 });

        Assert.Single(result);
        Assert.Contains(2, result);
    }

    [Fact]
    public void GetCandidates_WithoutRequiredSkillsReturnsCategoryProviders()
    {
        var index = new ProviderServiceIndex();

        index.IndexProvider(1, 10, new[] { 1 });
        index.IndexProvider(2, 10, new[] { 2 });
        index.IndexProvider(3, 20, new[] { 1 });

        var result = index.GetCandidates(
            10, new HashSet<int>());

        Assert.Equal(new[] { 1, 2 }, result.OrderBy(x => x));
    }

    [Fact]
    public void GetCandidates_UnknownCategoryReturnsEmpty()
    {
        var index = new ProviderServiceIndex();

        var result = index.GetCandidates(
            999, new HashSet<int>());

        Assert.Empty(result);
    }

    [Fact]
    public void Autocomplete_ReturnsInsertedServiceNames()
    {
        var index = new ProviderServiceIndex();

        index.InsertService(1, "Plumbing");
        index.InsertService(2, "Painting");
        index.InsertService(3, "Carpentry");

        var result = index.Autocomplete("plu").ToList();

        Assert.Contains("Plumbing", result);
        Assert.DoesNotContain("Painting", result);
    }
}
