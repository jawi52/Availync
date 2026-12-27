using Availync.Api.Services;
using Availync.Core.Contracts;
using Availync.Core.Models;
using Availync.Data.Catalogue;
using Availync.Data.Loading;
using Availync.Engine.Indexing;
using Availync.Engine.Search;
using Availync.Engine.Spatial;

namespace Availync.Api.Search;

public sealed class EngineHost : IHostedService, IProviderIndexRefresher
{
    private readonly IProviderLoader _loader;
    private readonly ICatalogueNameRepository _catalogue;
    private readonly ILogger<EngineHost> _logger;

    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    private SearchSnapshotHolder? _holder;

    private IReadOnlyList<CatalogueName> _categories =
        Array.Empty<CatalogueName>();

    private Dictionary<int, IReadOnlyList<CatalogueName>> _skills = new();

    private int _providerCount;

    public EngineHost(
        IProviderLoader loader,
        ICatalogueNameRepository catalogue,
        ILogger<EngineHost> logger)
    {
        _loader = loader;
        _catalogue = catalogue;
        _logger = logger;
    }

    public bool IsReady =>
        Volatile.Read(ref _holder) is not null;

    public SearchSnapshot CurrentSnapshot =>
        Volatile.Read(ref _holder)?.Current
        ?? throw new InvalidOperationException(
            "Search engine has not finished initializing.");

    public int ProviderCount =>
        Volatile.Read(ref _providerCount);

    public int CategoryCount =>
        _categories.Count;

    public int SkillCount =>
        _skills.Values.Sum(x => x.Count);

