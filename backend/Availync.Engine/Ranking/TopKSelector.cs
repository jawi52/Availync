namespace Availync.Engine.Ranking;

public record RankedCandidate(int ProviderId, double Score, double DistanceKm, int CompletedJobs);

public class RankedCandidateComparer : IComparer<RankedCandidate>
{
    public int Compare(RankedCandidate? a, RankedCandidate? b)
    {
        if (ReferenceEquals(a, b)) return 0;
        if (a is null) return 1;
        if (b is null) return -1;

        int c = b.Score.CompareTo(a.Score);
        if (c != 0) return c;
        c = a.DistanceKm.CompareTo(b.DistanceKm);
        if (c != 0) return c;
        c = b.CompletedJobs.CompareTo(a.CompletedJobs);
        if (c != 0) return c;
        return a.ProviderId.CompareTo(b.ProviderId);
    }
}

public static class TopKSelector
{

    public static List<T> Select<T>(IEnumerable<T> items, int k, IComparer<T> bestFirst)
    {
        var result = new List<T>();
        if (k <= 0) return result;

        var worstFirst = Comparer<T>.Create((x, y) => bestFirst.Compare(y, x));
        var heap = new PriorityQueue<T, T>(worstFirst);

        foreach (var item in items)
        {
            if (heap.Count < k)
            {
                heap.Enqueue(item, item);
            }
            else if (bestFirst.Compare(item, heap.Peek()) < 0)
            {
                heap.DequeueEnqueue(item, item);
            }

        }

        var arr = new T[heap.Count];
        for (int i = arr.Length - 1; i >= 0; i--)
            arr[i] = heap.Dequeue();

        result.AddRange(arr);
        return result;
    }
}
