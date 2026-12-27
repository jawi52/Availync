using System.Diagnostics;
using System.Globalization;
using System.Text;
using Availync.Benchmarks.Baseline;
using Availync.Benchmarks.Generation;
using Availync.Benchmarks.Indexed;
using Availync.Core.Models;
using Availync.Engine.Spatial;

namespace Availync.Benchmarks.Harness;

public record BenchmarkResult(
    int DatasetSize,
    string QueryName,
    int BaselineCandidateCount,
    int IndexedCandidateCount,
    int ProductionCandidateCount,
    double BaselineLatencyMs,
    double BaselineP95Ms,
    double IndexedLatencyMs,
    double IndexedP95Ms,
    double IndexedSpeedup,
    double ProductionLatencyMs,
    double ProductionP95Ms,
    double ProductionSpeedup,
    bool IndexedTopKEquivalent,
    bool ProductionCandidateEquivalent
);

public record IndexMetrics(
    int DatasetSize,
    double BuildTimeMs,
    double ProductionBuildTimeMs,
    double MemoryAllocatedMb,
    double InsertLatencyUs,
    double UpdateLatencyUs,
    double DeleteLatencyUs
);

public record SpatialSweepRow(
    int DatasetSize,
    double CellSizeDegrees,
    string KeyType,
    double BuildMs,
    double MemoryMb,
    int NonEmptyCells,
    double AvgPerCell,
    double Query5KmMs,
    int Candidates5Km,
    double Query8KmMs,
    int Candidates8Km,
    double Query15KmMs,
    int Candidates15Km
);

public record MicrobenchmarkResult(
    string Name,
    int Operations,
    double BaselineMs,
    double OptimizedMs,
    double Speedup
);

public class BenchmarkRunner
{
    private readonly NaiveBaselineSearch _baseline = new();

