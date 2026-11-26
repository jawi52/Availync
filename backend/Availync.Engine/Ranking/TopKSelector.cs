namespace Availync.Engine.Ranking;

/// <summary>What the heap needs in order to compare two providers.</summary>
public record RankedCandidate(int ProviderId, double Score, double DistanceKm, int CompletedJobs);
//
/// <summary>
/// Total order, best first. Compare(a, b) &lt; 0 means "a is better than b".
/// Tie-break: score desc, distance asc, completed jobs desc, provider id asc.
/// Provider ids are unique, so two different providers never compare as equal.
/// That is what makes the output deterministic even though PriorityQueue is not stable.
/// </summary>
public class RankedCandidateComparer : IComparer<RankedCandidate>
{
    public int Compare(RankedCandidate? a, RankedCandidate? b)
    {
        if (ReferenceEquals(a, b)) return 0;
        if (a is null) return 1;
        if (b is null) return -1;

        int c = b.Score.CompareTo(a.Score);              // higher score first
        if (c != 0) return c;
        c = a.DistanceKm.CompareTo(b.DistanceKm);        // closer first
        if (c != 0) return c;
        c = b.CompletedJobs.CompareTo(a.CompletedJobs);  // more jobs first
        if (c != 0) return c;
        return a.ProviderId.CompareTo(b.ProviderId);     // lower id first
    }
}

public static class TopKSelector
{
    /// <summary>
    /// Returns the best k items, best first. Time O(n log k), space O(k).
    /// bestFirst: Compare(a, b) &lt; 0 means a is better than b.
    /// </summary>
    public static List<T> Select<T>(IEnumerable<T> items, int k, IComparer<T> bestFirst)
    {
        var result = new List<T>();
        if (k <= 0) return result; // K = 0: nothing to select

        // PriorityQueue dequeues the SMALLEST priority first. We want the WORST item at the
        // root, so we reverse the comparer: "worse" counts as "smaller".
        var worstFirst = Comparer<T>.Create((x, y) => bestFirst.Compare(y, x));
        var heap = new PriorityQueue<T, T>(worstFirst);

        foreach (var item in items)
        {
            if (heap.Count < k)
            {
                heap.Enqueue(item, item);            // heap not full: always accept
            }
            else if (bestFirst.Compare(item, heap.Peek()) < 0)
            {
                heap.DequeueEnqueue(item, item);     // beats the current worst: replace it
            }
            // else: not better than the worst of the best k, so ignore it
        }

        // Dequeuing gives worst first, so fill the array from the back to end up best first.
        var arr = new T[heap.Count];
        for (int i = arr.Length - 1; i >= 0; i--)
            arr[i] = heap.Dequeue();

        result.AddRange(arr);
        return result;
    }
}