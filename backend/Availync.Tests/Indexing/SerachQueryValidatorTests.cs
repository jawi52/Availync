
using Availync.Core.Models;
using Availync.Engine.Indexing;
using Xunit;

namespace Availync.Tests.Indexing;

public class SearchQueryValidatorTests
{
    private static SearchQuery ValidQuery() => new()
    {
        CategoryId = 1,
        RequiredSkillIds = new HashSet<int> { 1, 2 },
        CustomerLatitude = 31.5204,
        CustomerLongitude = 74.3587,
        SearchRadiusKm = 20,
        Budget = 5000,
        MinRating = 4,
        MinExperienceYears = 2,
        TopK = 10,
        RequestedStartUtc = new DateTime(2026, 11, 15, 10, 0, 0, DateTimeKind.Utc),
        RequestedEndUtc = new DateTime(2026, 11, 15, 12, 0, 0, DateTimeKind.Utc)
    };

    [Fact]
    public void ValidQuery_ReturnsNoErrors()
    {
        var errors = SearchQueryValidator.Validate(ValidQuery());

        Assert.Empty(errors);
        Assert.True(SearchQueryValidator.IsValid(ValidQuery()));
    }

    [Fact]
    public void InvalidCategory_ReturnsError()
    {
        var query = ValidQuery();
        query.CategoryId = 0;

        Assert.Contains(SearchQueryValidator.Validate(query),
            error => error.Contains("CategoryId"));
    }

    [Fact]
    public void InvalidSkillId_ReturnsError()
    {
        var query = ValidQuery();
        query.RequiredSkillIds.Add(-1);

        Assert.Contains(SearchQueryValidator.Validate(query),
            error => error.Contains("skill IDs"));
    }

    [Theory]
    [InlineData(-91)]
    [InlineData(91)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void InvalidLatitude_ReturnsError(double latitude)
    {
        var query = ValidQuery();
        query.CustomerLatitude = latitude;

        Assert.Contains(SearchQueryValidator.Validate(query),
            error => error.Contains("CustomerLatitude"));
    }

    [Theory]
    [InlineData(-181)]
    [InlineData(181)]
    [InlineData(double.NaN)]
    [InlineData(double.NegativeInfinity)]
    public void InvalidLongitude_ReturnsError(double longitude)
    {
        var query = ValidQuery();
        query.CustomerLongitude = longitude;

        Assert.Contains(SearchQueryValidator.Validate(query),
            error => error.Contains("CustomerLongitude"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(201)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void InvalidRadius_ReturnsError(double radius)
    {
        var query = ValidQuery();
        query.SearchRadiusKm = radius;

        Assert.Contains(SearchQueryValidator.Validate(query),
            error => error.Contains("SearchRadiusKm"));
    }

    [Fact]
    public void NegativeBudget_ReturnsError()
    {
        var query = ValidQuery();
        query.Budget = -1;

        Assert.Contains(SearchQueryValidator.Validate(query),
            error => error.Contains("Budget"));
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(5.1)]
    [InlineData(double.NaN)]
    public void InvalidRating_ReturnsError(double rating)
    {
        var query = ValidQuery();
        query.MinRating = rating;

        Assert.Contains(SearchQueryValidator.Validate(query),
            error => error.Contains("MinRating"));
    }

    [Fact]
    public void NegativeExperience_ReturnsError()
    {
        var query = ValidQuery();
        query.MinExperienceYears = -1;

        Assert.Contains(SearchQueryValidator.Validate(query),
            error => error.Contains("MinExperienceYears"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void InvalidTopK_ReturnsError(int topK)
    {
        var query = ValidQuery();
        query.TopK = topK;

        Assert.Contains(SearchQueryValidator.Validate(query),
            error => error.Contains("TopK"));
    }

    [Fact]
    public void OnlyOneRequestedDate_ReturnsError()
    {
        var query = ValidQuery();
        query.RequestedEndUtc = null;

        Assert.Contains(SearchQueryValidator.Validate(query),
            error => error.Contains("must either both"));
    }

    [Fact]
    public void EndBeforeStart_ReturnsError()
    {
        var query = ValidQuery();
        query.RequestedEndUtc = query.RequestedStartUtc!.Value.AddHours(-1);

        Assert.Contains(SearchQueryValidator.Validate(query),
            error => error.Contains("later than"));
    }

    [Fact]
    public void MissingRequestedDates_AreAllowed()
    {
        var query = ValidQuery();
        query.RequestedStartUtc = null;
        query.RequestedEndUtc = null;

        Assert.Empty(SearchQueryValidator.Validate(query));
    }
}
