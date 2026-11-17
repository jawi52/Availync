
using Availync.Engine.Indexing;
using Xunit;

namespace Availync.Tests.Indexing;

public class CandidateRetrievalTests
{
    [Fact]
    public void Retrieval_ReturnsCategoryAndSkillStageCounts()
    {
        var index = new ProviderServiceIndex();

        index.IndexProvider(1, 10, new[] { 1, 2 });
        index.IndexProvider(2, 10, new[] { 1 });
        index.IndexProvider(3, 10, new[] { 2 });

        var result = index.GetCandidatesWithStageCounts(
            10, new HashSet<int> { 1, 2 });

        Assert.Equal(new[] { 1 }, result.CandidateIds);

        Assert.Equal(3, result.StageCounts[0].CandidatesPassed);
        Assert.Equal(2, result.StageCounts[1].CandidatesPassed);
        Assert.Equal(1, result.StageCounts[2].CandidatesPassed);
    }

    [Fact]
    public void Retrieval_RecordsSkillStagesInSmallestSetFirstOrder()
    {
        var index = new ProviderServiceIndex();

        index.IndexProvider(1, 10, new[] { 1, 2 });
        index.IndexProvider(2, 10, new[] { 1 });
        index.IndexProvider(3, 10, new[] { 2 });

        var result = index.GetCandidatesWithStageCounts(
            10, new HashSet<int> { 1, 2 });

        Assert.Equal("Category", result.StageCounts[0].Stage);
        Assert.Equal("Skill:1", result.StageCounts[1].Stage);
        Assert.Equal("Skill:2", result.StageCounts[2].Stage);
    }

    [Fact]
    public void Retrieval_WithoutRequiredSkillsReturnsCategoryProviders()
    {
        var index = new ProviderServiceIndex();

        index.IndexProvider(1, 10, new[] { 1 });
        index.IndexProvider(2, 10, new[] { 2 });

        var result = index.GetCandidatesWithStageCounts(
            10, new HashSet<int>());

        Assert.Equal(2, result.CandidateIds.Count);
        Assert.Single(result.StageCounts);
        Assert.Equal(2, result.StageCounts[0].CandidatesPassed);
    }

    [Fact]
    public void Retrieval_MissingSkillReturnsZeroCandidates()
    {
        var index = new ProviderServiceIndex();

        index.IndexProvider(1, 10, new[] { 1 });
        index.IndexProvider(2, 10, new[] { 1 });

        var result = index.GetCandidatesWithStageCounts(
            10, new HashSet<int> { 99 });

        Assert.Empty(result.CandidateIds);
        Assert.Equal(2, result.StageCounts[0].CandidatesPassed);
        Assert.Equal(0, result.StageCounts[1].CandidatesPassed);
    }

    [Fact]
    public void Retrieval_UnknownCategoryReturnsZeroAtEveryStage()
    {
        var index = new ProviderServiceIndex();

        var result = index.GetCandidatesWithStageCounts(
            999, new HashSet<int> { 1, 2 });

        Assert.Empty(result.CandidateIds);
        Assert.All(
            result.StageCounts,
            stage => Assert.Equal(0, stage.CandidatesPassed));
    }

    [Fact]
    public void Retrieval_StopsFilteringAfterNoCandidatesRemain()
    {
        var index = new ProviderServiceIndex();

        index.IndexProvider(1, 10, new[] { 1 });

        var result = index.GetCandidatesWithStageCounts(
            10, new HashSet<int> { 2, 3 });

        Assert.Empty(result.CandidateIds);
        Assert.Equal(3, result.StageCounts.Count);
        Assert.All(
            result.StageCounts.Skip(1),
            stage => Assert.Equal(0, stage.CandidatesPassed));
    }

    [Fact]
    public void ExistingGetCandidatesMethodStillWorks()
    {
        var index = new ProviderServiceIndex();

        index.IndexProvider(1, 10, new[] { 1 });
        index.IndexProvider(2, 10, new[] { 2 });

        var result = index.GetCandidates(
            10, new HashSet<int> { 1 });

        Assert.Single(result);
        Assert.Contains(1, result);
    }

    [Fact]
    public void Retrieval_RejectsInvalidSkillIds()
    {
        var index = new ProviderServiceIndex();

        Assert.Throws<ArgumentException>(() =>
            index.GetCandidatesWithStageCounts(
                10, new HashSet<int> { -1 }));
    }
}