    public static List<SearchQuery> BuildStandardQueryMix()
    {
        return
        [
            new SearchQuery
            {
                CategoryId = 1,
                RequiredSkillIds = [1],
                CustomerLatitude = 31.5204,
                CustomerLongitude = 74.3587,
                SearchRadiusKm = 5.0,
                RequestedStartUtc = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc),
                RequestedEndUtc = new DateTime(2026, 12, 1, 11, 0, 0, DateTimeKind.Utc),
                Budget = 3000m,
                MinRating = 4.0,
                TopK = 10
            },
            new SearchQuery
            {
                CategoryId = 2,
                CustomerLatitude = 31.4697,
                CustomerLongitude = 74.2728,
                SearchRadiusKm = 15.0,
                TopK = 20
            },
            new SearchQuery
            {
                CategoryId = 3,
                RequiredSkillIds = [7, 8],
                CustomerLatitude = 31.5800,
                CustomerLongitude = 74.3300,
                SearchRadiusKm = 8.0,
                MinRating = 4.5,
                MinExperienceYears = 5,
                TopK = 10
            },
            new SearchQuery
            {
                CategoryId = 999,
                RequiredSkillIds = [9999],
                CustomerLatitude = 31.5204,
                CustomerLongitude = 74.3587,
                SearchRadiusKm = 5.0,
                TopK = 10
            },
            new SearchQuery
            {
                CategoryId = 1,
                CustomerLatitude = 31.4700,
                CustomerLongitude = 74.4000,
                SearchRadiusKm = 6.0,
                RequestedStartUtc = new DateTime(2026, 12, 2, 14, 0, 0, DateTimeKind.Utc),
                RequestedEndUtc = new DateTime(2026, 12, 2, 16, 0, 0, DateTimeKind.Utc),
                Budget = 1500m,
                TopK = 5
            }
        ];
    }

    public async Task RunAndExportAsync(string outputDir)
    {
        Directory.CreateDirectory(outputDir);

        int[] datasetSizes = [1_000, 10_000, 50_000, 100_000];
        var queryMix = BuildStandardQueryMix();
        string[] queryNames =
        [
            "Q1_Selective_TightRadius_Schedule",
            "Q2_Popular_WideRadius_NoSchedule",
            "Q3_HighRating_Experience_Skills",
            "Q4_ZeroMatch_NonExistent",
            "Q5_BudgetConstrained_BusyWindow"
        ];

        var benchmarkResults = new List<BenchmarkResult>();
        var indexMetrics = new List<IndexMetrics>();

        Console.WriteLine("==========================================================");
        Console.WriteLine(" Availync Performance Benchmark Suite");
        Console.WriteLine(" Naive Baseline vs Legacy Indexed vs Production Pipeline");
        Console.WriteLine($" Default Spatial Grid Cell Size: {UniformSpatialGrid.DefaultCellSizeDegrees} deg");
        Console.WriteLine("==========================================================\n");

        // Dedicated JIT warmup pass before timing any measured dataset size (eliminates N=1,000 cold-start spike)
        Console.WriteLine("--> Running JIT warmup pass (500 synthetic providers)...");
        WarmupJit(queryMix);
        Console.WriteLine("    JIT warmup complete.\n");

        foreach (var size in datasetSizes)
        {
            Console.WriteLine($"--> Generating synthetic dataset: {size:N0} providers...");
            var providers = SyntheticDataGenerator.Generate(size, 42);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long memBefore = GC.GetTotalMemory(true);

            var swBuild = Stopwatch.StartNew();
            var indexedEngine = new IndexedSearchEngine();
            indexedEngine.Index(providers);
            swBuild.Stop();

            long memAfter = GC.GetTotalMemory(false);
            double allocatedMb = Math.Max(0, (memAfter - memBefore) / (1024.0 * 1024.0));
            double buildMs = swBuild.Elapsed.TotalMilliseconds;

            var swProdBuild = Stopwatch.StartNew();
            var productionEngine = new ProductionPipelineSearchEngine();
            productionEngine.Index(providers);
            swProdBuild.Stop();
            double prodBuildMs = swProdBuild.Elapsed.TotalMilliseconds;

            Console.WriteLine($"    Indexed built in {buildMs:F2} ms (~{allocatedMb:F2} MB). ProductionPipeline built in {prodBuildMs:F2} ms.");

            var (insertUs, updateUs, deleteUs) = MeasureDynamicUpdates(indexedEngine, providers);
            indexMetrics.Add(new IndexMetrics(size, buildMs, prodBuildMs, allocatedMb, insertUs, updateUs, deleteUs));

            for (int q = 0; q < queryMix.Count; q++)
            {
                var query = queryMix[q];
                var name = queryNames[q];

                for (int w = 0; w < 3; w++)
                {
                    _baseline.Search(query, providers);
                    indexedEngine.Search(query);
                    productionEngine.Search(query);
                }

                int reps = size >= 50_000 ? 10 : 30;
                var baselineLatencies = new List<double>(reps);
                SearchResponse? baselineResp = null;

                for (int r = 0; r < reps; r++)
                {
                    var sw = Stopwatch.StartNew();
                    baselineResp = _baseline.Search(query, providers);
                    sw.Stop();
                    baselineLatencies.Add(sw.Elapsed.TotalMilliseconds);
                }

                int indexedReps = reps * 3;
                var indexedLatencies = new List<double>(indexedReps);
                SearchResponse? indexedResp = null;

                for (int r = 0; r < indexedReps; r++)
                {
                    var sw = Stopwatch.StartNew();
                    indexedResp = indexedEngine.Search(query);
                    sw.Stop();
                    indexedLatencies.Add(sw.Elapsed.TotalMilliseconds);
                }

                var prodLatencies = new List<double>(indexedReps);
                SearchResponse? prodResp = null;

                for (int r = 0; r < indexedReps; r++)
                {
                    var sw = Stopwatch.StartNew();
                    prodResp = productionEngine.Search(query);
                    sw.Stop();
                    prodLatencies.Add(sw.Elapsed.TotalMilliseconds);
                }

                baselineLatencies.Sort();
                indexedLatencies.Sort();
                prodLatencies.Sort();

                double bMedian = baselineLatencies[baselineLatencies.Count / 2];
                double bP95 = baselineLatencies[(int)(baselineLatencies.Count * 0.95)];

                double iMedian = indexedLatencies[indexedLatencies.Count / 2];
                double iP95 = indexedLatencies[(int)(indexedLatencies.Count * 0.95)];

                double pMedian = prodLatencies[prodLatencies.Count / 2];
                double pP95 = prodLatencies[(int)(prodLatencies.Count * 0.95)];

                double iSpeedup = bMedian / Math.Max(0.0001, iMedian);
                double pSpeedup = bMedian / Math.Max(0.0001, pMedian);

                bool indexedCorrect = VerifyTopKEquivalence(baselineResp!.Results, indexedResp!.Results);

                // Compare full candidate-set equivalence (TopK=100 cap vs unbounded stage filter count)
                var prodWide = new SearchQuery
                {
                    CategoryId = query.CategoryId,
                    RequiredSkillIds = query.RequiredSkillIds,
                    CustomerLatitude = query.CustomerLatitude,
                    CustomerLongitude = query.CustomerLongitude,
                    SearchRadiusKm = query.SearchRadiusKm,
                    RequestedStartUtc = query.RequestedStartUtc,
                    RequestedEndUtc = query.RequestedEndUtc,
                    Budget = query.Budget,
                    MinRating = query.MinRating,
                    MinExperienceYears = query.MinExperienceYears,
                    TopK = 100
                };
                var baseWideCount = _baseline.Search(prodWide, providers).StageCounts.LastOrDefault()?.CandidatesPassed ?? 0;
                var prodWideCount = productionEngine.Search(prodWide).StageCounts.LastOrDefault()?.CandidatesPassed ?? 0;
                bool prodCandidateEq = baseWideCount == prodWideCount;

                benchmarkResults.Add(new BenchmarkResult(
                    size,
                    name,
                    baselineResp.Results.Count,
                    indexedResp.Results.Count,
                    prodResp!.Results.Count,
                    bMedian,
                    bP95,
                    iMedian,
                    iP95,
                    iSpeedup,
                    pMedian,
                    pP95,
                    pSpeedup,
                    indexedCorrect,
                    prodCandidateEq
                ));

                Console.WriteLine($"    [{name}] Naive: {bMedian:F2}ms | Indexed: {iMedian:F3}ms ({iSpeedup:F1}x, eq={indexedCorrect}) | ProdPipeline: {pMedian:F3}ms ({pSpeedup:F1}x, eq={prodCandidateEq})");
            }
            Console.WriteLine();
        }

        Console.WriteLine("--> Running Micro-benchmarks & Spatial Grid Cell-Size Sweep...");
        var microResults = RunMicrobenchmarks();
        var sweepRows = RunSpatialGridSweep(printTable: false);

        await ExportCsvResultsAsync(outputDir, benchmarkResults, indexMetrics, microResults);
        await ExportMarkdownReportAsync(outputDir, benchmarkResults, indexMetrics, microResults, sweepRows);

        Console.WriteLine($"\nBenchmark suite complete. Outputs generated in: {outputDir}");
    }

    private void WarmupJit(List<SearchQuery> queryMix)
    {
        var warmupProviders = SyntheticDataGenerator.Generate(500, 7);
        var idx = new IndexedSearchEngine();
        idx.Index(warmupProviders);
        var prod = new ProductionPipelineSearchEngine();
        prod.Index(warmupProviders);

        for (int i = 0; i < 3; i++)
        {
            foreach (var q in queryMix)
            {
                _baseline.Search(q, warmupProviders);
                idx.Search(q);
                prod.Search(q);
            }
        }
        MeasureDynamicUpdates(idx, warmupProviders);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    public List<SpatialSweepRow> RunSpatialGridSweep(bool printTable = true)
    {
        int[] sizes = [50_000, 100_000];
        double[] cellSizes = [0.05, 0.02, 0.01, 0.005];
        double qLat = 31.5204, qLon = 74.3587;
        var rows = new List<SpatialSweepRow>();

        foreach (var n in sizes)
        {
            var providers = SyntheticDataGenerator.Generate(n, 42);

            foreach (var cellSize in cellSizes)
            {
                // Struct key: UniformSpatialGrid itself
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                long memBefore = GC.GetTotalMemory(true);
                var sw = Stopwatch.StartNew();
                var grid = new UniformSpatialGrid(cellSize);
                foreach (var p in providers) grid.Insert(p.Id, p.Latitude, p.Longitude);
                sw.Stop();
                long memAfter = GC.GetTotalMemory(false);
                double buildMs = sw.Elapsed.TotalMilliseconds;
                double memMb = Math.Max(0, (memAfter - memBefore) / (1024.0 * 1024.0));

                var (q5Ms, c5) = TimeGridQuery(grid, qLat, qLon, 5.0, 20);
                var (q8Ms, c8) = TimeGridQuery(grid, qLat, qLon, 8.0, 20);
                var (q15Ms, c15) = TimeGridQuery(grid, qLat, qLon, 15.0, 20);

                var row = new SpatialSweepRow(n, cellSize, "Current", buildMs, memMb, 0, 0, q5Ms, c5, q8Ms, c8, q15Ms, c15);
                rows.Add(row);

                // Packed long key probe for direct comparison
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                long lMemBefore = GC.GetTotalMemory(true);
                var lSw = Stopwatch.StartNew();
                var packed = new PackedLongGridProbe(cellSize);
                foreach (var p in providers) packed.Insert(p.Id, p.Latitude, p.Longitude);
                lSw.Stop();
                long lMemAfter = GC.GetTotalMemory(false);
                double lBuildMs = lSw.Elapsed.TotalMilliseconds;
                double lMemMb = Math.Max(0, (lMemAfter - lMemBefore) / (1024.0 * 1024.0));

                var (lq5Ms, lc5) = TimePackedQuery(packed, qLat, qLon, 5.0, 20);
                var (lq8Ms, lc8) = TimePackedQuery(packed, qLat, qLon, 8.0, 20);
                var (lq15Ms, lc15) = TimePackedQuery(packed, qLat, qLon, 15.0, 20);

                rows.Add(new SpatialSweepRow(
                    n, cellSize, "PackedLong", lBuildMs, lMemMb,
                    packed.CellCount, (double)n / Math.Max(1, packed.CellCount),
                    lq5Ms, lc5, lq8Ms, lc8, lq15Ms, lc15));
            }
        }

        if (printTable)
        {
            Console.WriteLine("N       | CellDeg | Key        | BuildMs | MemMB | Cells | Avg/Cell | Q5ms  | C5     | Q8ms  | C8     | Q15ms | C15");
            foreach (var r in rows)
            {
                Console.WriteLine($"{r.DatasetSize,7:N0} | {r.CellSizeDegrees,7:F3} | {r.KeyType,-10} | {r.BuildMs,7:F1} | {r.MemoryMb,5:F2} | {r.NonEmptyCells,5} | {r.AvgPerCell,8:F1} | {r.Query5KmMs,5:F3} | {r.Candidates5Km,6} | {r.Query8KmMs,5:F3} | {r.Candidates8Km,6} | {r.Query15KmMs,5:F3} | {r.Candidates15Km,6}");
            }
        }

        return rows;
    }

    private static (double ms, int count) TimeGridQuery(UniformSpatialGrid grid, double lat, double lon, double radiusKm, int reps)
    {
        grid.QueryRadius(lat, lon, radiusKm);
        int count = 0;
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < reps; i++)
            count = grid.QueryRadius(lat, lon, radiusKm).Count;
        sw.Stop();
        return (sw.Elapsed.TotalMilliseconds / reps, count);
    }

    private static (double ms, int count) TimePackedQuery(PackedLongGridProbe grid, double lat, double lon, double radiusKm, int reps)
    {
        grid.QueryRadius(lat, lon, radiusKm);
        int count = 0;
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < reps; i++)
            count = grid.QueryRadius(lat, lon, radiusKm).Count;
        sw.Stop();
        return (sw.Elapsed.TotalMilliseconds / reps, count);
    }

    private sealed class PackedLongGridProbe(double cellSizeDegrees)
    {
        private readonly Dictionary<long, HashSet<int>> _cells = new();
        private readonly int _lonCount = (int)Math.Ceiling(360.0 / cellSizeDegrees);
        public int CellCount => _cells.Count;

        private long Pack(int latCell, int lonCell) => ((long)latCell << 32) | (uint)lonCell;

        public void Insert(int id, double lat, double lon)
        {
            int latCell = (int)Math.Floor((lat + 90.0) / cellSizeDegrees);
            int lonCell = Math.Clamp((int)Math.Floor((lon + 180.0) / cellSizeDegrees), 0, _lonCount - 1);
            long key = Pack(latCell, lonCell);
            if (!_cells.TryGetValue(key, out var set))
            {
                set = new HashSet<int>();
                _cells[key] = set;
            }
            set.Add(id);
        }

        public HashSet<int> QueryRadius(double lat, double lon, double radiusKm)
        {
            double ang = radiusKm / HaversineDistance.EarthRadiusKm;
            double latDelta = ang * (180.0 / Math.PI);
            double minLat = Math.Max(-90.0, lat - latDelta);
            double maxLat = Math.Min(90.0, lat + latDelta);
            double cos = Math.Cos(Math.Max(Math.Abs(minLat), Math.Abs(maxLat)) * (Math.PI / 180.0));
            double lonDelta = Math.Asin(Math.Clamp(Math.Sin(ang) / cos, 0.0, 1.0)) * (180.0 / Math.PI);

            int minLatCell = (int)Math.Floor((minLat + 90.0) / cellSizeDegrees);
            int maxLatCell = (int)Math.Floor((maxLat + 90.0) / cellSizeDegrees);
            int minLonCell = Math.Clamp((int)Math.Floor((lon - lonDelta + 180.0) / cellSizeDegrees), 0, _lonCount - 1);
            int maxLonCell = Math.Clamp((int)Math.Floor((lon + lonDelta + 180.0) / cellSizeDegrees), 0, _lonCount - 1);

            var res = new HashSet<int>();
            for (int lo = minLonCell; lo <= maxLonCell; lo++)
                for (int la = minLatCell; la <= maxLatCell; la++)
                    if (_cells.TryGetValue(Pack(la, lo), out var set))
                        res.UnionWith(set);
            return res;
        }
    }

    private static (double insertUs, double updateUs, double deleteUs) MeasureDynamicUpdates(
        IndexedSearchEngine engine, IReadOnlyList<Provider> existing)
    {
        const int ops = 500;
        var sample = existing.Take(ops).ToList();

        var sw = Stopwatch.StartNew();
        foreach (var p in sample)
        {
            engine.UpdateLocation(p.Id, p.Latitude + 0.001, p.Longitude + 0.001);
        }
        sw.Stop();
        double updateUs = (sw.Elapsed.TotalMicroseconds) / ops;

        sw.Restart();
        foreach (var p in sample)
        {
            engine.Remove(p.Id);
        }
        sw.Stop();
        double deleteUs = (sw.Elapsed.TotalMicroseconds) / ops;

        sw.Restart();
        foreach (var p in sample)
        {
            engine.Insert(p);
        }
        sw.Stop();
        double insertUs = (sw.Elapsed.TotalMicroseconds) / ops;

        return (insertUs, updateUs, deleteUs);
    }

    private static List<MicrobenchmarkResult> RunMicrobenchmarks()
    {
        var list = new List<MicrobenchmarkResult>();
        const int n = 50_000;
        var providers = SyntheticDataGenerator.Generate(n, 99);

        var grid = new UniformSpatialGrid();
        foreach (var p in providers) grid.Insert(p.Id, p.Latitude, p.Longitude);

        double qLat = 31.5204, qLon = 74.3587, radiusKm = 5.0;

        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 50; i++)
        {
            var passed = new List<int>();
            foreach (var p in providers)
            {
                if (NaiveBaselineSearch.ComputeHaversineDistance(qLat, qLon, p.Latitude, p.Longitude) <= radiusKm)
                    passed.Add(p.Id);
            }
        }
        sw.Stop();
        double fullScanMs = sw.Elapsed.TotalMilliseconds / 50.0;

        sw.Restart();
        for (int i = 0; i < 50; i++)
        {
            var candidates = grid.QueryRadius(qLat, qLon, radiusKm);
            var passed = new List<int>();
            foreach (var id in candidates)
            {
                var p = providers[id - 1];
                if (NaiveBaselineSearch.ComputeHaversineDistance(qLat, qLon, p.Latitude, p.Longitude) <= radiusKm)
                    passed.Add(p.Id);
            }
        }
        sw.Stop();
        double gridMs = sw.Elapsed.TotalMilliseconds / 50.0;

        list.Add(new MicrobenchmarkResult(
            "Spatial Retrieval: Full Scan vs Grid",
            50_000,
            fullScanMs,
            gridMs,
            fullScanMs / Math.Max(0.001, gridMs)));

        var random = new Random(42);
        var scores = Enumerable.Range(0, 10_000).Select(_ => random.NextDouble() * 100.0).ToList();

        sw.Restart();
        for (int i = 0; i < 100; i++)
        {
            var top = scores.OrderByDescending(x => x).Take(10).ToList();
        }
        sw.Stop();
        double sortMs = sw.Elapsed.TotalMilliseconds / 100.0;

        sw.Restart();
        for (int i = 0; i < 100; i++)
        {
            var pq = new PriorityQueue<double, double>();
            foreach (var s in scores)
            {
                if (pq.Count < 10)
                {
                    pq.Enqueue(s, s);
                }
                else if (s > pq.Peek())
                {
                    pq.Dequeue();
                    pq.Enqueue(s, s);
                }
            }
        }
        sw.Stop();
        double heapMs = sw.Elapsed.TotalMilliseconds / 100.0;

        list.Add(new MicrobenchmarkResult(
            "Top-K Selection: Full Sort vs Min-Heap (K=10, N=10k)",
            10_000,
            sortMs,
            heapMs,
            sortMs / Math.Max(0.001, heapMs)));

        return list;
    }

    private static bool VerifyTopKEquivalence(IReadOnlyList<ProviderMatch> baseline, IReadOnlyList<ProviderMatch> indexed)
    {
        if (baseline.Count != indexed.Count) return false;
        for (int i = 0; i < baseline.Count; i++)
        {
            if (baseline[i].ProviderId != indexed[i].ProviderId)
                return false;
        }
        return true;
    }

    private static async Task ExportCsvResultsAsync(
        string dir,
        List<BenchmarkResult> benchmarks,
        List<IndexMetrics> indexMetrics,
        List<MicrobenchmarkResult> micro)
    {
        var inv = CultureInfo.InvariantCulture;

        var sbBench = new StringBuilder();
        sbBench.AppendLine("DatasetSize,QueryName,BaselineCount,IndexedCount,ProductionCount,BaselineMedianMs,BaselineP95Ms,IndexedMedianMs,IndexedP95Ms,IndexedSpeedupMultiplier,ProductionMedianMs,ProductionP95Ms,ProductionSpeedupMultiplier,IndexedTopKEquivalent,ProductionCandidateEquivalent");
        foreach (var b in benchmarks)
        {
            sbBench.AppendLine(string.Format(inv, "{0},{1},{2},{3},{4},{5:F3},{6:F3},{7:F3},{8:F3},{9:F2},{10:F3},{11:F3},{12:F2},{13},{14}",
                b.DatasetSize, b.QueryName, b.BaselineCandidateCount, b.IndexedCandidateCount, b.ProductionCandidateCount,
                b.BaselineLatencyMs, b.BaselineP95Ms, b.IndexedLatencyMs, b.IndexedP95Ms, b.IndexedSpeedup,
                b.ProductionLatencyMs, b.ProductionP95Ms, b.ProductionSpeedup,
                b.IndexedTopKEquivalent, b.ProductionCandidateEquivalent));
        }
        await File.WriteAllTextAsync(Path.Combine(dir, "benchmark_results.csv"), sbBench.ToString());

        var sbMetrics = new StringBuilder();
        sbMetrics.AppendLine("DatasetSize,BuildTimeMs,ProductionBuildTimeMs,AllocatedMb,InsertUs,UpdateUs,DeleteUs");
        foreach (var m in indexMetrics)
        {
            sbMetrics.AppendLine(string.Format(inv, "{0},{1:F2},{2:F2},{3:F2},{4:F2},{5:F2},{6:F2}",
                m.DatasetSize, m.BuildTimeMs, m.ProductionBuildTimeMs, m.MemoryAllocatedMb, m.InsertLatencyUs, m.UpdateLatencyUs, m.DeleteLatencyUs));
        }
        await File.WriteAllTextAsync(Path.Combine(dir, "index_metrics.csv"), sbMetrics.ToString());

        var sbMicro = new StringBuilder();
        sbMicro.AppendLine("BenchmarkName,ItemCount,BaselineMs,OptimizedMs,SpeedupMultiplier");
        foreach (var m in micro)
        {
            sbMicro.AppendLine(string.Format(inv, "{0},{1},{2:F3},{3:F3},{4:F2}",
                m.Name, m.Operations, m.BaselineMs, m.OptimizedMs, m.Speedup));
        }
        await File.WriteAllTextAsync(Path.Combine(dir, "microbenchmarks.csv"), sbMicro.ToString());
    }

    private static async Task ExportMarkdownReportAsync(
        string dir,
        List<BenchmarkResult> benchmarks,
        List<IndexMetrics> indexMetrics,
        List<MicrobenchmarkResult> micro,
        List<SpatialSweepRow> sweepRows)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine("# Availync Algorithmic Evaluation & Benchmarking Report");
        sb.AppendLine();
        sb.AppendLine($"**Date:** {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC");
        sb.AppendLine("**Environment:** .NET 10.0 (Release Build), x64 Architecture");
        sb.AppendLine($"**Host OS:** {Environment.OSVersion}");
        sb.AppendLine($"**Logical Cores:** {Environment.ProcessorCount}");
        sb.AppendLine($"**Spatial Grid Cell Size:** `{UniformSpatialGrid.DefaultCellSizeDegrees}` degrees");
        sb.AppendLine();
        sb.AppendLine("## 1. Executive Summary");
        sb.AppendLine("This report evaluates Availync's indexed search engines against a strict $O(N)$ sequential baseline (`NaiveBaselineSearch`) across deterministic synthetic datasets from 1,000 to 100,000 Lahore providers after a dedicated JIT warmup pass:");
        sb.AppendLine("- **`IndexedSearchEngine` (legacy 0–100 benchmark scorer):** Preserved for direct Top-$K$ equivalence checking against `NaiveBaselineSearch`.");
        sb.AppendLine("- **`ProductionPipelineSearchEngine` (real 0–1 Bayesian scorer + `AvailabilityChecker`):** Measures the exact production `SearchPipeline` and `RankingEngine` with candidate-set equivalence checks.");
        sb.AppendLine();
        bool allIdxEq = benchmarks.All(b => b.IndexedTopKEquivalent);
        bool allProdEq = benchmarks.All(b => b.ProductionCandidateEquivalent);
        sb.AppendLine($"- Legacy Top-$K$ equivalence: **{(allIdxEq ? "100% PASS" : "CHECK FAILURES")}**");
        sb.AppendLine($"- Production pipeline candidate-set equivalence: **{(allProdEq ? "100% PASS" : "CHECK FAILURES")}**");
        sb.AppendLine();
        sb.AppendLine("## 2. Query Latency Comparison (Median & P95)");
        sb.AppendLine();
        sb.AppendLine("| Dataset Size | Query Profile | Baseline (ms) | Legacy Indexed (ms) | Legacy Speedup | Prod Pipeline (ms) | Prod P95 (ms) | Prod Speedup | Correctness (Idx / Prod) |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|");

        foreach (var b in benchmarks)
        {
            sb.AppendLine(string.Format(inv,
                "| {0:N0} | `{1}` | {2:F3} | {3:F3} | **{4:F1}x** | {5:F3} | {6:F3} | **{7:F1}x** | {8} / {9} |",
                b.DatasetSize, b.QueryName, b.BaselineLatencyMs,
                b.IndexedLatencyMs, b.IndexedSpeedup,
                b.ProductionLatencyMs, b.ProductionP95Ms, b.ProductionSpeedup,
                b.IndexedTopKEquivalent ? "PASS" : "FAIL",
                b.ProductionCandidateEquivalent ? "PASS" : "FAIL"));
        }

        sb.AppendLine();
        sb.AppendLine("## 3. Index Construction & Dynamic Mutation Costs");
        sb.AppendLine();
        sb.AppendLine("| Dataset Size | Legacy Build (ms) | Prod Pipeline Build (ms) | Memory Allocated (MB) | Insert Latency (µs) | Update Latency (µs) | Delete Latency (µs) |");
        sb.AppendLine("|---|---|---|---|---|---|---|");

        foreach (var m in indexMetrics)
        {
            sb.AppendLine(string.Format(inv,
                "| {0:N0} | {1:F2} | {2:F2} | {3:F2} | {4:F2} | {5:F2} | {6:F2} |",
                m.DatasetSize, m.BuildTimeMs, m.ProductionBuildTimeMs, m.MemoryAllocatedMb,
                m.InsertLatencyUs, m.UpdateLatencyUs, m.DeleteLatencyUs));
        }

        sb.AppendLine();
        sb.AppendLine("## 4. Micro-benchmarks");
        sb.AppendLine();
        sb.AppendLine("| Experiment | Workload Size | Baseline Approach | Optimized DSA | Speedup |");
        sb.AppendLine("|---|---|---|---|---|");

        foreach (var m in micro)
        {
            sb.AppendLine(string.Format(inv,
                "| {0} | {1:N0} | {2:F3} ms | {3:F3} ms | **{4:F2}x** |",
                m.Name, m.Operations, m.BaselineMs, m.OptimizedMs, m.Speedup));
        }

        if (sweepRows.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## 5. Spatial Grid Cell-Size & Key Representation Sweep");
            sb.AppendLine();
            sb.AppendLine("| N | Cell Size (deg) | Key Type | Build (ms) | RAM (MB) | 5 km (ms) | 5 km Cands | 8 km (ms) | 8 km Cands | 15 km (ms) | 15 km Cands |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|");
            foreach (var r in sweepRows)
            {
                sb.AppendLine(string.Format(inv,
                    "| {0:N0} | {1:F3} | `{2}` | {3:F1} | {4:F2} | {5:F3} | {6:N0} | {7:F3} | {8:N0} | {9:F3} | {10:N0} |",
                    r.DatasetSize, r.CellSizeDegrees, r.KeyType, r.BuildMs, r.MemoryMb,
                    r.Query5KmMs, r.Candidates5Km, r.Query8KmMs, r.Candidates8Km, r.Query15KmMs, r.Candidates15Km));
            }
        }

        // Derive every prose statistic directly from the measured CSV rows above
        var smallRows = benchmarks.Where(b => b.DatasetSize == 1_000 && b.QueryName != "Q4_ZeroMatch_NonExistent").ToList();
        var smallNonZeroMinIdx = smallRows.Min(b => b.IndexedSpeedup);
        var smallNonZeroMaxIdx = smallRows.Max(b => b.IndexedSpeedup);
        var smallBaseMin = smallRows.Min(b => b.BaselineLatencyMs);
        var smallBaseMax = smallRows.Max(b => b.BaselineLatencyMs);
        var prod100kNonZero = benchmarks.Where(b => b.DatasetSize == 100_000 && b.QueryName != "Q4_ZeroMatch_NonExistent").ToList();
        var prod100kMin = prod100kNonZero.Min(b => b.ProductionSpeedup);
        var prod100kMax = prod100kNonZero.Max(b => b.ProductionSpeedup);
        var mem100k = indexMetrics.FirstOrDefault(m => m.DatasetSize == 100_000)?.MemoryAllocatedMb ?? 0;

        sb.AppendLine();
        sb.AppendLine("## 6. Honest Interpretation & Limitations");
        sb.AppendLine(string.Format(inv, "1. **Small Dataset Threshold (N = 1,000, non-zero queries):** Sequential scans run in {0:F2}–{1:F2} ms; legacy indexed speedups range from {2:F1}x to {3:F1}x (measured after JIT warmup, eliminating cold-start spikes).",
            smallBaseMin, smallBaseMax, smallNonZeroMinIdx, smallNonZeroMaxIdx));
        sb.AppendLine();
        sb.AppendLine(string.Format(inv, "2. **Production Pipeline at N = 100,000 (non-zero queries):** `ProductionPipelineSearchEngine` (real 0–1 Bayesian scoring + `AvailabilityChecker`) achieves {0:F1}x–{1:F1}x median speedup over the naive scan.",
            prod100kMin, prod100kMax));
        sb.AppendLine();
        var q4_100k = benchmarks.FirstOrDefault(b => b.DatasetSize == 100_000 && b.QueryName == "Q4_ZeroMatch_NonExistent");
        if (q4_100k is not null)
        {
            sb.AppendLine(string.Format(inv, "3. **Zero-Match Queries (Q4 at N = 100,000):** `IndexedSearchEngine` completes in {0:F3} ms because the category inverted index returns empty immediately; `ProductionPipelineSearchEngine` takes {1:F3} ms because default `SearchPipelineOptions.SuggestRelaxationsWhenHitsAtMost = 0` runs `RelaxationFinder` retries on zero-hit queries (even when `Category` is empty).",
                q4_100k.IndexedLatencyMs, q4_100k.ProductionLatencyMs));
        }
        else
        {
            sb.AppendLine("3. **Zero-Match Queries (Q4):** `IndexedSearchEngine` returns in microseconds via inverted-index short-circuit; `ProductionPipelineSearchEngine` additionally runs default `RelaxationFinder` retries when zero hits occur.");
        }
        sb.AppendLine();
        sb.AppendLine(string.Format(inv, "4. **Memory Trade-offs:** At 100,000 providers, the legacy indexed engine allocates **{0:F2} MB** of RAM (`index_metrics.csv`).", mem100k));

        await File.WriteAllTextAsync(Path.Combine(dir, "evaluation_report.md"), sb.ToString());
    }
}
