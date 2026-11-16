using Availync.Engine.Ranking;
using Xunit;

namespace Availync.Tests.Ranking;

public class TopKSelectorTests
{
    private static readonly RankedCandidateComparer Cmp = new();

    // Scores and distances come from tiny ranges on purpose, so MANY candidates tie
    // and the tie-break rules are really exercised. Ids are unique, so the order is total.
    private static List<RankedCandidate> MakeRandom(int n, int seed)
    {
        var rnd = new Random(seed);
        var list = new List<RankedCandidate>();
        for (int i = 1; i <= n; i++)
            list.Add(new RankedCandidate(i, rnd.Next(0, 6) / 5.0, rnd.Next(0, 4), rnd.Next(0, 4)));
        return list;
    }

    private static List<int> Ids(IEnumerable<RankedCandidate> items) =>
        items.Select(x => x.ProviderId).ToList();

    [Fact]
    public void Heap_equals_sort_and_take_k_on_random_data()
    {
        foreach (int seed in Enumerable.Range(1, 20))
            foreach (int n in new[] { 0, 1, 2, 10, 100, 500 })
            {
                var items = MakeRandom(n, seed);
                foreach (int k in new[] { 0, 1, 2, 5, 10, n, n + 5 })
                {
                    var expected = Ids(items.OrderBy(x => x, Cmp).Take(k));
                    var actual = Ids(TopKSelector.Select(items, k, Cmp));
                    Assert.Equal(expected, actual);
                }
            }
    }

    [Fact]
    public void Result_does_not_depend_on_input_order()
    {
        var items = MakeRandom(300, seed: 7);
        var baseline = Ids(TopKSelector.Select(items, 10, Cmp));

        for (int seed = 100; seed < 120; seed++)
        {
            var rnd = new Random(seed);
            var shuffled = items.OrderBy(_ => rnd.Next()).ToList();
            Assert.Equal(baseline, Ids(TopKSelector.Select(shuffled, 10, Cmp)));
        }
    }

    [Fact]
    public void Tie_break_order_is_score_then_distance_then_jobs_then_id()
    {
        var a = new RankedCandidate(5, 0.8, 2.0, 10); // best on score
        var b = new RankedCandidate(4, 0.7, 1.0, 10); // same score as c, closer
        var c = new RankedCandidate(3, 0.7, 2.0, 50);
        var d = new RankedCandidate(2, 0.7, 2.0, 20); // same as c but fewer jobs
        var e = new RankedCandidate(1, 0.7, 2.0, 20); // same as d, lower id wins

        var result = Ids(TopKSelector.Select(new[] { d, e, c, b, a }, 5, Cmp));
        Assert.Equal(new List<int> { 5, 4, 3, 1, 2 }, result);
    }

    [Fact]
    public void K_zero_negative_k_and_empty_input_return_empty()
    {
        var items = MakeRandom(10, 1);
        Assert.Empty(TopKSelector.Select(items, 0, Cmp));
        Assert.Empty(TopKSelector.Select(items, -3, Cmp));
        Assert.Empty(TopKSelector.Select(new List<RankedCandidate>(), 5, Cmp));
    }

    [Fact]
    public void K_larger_than_n_returns_everything_sorted()
    {
        var items = MakeRandom(8, 3);
        var result = TopKSelector.Select(items, 100, Cmp);
        Assert.Equal(8, result.Count);
        Assert.Equal(Ids(items.OrderBy(x => x, Cmp)), Ids(result));
    }

    [Fact]
    public void Works_on_plain_integers_largest_first()
    {
        var best = Comparer<int>.Create((x, y) => y.CompareTo(x)); // bigger is better
        var result = TopKSelector.Select(new[] { 5, 1, 9, 3, 7 }, 3, best);
        Assert.Equal(new List<int> { 9, 7, 5 }, result);
    }
}