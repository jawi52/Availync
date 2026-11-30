using System.Collections.Concurrent;
using Availync.Core.Contracts;
using Availync.Core.Models;
using Availync.Engine.Ranking;
using Availync.Engine.Search;
using Xunit;
using static Availync.Tests.Search.SearchTestKit;

namespace Availync.Tests.Search;

public class ConcurrencyTests
{

    private sealed class ThreadSafeAvailability : IAvailabilityChecker
    {
        private readonly HashSet<int> _unavailable;
        private int _calls;

        public ThreadSafeAvailability(params int[] unavailableIds) => _unavailable = unavailableIds.ToHashSet();
        public int Calls => Volatile.Read(ref _calls);

        public bool IsAvailable(Provider provider, DateTime requestedStartUtc, DateTime requestedEndUtc)
        {
            Interlocked.Increment(ref _calls);
            return !_unavailable.Contains(provider.Id);
        }
    }

    private static string Describe(SearchOutcome o) => string.Join(" ; ",
        "hits=" + string.Join(",", o.Hits.Select(h => $"{h.Match.ProviderId}:{h.Match.RankingScore}")),
        "funnel=" + FunnelText(o),
        "independent=" + IndependentText(o),
        "labels=" + string.Join("/", o.Hits.Select(h => string.Join("+", h.RelaxedRequirements))),
        "suggestions=" + string.Join("/", o.Suggestions.Select(s => s.Description)),
        "diagnosis=" + o.Diagnosis?.Explanation,
        "errors=" + string.Join("/", o.ValidationErrors));

    private static SearchQuery Radius(double km)
    {
        var q = Query();
        q.SearchRadiusKm = km;
        return q;
    }

    [Fact]
    public void Many_searches_at_once_on_one_snapshot_all_give_the_correct_result()
    {
        var (snapshot, _) = Scenario();
        var pipeline = new SearchPipeline(new ThreadSafeAvailability(4), new RankingEngine());

        var reference = pipeline.Search(snapshot, FullQuery());
        Assert.Equal(new List<int> { 1 }, HitIds(reference));
        string expected = Describe(reference);

        var failures = new ConcurrentBag<string>();
        Parallel.For(0, 400, new ParallelOptions { MaxDegreeOfParallelism = 16 }, _ =>
        {

            string actual = Describe(pipeline.Search(snapshot, FullQuery()));
            if (actual != expected) failures.Add(actual);
        });

        Assert.Empty(failures);
    }

    [Fact]
    public void Exact_relaxed_and_rejected_searches_running_together_do_not_interfere()
    {
        var snapshot = BuildSnapshot(P(1, latOffset: 0.03), P(2, latOffset: 0.07));
        var pipeline = new SearchPipeline(new ThreadSafeAvailability(), new RankingEngine());

        var operations = new (string Name, Func<SearchOutcome> Run)[]
        {
            ("exact-hit",   () => pipeline.Search(snapshot, Radius(5))),
            ("exact-empty", () => pipeline.Search(snapshot, Radius(2))),
            ("relaxed",     () => pipeline.SearchRelaxed(snapshot, Radius(5), new SearchOverrides(SearchRadiusKm: 9))),
            ("rejected",    () => pipeline.SearchRelaxed(snapshot, Radius(5), new SearchOverrides(SearchRadiusKm: 4)))
        };

        var expected = operations.ToDictionary(o => o.Name, o => Describe(o.Run()));

        Assert.Contains("Increase the search radius", expected["exact-empty"]);
        Assert.Contains("Radius relaxed", expected["relaxed"]);
        Assert.Contains("can only be increased", expected["rejected"]);
        Assert.Equal(4, expected.Values.Distinct().Count());

        var failures = new ConcurrentBag<string>();
        Parallel.For(0, 400, new ParallelOptions { MaxDegreeOfParallelism = 16 }, i =>
        {
            var operation = operations[i % operations.Length];
            string actual = Describe(operation.Run());
            if (actual != expected[operation.Name]) failures.Add($"{operation.Name}: {actual}");
        });

        Assert.Empty(failures);
    }

    [Fact]
    public async Task Searches_always_see_one_complete_snapshot_while_snapshots_are_swapped()
    {
        var snapshotA = BuildSnapshot(P(1, latOffset: 0.03));
        var snapshotB = BuildSnapshot(P(1, latOffset: 0.03), P(2, latOffset: 0.07));
        var holder = new SearchSnapshotHolder(snapshotA);
        var pipeline = new SearchPipeline(new ThreadSafeAvailability(), new RankingEngine());

        string onlyA = Describe(pipeline.Search(snapshotA, Query()));
        string onlyB = Describe(pipeline.Search(snapshotB, Query()));
        Assert.NotEqual(onlyA, onlyB);

        using var stop = new CancellationTokenSource();
        var failures = new ConcurrentBag<string>();

        var writer = Task.Run(() =>
        {
            bool useB = true;
            while (!stop.IsCancellationRequested)
            {
                holder.Swap(useB ? snapshotB : snapshotA);
                useB = !useB;
                Thread.SpinWait(20);
            }
        });

        try
        {
            var readers = Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
            {
                for (int i = 0; i < 150; i++)
                {
                    var snapshot = holder.Current;
                    string actual = Describe(pipeline.Search(snapshot, Query()));

                    if (actual != onlyA && actual != onlyB) failures.Add(actual);
                }
            })).ToArray();

            await Task.WhenAll(readers);
        }
        finally
        {
            stop.Cancel();
            await writer;
        }

        Assert.Empty(failures);
    }

    [Fact]
    public void A_search_that_already_took_a_snapshot_keeps_using_it_after_a_swap()
    {
        var oldSnapshot = BuildSnapshot(P(1, latOffset: 0.03));
        var newSnapshot = BuildSnapshot(P(1, latOffset: 0.03), P(2, latOffset: 0.07));
        var holder = new SearchSnapshotHolder(oldSnapshot);
        var pipeline = new SearchPipeline(new ThreadSafeAvailability(), new RankingEngine());

        var taken = holder.Current;
        holder.Swap(newSnapshot);

        Assert.Equal("Category:1,Skills:1,Location:1", FunnelText(pipeline.Search(taken, Query())));
        Assert.Equal("Category:2,Skills:2,Location:2", FunnelText(pipeline.Search(holder.Current, Query())));
    }

    [Fact]
    public void Holder_returns_the_current_snapshot_and_hands_back_the_old_one_on_swap()
    {
        var first = BuildSnapshot(P(1));
        var second = BuildSnapshot(P(2));
        var holder = new SearchSnapshotHolder(first);

        Assert.Same(first, holder.Current);
        Assert.Same(first, holder.Swap(second));
        Assert.Same(second, holder.Current);

        Assert.Throws<ArgumentNullException>(() => new SearchSnapshotHolder(null!));
        Assert.Throws<ArgumentNullException>(() => holder.Swap(null!));
        Assert.Same(second, holder.Current);
    }
}
