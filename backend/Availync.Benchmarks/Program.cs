using Availync.Benchmarks.Harness;

namespace Availync.Benchmarks;

public class Program
{
    public static async Task Main(string[] args)
    {
        string rootDir = Directory.GetCurrentDirectory();
        while (!File.Exists(Path.Combine(rootDir, "Availync.slnx")) && Directory.GetParent(rootDir) != null)
        {
            rootDir = Directory.GetParent(rootDir)!.FullName;
        }

        string outputDir = Path.Combine(rootDir, "docs", "benchmarks");

        var runner = new BenchmarkRunner();
        if (args.Contains("--spatial-sweep", StringComparer.OrdinalIgnoreCase))
        {
            runner.RunSpatialGridSweep();
            return;
        }
        await runner.RunAndExportAsync(outputDir);
    }
}
