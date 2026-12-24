namespace Availync.Api.Extensions;

/// <summary>
/// Loads local key=value variables from a `.env` file when present (walking upward from content/base directory)
/// into ASP.NET Core configuration, mapping `__` to hierarchical `:` keys without overwriting OS environment variables.
/// </summary>
public static class DotEnvConfigurationExtensions
{
    public static IConfigurationBuilder AddDotEnvIfPresent(
        this IConfigurationBuilder builder,
        params string[] searchRoots)
    {
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        foreach (var root in searchRoots.Where(r => !string.IsNullOrWhiteSpace(r)))
        {
            var dir = new DirectoryInfo(root);
            while (dir is not null)
            {
                var candidate = Path.Combine(dir.FullName, ".env");
                if (File.Exists(candidate))
                {
                    ParseDotEnv(candidate, values);
                    break;
                }
                dir = dir.Parent;
            }
            if (values.Count > 0)
                break;
        }

        if (values.Count > 0)
        {
            builder.AddInMemoryCollection(values);
        }

        return builder;
    }

    private static void ParseDotEnv(string filePath, IDictionary<string, string?> target)
    {
        foreach (var rawLine in File.ReadAllLines(filePath))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#'))
                continue;

            if (line.StartsWith("export ", StringComparison.OrdinalIgnoreCase))
                line = line[7..].TrimStart();

            int sep = line.IndexOf('=');
            if (sep <= 0)
                continue;

            var key = line[..sep].Trim().Replace("__", ":", StringComparison.Ordinal);
            var val = line[(sep + 1)..].Trim();
            if ((val.StartsWith('"') && val.EndsWith('"') && val.Length >= 2) ||
                (val.StartsWith('\'') && val.EndsWith('\'') && val.Length >= 2))
            {
                val = val[1..^1];
            }

            if (!string.IsNullOrWhiteSpace(key))
            {
                target[key] = val;
            }
        }
    }
}
