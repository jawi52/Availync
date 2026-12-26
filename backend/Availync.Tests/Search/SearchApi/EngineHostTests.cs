using Availync.Api.Search;
using Availync.Data.Catalogue;
using Availync.Data.Loading;
using Availync.Core.Models;
using Microsoft.Extensions.Logging.Abstractions;

namespace Availync.Tests.SearchApi;

public sealed class EngineHostTests
{
    [Fact]
    public async Task ProviderRefreshPublishesUpdatedProviderAndRemovesInactiveProvider()
    {
        var loader = new FakeProviderLoader();

        loader.Active[7] = ProviderWithName(
            7,
            "Old name");

        var catalogue = new FakeCatalogue();

        var host = new EngineHost(
            loader,
            catalogue,
            NullLogger<EngineHost>.Instance);

        await host.StartAsync(
            CancellationToken.None);

        loader.Active[7] = ProviderWithName(
            7,
            "Updated name");

        await host.RefreshProviderAsync(7);

        Assert.Equal(
            "Updated name",
            host.CurrentSnapshot.Providers[7].Name);

        loader.Active.Remove(7);

        await host.RefreshProviderAsync(7);

        Assert.False(
            host.CurrentSnapshot.Providers.ContainsKey(7));

        Assert.Equal(
            0,
            host.ProviderCount);
    }

    [Fact]
    public async Task AutocompleteUsesCategoryAndSkillCatalogues()
    {
        var host = new EngineHost(
            new FakeProviderLoader(),
            new FakeCatalogue(),
            NullLogger<EngineHost>.Instance);

        await host.StartAsync(
            CancellationToken.None);

        Assert.Contains(
            "Plumbing",
            host.Autocomplete(
                "category",
                "pl",
                null,
                8));

        Assert.Contains(
            "Pipe fitting",
            host.Autocomplete(
                "skill",
                "pi",
                3,
                8));

        Assert.Empty(
            host.Autocomplete(
                "skill",
                "pi",
                999,
                8));
    }

    private static Provider ProviderWithName(
        int id,
        string name)
    {
        return new Provider
        {
            Id = id,
            Name = name,
            Latitude = 31.52,
            Longitude = 74.35,
            ServiceRadiusKm = 15,

            Services = new Dictionary<int, ProviderServiceListing>
            {
                [3] = new ProviderServiceListing(
                    100 + id,
                    3,
                    "Plumbing",
                    PricingModel.Quote,
                    null,
                    new HashSet<int> { 12 })
            }
        };
    }

    private sealed class FakeProviderLoader : IProviderLoader
    {
        public Dictionary<int, Provider> Active { get; } = new();

        public Task<IReadOnlyList<Provider>> LoadAllAsync(
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<Provider>>(
                Active.Values.ToArray());
        }

        public Task<Provider?> LoadOneAsync(
            int providerId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(
                Active.TryGetValue(
                    providerId,
                    out var provider)
                    ? provider
                    : null);
        }
    }

    private sealed class FakeCatalogue : ICatalogueNameRepository
    {
        public Task<IReadOnlyList<CatalogueName>> GetActiveCategoriesAsync(
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<CatalogueName>>(
                new[]
                {
                    new CatalogueName(
                        3,
                        "Plumbing")
                });
        }

        public Task<IReadOnlyList<CatalogueName>> GetActiveSkillsForCategoryAsync(
            int categoryId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<CatalogueName>>(
                categoryId == 3
                    ? new[]
                    {
                        new CatalogueName(
                            12,
                            "Pipe fitting")
                    }
                    : Array.Empty<CatalogueName>());
        }

        public Task<IReadOnlyDictionary<int, IReadOnlyList<CatalogueName>>> GetActiveSkillsByCategoryAsync(
            CancellationToken cancellationToken = default)
        {
            IReadOnlyDictionary<int, IReadOnlyList<CatalogueName>> map = new Dictionary<int, IReadOnlyList<CatalogueName>>
            {
                [3] = new[] { new CatalogueName(12, "Pipe fitting") }
            };
            return Task.FromResult(map);
        }

        public Task<IReadOnlyList<CatalogueName>> GetActiveAreasAsync(
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<CatalogueName>>(
                Array.Empty<CatalogueName>());
        }
    }
}

// Tests search engine snapshot loading, readiness, and autocomplete index behavior.
