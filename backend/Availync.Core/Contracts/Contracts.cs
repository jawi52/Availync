using Availync.Core.Models;

namespace Availync.Core.Contracts;

// --- Tajamul: Autocomplete & Candidate Retrieval ---
public interface IServiceIndex
{
    void InsertService(int categoryId, string categoryName);
    void InsertSkill(int skillId, string skillName);
    IEnumerable<string> Autocomplete(string prefix, int maxResults = 5);
    void IndexProvider(int providerId, int categoryId, IEnumerable<int> skillIds);
    void RemoveProvider(int providerId);
    HashSet<int> GetCandidates(int categoryId, HashSet<int> requiredSkillIds);
}

// --- Rayan: Spatial & Availability Checking ---
public interface ISpatialIndex
{
    void Insert(int providerId, double lat, double lon);
    void Remove(int providerId);
    HashSet<int> QueryRadius(double lat, double lon, double radiusKm);
}

public interface IAvailabilityChecker
{
    bool IsAvailable(Provider provider, DateTime requestedStartUtc, DateTime requestedEndUtc);
}

// --- Umair: Ranking, Top-K & Failure Diagnosis ---
public interface IRankingEngine
{
    SearchResponse Search(SearchQuery query, IEnumerable<Provider> candidates);
}
