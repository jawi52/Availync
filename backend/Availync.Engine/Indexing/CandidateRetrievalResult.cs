
using Availync.Core.Models;

namespace Availync.Engine.Indexing;

public sealed record CandidateRetrievalResult(
    HashSet<int> CandidateIds,
    IReadOnlyList<StageCount> StageCounts
);
