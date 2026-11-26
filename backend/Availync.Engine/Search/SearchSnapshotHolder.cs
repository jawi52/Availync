namespace Availync.Engine.Search;

/// <summary>
/// Holds the snapshot that new searches should use.
///
/// The rule that makes searches safe: a snapshot is NEVER changed after it is published.
/// To update providers, build a NEW snapshot and Swap it in. A search that already read the old
/// snapshot keeps using it until it finishes, so it can never see a half-updated index.
/// (UniformSpatialGrid has no lock, so changing a published snapshot's grid would NOT be safe.)
/// </summary>
public sealed class SearchSnapshotHolder
{
    private SearchSnapshot _current;

    public SearchSnapshotHolder(SearchSnapshot initial)
    {
        _current = initial ?? throw new ArgumentNullException(nameof(initial));
    }

    /// <summary>The snapshot to search. Read it ONCE per search and use that one object throughout.</summary>
    public SearchSnapshot Current => Volatile.Read(ref _current);

    /// <summary>
    /// Publishes a new snapshot and returns the previous one.
    /// Replacing one reference is atomic, so a reader sees either the old snapshot or the new one,
    /// never something in between.
    /// </summary>
    public SearchSnapshot Swap(SearchSnapshot next)
    {
        ArgumentNullException.ThrowIfNull(next);
        return Interlocked.Exchange(ref _current, next);
    }
}