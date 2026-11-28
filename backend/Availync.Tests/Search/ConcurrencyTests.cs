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
    // FAKE: stands in for Uzair's real checker. Unlike the shared FakeAvailability, its call counter
    // is safe to use from many threads, and its blocked-id set is only ever read.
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

    // Everything a caller can observe, as one string. Two outcomes are the same only if all of it matches.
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

        // The answer from a single thread is the reference.
        var reference = pipeline.Search(snapshot, FullQuery());
        Assert.Equal(new List<int> { 1 }, HitIds(reference));
        string expected = Describe(reference);

        var failures = new ConcurrentBag<string>();
        Parallel.For(0, 400, new ParallelOptions { MaxDegreeOfParallelism = 16 }, _ =>
        {
            // One pipeline shared by every thread, a new query for each search.
            string actual = Describe(pipeline.Search(snapshot, FullQuery()));
            if (actual != expected) failures.Add(actual);
        });

        Assert.Empty(failures);
    }

    [Fact]
    public void Exact_relaxed_and_rejected_searches_running_together_do_not_interfere()
    {
        var snapshot = BuildSnapshot(P(1, latOffset: 0.03), P(2, latOffset: 0.07)); // about 3.3 km and 7.8 km
        var pipeline = new SearchPipeline(new ThreadSafeAvailability(), new RankingEngine());

        var operations = new (string Name, Func<SearchOutcome> Run)[]
        {
            ("exact-hit",   () => pipeline.Search(snapshot, Radius(5))),
            ("exact-empty", () => pipeline.Search(snapshot, Radius(2))), // no hits, so it computes suggestions
            ("relaxed",     () => pipeline.SearchRelaxed(snapshot, Radius(5), new SearchOverrides(SearchRadiusKm: 9))),
            ("rejected",    () => pipeline.SearchRelaxed(snapshot, Radius(5), new SearchOverrides(SearchRadiusKm: 4)))
        };

        var expected = operations.ToDictionary(o => o.Name, o => Describe(o.Run()));

        // The four situations really are different, so mixing them up would be noticed.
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

        // The writer keeps swapping between the two complete snapshots.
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
                    var snapshot = holder.Current;   // read ONCE, then use only this snapshot
                    string actual = Describe(pipeline.Search(snapshot, Query()));

                    // Every outcome must be exactly the A answer or exactly the B answer, never a mixture.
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

        var taken = holder.Current;          // a search begins and takes its snapshot
        holder.Swap(newSnapshot);            // an update is published while it is still running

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
        Assert.Same(second, holder.Current); // a rejected swap changes nothing
    }
}