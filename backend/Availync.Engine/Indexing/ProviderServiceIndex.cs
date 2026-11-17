
using Availync.Core.Models;
using Availync.Engine.Indexing.Autocomplete;

namespace Availync.Engine.Indexing;

public sealed class ProviderServiceIndex : Availync.Core.Contracts.IServiceIndex
{
    private readonly object _sync = new();

    // Category -> providers offering that category.
    private readonly Dictionary<int, HashSet<int>> _providersByCategory = new();

    // (Category, Skill) -> providers offering that skill in that category.
    private readonly Dictionary<(int CategoryId, int SkillId), HashSet<int>>
        _providersByCategoryAndSkill = new();

    // Provider -> category -> skills.
    private readonly Dictionary<int, Dictionary<int, HashSet<int>>>
        _providerSnapshot = new();

    // Shared autocomplete dictionary for service and skill names.
    private readonly TrieAutocomplete _autocomplete = new();

    public void InsertService(int categoryId, string categoryName)
    {
        if (categoryId <= 0)
            throw new ArgumentOutOfRangeException(nameof(categoryId));

        if (string.IsNullOrWhiteSpace(categoryName))
            throw new ArgumentException(
                "Service name cannot be empty.", nameof(categoryName));

        lock (_sync)
        {
            _autocomplete.Insert(categoryName);
        }
    }

    public void InsertSkill(int skillId, string skillName)
    {
        if (skillId <= 0)
            throw new ArgumentOutOfRangeException(nameof(skillId));

        if (string.IsNullOrWhiteSpace(skillName))
            throw new ArgumentException(
                "Skill name cannot be empty.", nameof(skillName));

        lock (_sync)
        {
            _autocomplete.Insert(skillName);
        }
    }

    public IEnumerable<string> Autocomplete(
        string prefix,
        int maxResults = 5)
    {
        if (maxResults <= 0)
            return Array.Empty<string>();

        lock (_sync)
        {
            return _autocomplete
                .Suggest(prefix ?? string.Empty, maxResults)
                .ToArray();
        }
    }

    public void IndexProvider(
        int providerId,
        int categoryId,
        IEnumerable<int> skillIds)
    {
        if (providerId <= 0)
            throw new ArgumentOutOfRangeException(nameof(providerId));

        if (categoryId <= 0)
            throw new ArgumentOutOfRangeException(nameof(categoryId));

        ArgumentNullException.ThrowIfNull(skillIds);

        var skills = skillIds.ToHashSet();

        if (skills.Any(id => id <= 0))
            throw new ArgumentException(
                "Skill IDs must be positive.", nameof(skillIds));

        lock (_sync)
        {
            if (!_providerSnapshot.TryGetValue(providerId, out var categories))
            {
                categories = new Dictionary<int, HashSet<int>>();
                _providerSnapshot[providerId] = categories;
            }

            // Replace old memberships for this category.
            RemoveCategoryMembership(providerId, categoryId);

            categories[categoryId] = skills;

            AddToSet(_providersByCategory, categoryId, providerId);

            foreach (var skillId in skills)
            {
                AddToSet(
                    _providersByCategoryAndSkill,
                    (categoryId, skillId),
                    providerId);
            }
        }
    }

    public void RemoveProvider(int providerId)
    {
        lock (_sync)
        {
            if (!_providerSnapshot.TryGetValue(providerId, out var categories))
                return;

            foreach (var categoryId in categories.Keys.ToArray())
            {
                RemoveCategoryMembership(providerId, categoryId);
            }

            _providerSnapshot.Remove(providerId);
        }
    }

    // Existing Core contract. Preserved for compatibility.
    public HashSet<int> GetCandidates(
        int categoryId,
        HashSet<int> requiredSkillIds)
    {
        return GetCandidatesWithStageCounts(
            categoryId, requiredSkillIds).CandidateIds;
    }

    // Extended Engine API with filtering diagnostics.
    public CandidateRetrievalResult GetCandidatesWithStageCounts(
        int categoryId,
        HashSet<int> requiredSkillIds)
    {
        ArgumentNullException.ThrowIfNull(requiredSkillIds);

        if (requiredSkillIds.Any(id => id <= 0))
            throw new ArgumentException(
                "Skill IDs must be positive.", nameof(requiredSkillIds));

        lock (_sync)
        {
            var stageCounts = new List<StageCount>();

            if (categoryId <= 0)
            {
                stageCounts.Add(new StageCount("Category", 0));

                return new CandidateRetrievalResult(
                    new HashSet<int>(),
                    stageCounts);
            }

            // Begin with every provider indexed in this category.
            var candidateIds = _providersByCategory.TryGetValue(
                categoryId, out var categoryProviders)
                ? new HashSet<int>(categoryProviders)
                : new HashSet<int>();

            stageCounts.Add(
                new StageCount("Category", candidateIds.Count));

            // Resolve skill sets and process the smallest sets first.
            var skillSets = requiredSkillIds
                .Select(skillId =>
                {
                    var providers = _providersByCategoryAndSkill.TryGetValue(
                        (categoryId, skillId), out var indexedProviders)
                        ? indexedProviders
                        : new HashSet<int>();

                    return (SkillId: skillId, Providers: providers);
                })
                .OrderBy(item => item.Providers.Count)
                .ThenBy(item => item.SkillId);

            foreach (var skillSet in skillSets)
            {
                candidateIds.IntersectWith(skillSet.Providers);

                stageCounts.Add(
                    new StageCount(
                        $"Skill:{skillSet.SkillId}",
                        candidateIds.Count));

                if (candidateIds.Count == 0)
                {
                    // Remaining stages cannot increase the result.
                    // Record them as zero so diagnostics remain complete.
                    foreach (var remaining in skillSets
                                 .Where(item => item.SkillId != skillSet.SkillId)
                                 .Where(item => !stageCounts.Any(
                                     stage => stage.Stage == $"Skill:{item.SkillId}")))
                    {
                        stageCounts.Add(
                            new StageCount($"Skill:{remaining.SkillId}", 0));
                    }

                    break;
                }
            }

            return new CandidateRetrievalResult(
                candidateIds,
                stageCounts);
        }
    }

    private void RemoveCategoryMembership(
        int providerId,
        int categoryId)
    {
        if (!_providerSnapshot.TryGetValue(
                providerId, out var categories))
        {
            return;
        }

        if (!categories.Remove(categoryId, out var skills))
            return;

        RemoveFromSet(_providersByCategory, categoryId, providerId);

        foreach (var skillId in skills)
        {
            RemoveFromSet(
                _providersByCategoryAndSkill,
                (categoryId, skillId),
                providerId);
        }
    }

    private static void AddToSet<TKey>(
        Dictionary<TKey, HashSet<int>> dictionary,
        TKey key,
        int providerId)
        where TKey : notnull
    {
        if (!dictionary.TryGetValue(key, out var providers))
        {
            providers = new HashSet<int>();
            dictionary[key] = providers;
        }

        providers.Add(providerId);
    }

    private static void RemoveFromSet<TKey>(
        Dictionary<TKey, HashSet<int>> dictionary,
        TKey key,
        int providerId)
        where TKey : notnull
    {
        if (!dictionary.TryGetValue(key, out var providers))
            return;

        providers.Remove(providerId);

        if (providers.Count == 0)
            dictionary.Remove(key);
    }
}