    public IReadOnlyList<IndexedProviderDto> GetIndexedProviders()
    {
        var holder = Volatile.Read(ref _holder);
        var snapshot = holder?.Current;
        if (snapshot is null)
            return Array.Empty<IndexedProviderDto>();

        var categoryMap = _categories
            .GroupBy(c => c.Id)
            .ToDictionary(g => g.Key, g => g.First().Name);

        return snapshot.Providers.Values
            .Select(p =>
            {
                var catIds = p.Services.Values
                    .Select(s => s.CategoryId)
                    .Distinct()
                    .OrderBy(id => id)
                    .ToArray();
                var catNames = catIds
                    .Select(id => categoryMap.TryGetValue(id, out var name) ? name : $"Category #{id}")
                    .ToArray();
                var skillCount = p.Services.Values
                    .SelectMany(s => s.SkillIds)
                    .Distinct()
                    .Count();

                return new IndexedProviderDto(
                    p.Id,
                    p.Name,
                    p.RatingAvg,
                    p.ReviewCount,
                    p.CompletedJobs,
                    p.ClaimedExperienceYears ?? 0,
                    p.ServiceRadiusKm,
                    p.Latitude,
                    p.Longitude,
                    catIds,
                    catNames,
                    skillCount,
                    p.WeeklyRules.Count);
            })
            .OrderByDescending(p => p.CompletedJobs)
            .ThenByDescending(p => p.Rating)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public sealed record IndexedProviderDto(
        int ProviderId,
        string Name,
        double Rating,
        int ReviewCount,
        int CompletedJobs,
        int ExperienceYears,
        double ServiceRadiusKm,
        double Latitude,
        double Longitude,
        IReadOnlyList<int> CategoryIds,
        IReadOnlyList<string> CategoryNames,
        int SkillCount,
        int WeeklyRuleCount);

    public async Task StartAsync(
        CancellationToken cancellationToken)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();

        await _refreshLock.WaitAsync(cancellationToken);

        try
        {
            var snapshot = await BuildSnapshotAsync(
                cancellationToken);

            Volatile.Write(
                ref _holder,
                new SearchSnapshotHolder(snapshot));

            _logger.LogInformation(
                "Availync search engine initialized: " +
                "{Providers} providers, {Categories} categories, " +
                "{Skills} skills in {ElapsedMs} ms.",
                ProviderCount,
                CategoryCount,
                SkillCount,
                timer.ElapsedMilliseconds);
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    public Task StopAsync(
        CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public async Task RefreshProviderAsync(int providerId)
    {
        if (providerId <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(providerId));
        }

        await _refreshLock.WaitAsync();

        try
        {
            var holder = Volatile.Read(ref _holder);
            var current = holder?.Current;

            var providers = current is null
                ? new Dictionary<int, Provider>()
                : current.Providers.ToDictionary(
                    pair => pair.Key,
                    pair => pair.Value);

            var refreshed = await _loader.LoadOneAsync(
                providerId);

            if (refreshed is null)
            {
                providers.Remove(providerId);
            }
            else
            {
                providers[providerId] = refreshed;
            }

            var next = BuildSnapshotFromProviders(
                providers.Values);

            if (holder is null)
            {
                Volatile.Write(
                    ref _holder,
                    new SearchSnapshotHolder(next));
            }
            else
            {
                holder.Swap(next);
            }

            _logger.LogInformation(
                "Search snapshot refreshed after provider " +
                "{ProviderId} changed. Active providers: {ProviderCount}.",
                providerId,
                ProviderCount);
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    public async Task RebuildAsync(
        CancellationToken cancellationToken)
    {
        await _refreshLock.WaitAsync(cancellationToken);

        try
        {
            var timer =
                System.Diagnostics.Stopwatch.StartNew();

            var next = await BuildSnapshotAsync(
                cancellationToken);

            var holder = Volatile.Read(ref _holder);

            if (holder is null)
            {
                Volatile.Write(
                    ref _holder,
                    new SearchSnapshotHolder(next));
            }
            else
            {
                holder.Swap(next);
            }

            _logger.LogInformation(
                "Search indexes rebuilt: {Providers} providers " +
                "in {ElapsedMs} ms.",
                ProviderCount,
                timer.ElapsedMilliseconds);
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    public IReadOnlyList<string> Autocomplete(
        string type,
        string prefix,
        int? categoryId,
        int limit)
    {
        prefix = prefix?.Trim() ?? string.Empty;

        IEnumerable<string> names;

        if (string.Equals(
            type,
            "category",
            StringComparison.OrdinalIgnoreCase))
        {
            names = _categories.Select(c => c.Name);
        }
        else if (string.Equals(
            type,
            "skill",
            StringComparison.OrdinalIgnoreCase))
        {
            if (categoryId is not > 0 ||
                !_skills.TryGetValue(
                    categoryId.Value,
                    out var skills))
            {
                return Array.Empty<string>();
            }

            names = skills.Select(s => s.Name);
        }
        else
        {
            return Array.Empty<string>();
        }

        return names
            .Where(n => n.StartsWith(
                prefix,
                StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(
                n => n,
                StringComparer.OrdinalIgnoreCase)
            .Take(Math.Clamp(limit, 1, 20))
            .ToArray();
    }

    private async Task<SearchSnapshot> BuildSnapshotAsync(
        CancellationToken cancellationToken)
    {
        var providers = await _loader.LoadAllAsync(
            cancellationToken);

        _categories =
            await _catalogue.GetActiveCategoriesAsync(
                cancellationToken);

        var skillsByCategory =
            new Dictionary<int, IReadOnlyList<CatalogueName>>();

        foreach (var category in _categories)
        {
            skillsByCategory[category.Id] =
                await _catalogue.GetActiveSkillsForCategoryAsync(
                    category.Id,
                    cancellationToken);
        }

        _skills = skillsByCategory;

        return BuildSnapshotFromProviders(providers);
    }

    private SearchSnapshot BuildSnapshotFromProviders(
        IEnumerable<Provider> providerSource)
    {
        var providers = providerSource.ToList();

        var skillsByCategory = _skills;

        var serviceIndex = new ProviderServiceIndex();

        foreach (var category in _categories)
        {
            serviceIndex.InsertService(
                category.Id,
                category.Name);

            if (skillsByCategory.TryGetValue(
                category.Id,
                out var skills))
            {
                foreach (var skill in skills)
                {
                    serviceIndex.InsertSkill(
                        skill.Id,
                        skill.Name);
                }
            }
        }

        var spatialIndex = new UniformSpatialGrid();

        var providerMap =
            new Dictionary<int, Provider>(providers.Count);

        foreach (var provider in providers)
        {
            providerMap[provider.Id] = provider;

            spatialIndex.Insert(
                provider.Id,
                provider.Latitude,
                provider.Longitude);

            foreach (var listing in provider.Services.Values)
            {
                serviceIndex.IndexProvider(
                    provider.Id,
                    listing.CategoryId,
                    listing.SkillIds);
            }
        }

        Volatile.Write(
            ref _providerCount,
            providerMap.Count);

        _logger.LogDebug(
            "Built indexes for {ProviderCount} providers.",
            providerMap.Count);

        return new SearchSnapshot(
            serviceIndex,
            spatialIndex,
            providerMap);
    }
}
