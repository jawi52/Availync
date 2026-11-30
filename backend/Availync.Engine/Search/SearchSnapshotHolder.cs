namespace Availync.Engine.Search;

public sealed class SearchSnapshotHolder
{
    private SearchSnapshot _current;

    public SearchSnapshotHolder(SearchSnapshot initial)
    {
        _current = initial ?? throw new ArgumentNullException(nameof(initial));
    }

    public SearchSnapshot Current => Volatile.Read(ref _current);

    public SearchSnapshot Swap(SearchSnapshot next)
    {
        ArgumentNullException.ThrowIfNull(next);
        return Interlocked.Exchange(ref _current, next);
    }
}
