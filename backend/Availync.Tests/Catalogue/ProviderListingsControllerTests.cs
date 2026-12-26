using Availync.Api.Auth;
using Availync.Api.Contracts;
using Availync.Api.Controllers;
using Availync.Api.Services;
using Availync.Data.Catalogue;
using Microsoft.AspNetCore.Mvc;

namespace Availync.Tests.Catalogue;

public sealed class ProviderListingsControllerTests
{
    [Fact]
    public async Task CreateListing_RejectsNullSkillIdsBeforeCallingRepository()
    {
        var repo = new FakeRepo();
        var controller = CreateController(repo);

        var result = await controller.CreateListing(
            new ProviderListingRequest
            {
                CategoryId = 1,
                Title = "Electrical repair",
                PriceModel = "Fixed",
                PriceAmount = 1500m,
                SkillIds = null!
            },
            CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal(0, repo.CreateCallCount);
    }

    [Theory]
    [InlineData("fixed", "Fixed")]
    [InlineData("STARTING", "Starting")]
    [InlineData("hOuRlY", "Hourly")]
    [InlineData("quote", "Quote")]
    public async Task CreateListing_NormalizesPriceModelToCanonicalValue(
        string supplied,
        string expected)
    {
        var repo = new FakeRepo();
        var controller = CreateController(repo);

        var result = await controller.CreateListing(
            new ProviderListingRequest
            {
                CategoryId = 1,
                Title = "Electrical repair",
                PriceModel = supplied,
                PriceAmount = supplied.Equals("quote", StringComparison.OrdinalIgnoreCase) ? null : 1500m,
                SkillIds = []
            },
            CancellationToken.None);

        Assert.IsType<CreatedAtActionResult>(result);
        Assert.Equal(expected, repo.LastCreatedModel?.PriceModel);
        Assert.Equal(1, repo.CreateCallCount);
    }

    private static ProviderListingsController CreateController(FakeRepo repo) =>
        new(new FakeUser(), repo, new FakeRefresher());

    private sealed class FakeUser : ICurrentUser
    {
        public int? UserId => 777201;
        public string? Email => "provider@example.test";
        public bool IsAuthenticated => true;
        public IEnumerable<string> Roles => ["Provider"];
        public int RequireUserId() => UserId!.Value;
    }

    private sealed class FakeRefresher : IProviderIndexRefresher
    {
        public Task RefreshProviderAsync(int providerId) => Task.CompletedTask;
    }

    private sealed class FakeRepo : IProviderListingRepository
    {
        public int CreateCallCount { get; private set; }
        public ProviderListingWriteModel? LastCreatedModel { get; private set; }

        public Task<IReadOnlyList<ProviderListing>> GetListingsAsync(
            int providerUserId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ProviderListing>>([]);

        public Task<int> CreateListingAsync(
            int providerUserId,
            ProviderListingWriteModel model,
            CancellationToken cancellationToken = default)
        {
            CreateCallCount++;
            LastCreatedModel = model;
            return Task.FromResult(123);
        }

        public Task<bool> UpdateListingAsync(
            int providerUserId,
            int listingId,
            ProviderListingWriteModel model,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<bool> DeleteListingAsync(
            int providerUserId,
            int listingId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(false);
    }
}
