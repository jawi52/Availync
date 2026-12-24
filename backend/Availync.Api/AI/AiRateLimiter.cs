using System.Collections.Concurrent;
using Microsoft.Extensions.Options;

namespace Availync.Api.AI;

public sealed record AiRateLimitDecision(
    bool Allowed,
    string? Reason = null,
    int RetryAfterSeconds = 0,
    IDisposable? ConcurrencyLease = null);

public interface IAiRateLimiter
{
    AiRateLimitDecision TryAcquire(int? userId, string ipAddress);
}

/// <summary>
/// Per-user, per-IP, and global sliding-window AI rate limiter with concurrency caps and abuse cooldowns.
/// Designed behind IAiRateLimiter so multi-replica deployments can swap in a distributed store (e.g. Redis/SQL)
/// without changing controllers or services.
/// </summary>
public sealed class SlidingWindowAiRateLimiter : IAiRateLimiter
{
    private readonly IOptionsMonitor<AiOptions> _options;
    private readonly IAiUsageTracker _usage;

    private readonly ConcurrentDictionary<string, BucketState> _buckets = new();
    private readonly BucketState _globalBucket = new();
    private int _globalInFlight;

    public SlidingWindowAiRateLimiter(IOptionsMonitor<AiOptions> options, IAiUsageTracker usage)
    {
        _options = options;
        _usage = usage;
    }

    public AiRateLimitDecision TryAcquire(int? userId, string ipAddress)
    {
        var cfg = _options.CurrentValue.RateLimits;
        var now = DateTimeOffset.UtcNow;
        var safeIp = string.IsNullOrWhiteSpace(ipAddress) ? "unknown" : ipAddress.Trim();

        // 1. Global concurrency check
        int maxGlobalConc = Math.Max(1, cfg.MaxConcurrentGlobal);
        int currentGlobal = Interlocked.Increment(ref _globalInFlight);
        if (currentGlobal > maxGlobalConc)
        {
            Interlocked.Decrement(ref _globalInFlight);
            _usage.RecordRateLimitEvent("global");
            return new AiRateLimitDecision(false, "AI service is currently busy. Please try again in a few seconds.", 5);
        }

        // 2. Global rate window check
        if (!TryConsume(_globalBucket, now, cfg.GlobalPerMinute, 0, cfg.GlobalPerDay, 0, 0, out int globalRetry))
        {
            Interlocked.Decrement(ref _globalInFlight);
            _usage.RecordRateLimitEvent("global");
            return new AiRateLimitDecision(false, "Global AI capacity quota reached. Please try again shortly.", globalRetry);
        }

        string partitionKey = userId is int uid ? $"user:{uid}" : $"ip:{safeIp}";
        var bucket = _buckets.GetOrAdd(partitionKey, _ => new BucketState());

        int perMin = userId.HasValue ? cfg.UserPerMinute : cfg.AnonymousPerMinute;
        int perHour = userId.HasValue ? cfg.UserPerHour : cfg.AnonymousPerHour;
        int perDay = userId.HasValue ? cfg.UserPerDay : cfg.AnonymousPerDay;
        int maxConc = userId.HasValue ? Math.Max(1, cfg.MaxConcurrentPerUser) : Math.Max(1, cfg.MaxConcurrentPerIp);

        // Also enforce a secondary per-IP limit for authenticated users sharing/spoofing protection
        if (userId.HasValue)
        {
            var ipBucket = _buckets.GetOrAdd($"auth-ip:{safeIp}", _ => new BucketState());
            if (!TryConsume(ipBucket, now, Math.Max(perMin * 2, 30), Math.Max(perHour * 2, 200), Math.Max(perDay * 2, 800),
                cfg.AbuseThresholdViolations, cfg.AbuseCooldownSeconds, out int ipRetry))
            {
                Interlocked.Decrement(ref _globalInFlight);
                _usage.RecordRateLimitEvent(partitionKey);
                return new AiRateLimitDecision(false, "Too many AI requests from this network. Please wait before retrying.", ipRetry);
            }
        }

        lock (bucket.Sync)
        {
            if (bucket.CooldownUntil > now)
            {
                Interlocked.Decrement(ref _globalInFlight);
                int wait = Math.Max(1, (int)Math.Ceiling((bucket.CooldownUntil - now).TotalSeconds));
                _usage.RecordRateLimitEvent(partitionKey);
                return new AiRateLimitDecision(false, "Temporary AI cooldown active due to repeated rate-limit violations.", wait);
            }

            if (bucket.InFlight >= maxConc)
            {
                Interlocked.Decrement(ref _globalInFlight);
                _usage.RecordRateLimitEvent(partitionKey);
                return new AiRateLimitDecision(false, "Too many concurrent AI requests. Please wait for your current request to finish.", 3);
            }

            if (!TryConsumeLocked(bucket, now, perMin, perHour, perDay, cfg.AbuseThresholdViolations, cfg.AbuseCooldownSeconds, out int retrySec))
            {
                Interlocked.Decrement(ref _globalInFlight);
                _usage.RecordRateLimitEvent(partitionKey);
                return new AiRateLimitDecision(
                    false,
                    userId.HasValue
                        ? "You have reached your AI request limit. Please wait before trying again."
                        : "Anonymous AI request limit reached. Sign in or wait before trying again.",
                    retrySec);
            }

            bucket.InFlight++;
        }

        return new AiRateLimitDecision(
            true,
            ConcurrencyLease: new Lease(bucket, () => Interlocked.Decrement(ref _globalInFlight)));
    }

    private static bool TryConsume(
        BucketState bucket,
        DateTimeOffset now,
        int perMin,
        int perHour,
        int perDay,
        int abuseThreshold,
        int cooldownSeconds,
        out int retryAfterSeconds)
    {
        lock (bucket.Sync)
        {
            return TryConsumeLocked(bucket, now, perMin, perHour, perDay, abuseThreshold, cooldownSeconds, out retryAfterSeconds);
        }
    }

    private static bool TryConsumeLocked(
        BucketState bucket,
        DateTimeOffset now,
        int perMin,
        int perHour,
        int perDay,
        int abuseThreshold,
        int cooldownSeconds,
        out int retryAfterSeconds)
    {
        retryAfterSeconds = 0;

        var dayCutoff = now.AddDays(-1);
        while (bucket.Timestamps.Count > 0 && bucket.Timestamps.Peek() <= dayCutoff)
        {
            bucket.Timestamps.Dequeue();
        }

        if (perDay > 0 && bucket.Timestamps.Count >= perDay)
        {
            retryAfterSeconds = 3600;
            RecordViolation(bucket, now, abuseThreshold, cooldownSeconds);
            return false;
        }

        if (perHour > 0)
        {
            var hourCutoff = now.AddHours(-1);
            int hourCount = bucket.Timestamps.Count(t => t > hourCutoff);
            if (hourCount >= perHour)
            {
                retryAfterSeconds = 120;
                RecordViolation(bucket, now, abuseThreshold, cooldownSeconds);
                return false;
            }
        }

        if (perMin > 0)
        {
            var minCutoff = now.AddMinutes(-1);
            int minCount = bucket.Timestamps.Count(t => t > minCutoff);
            if (minCount >= perMin)
            {
                retryAfterSeconds = 60;
                RecordViolation(bucket, now, abuseThreshold, cooldownSeconds);
                return false;
            }
        }

        bucket.Timestamps.Enqueue(now);
        return true;
    }

    private static void RecordViolation(BucketState bucket, DateTimeOffset now, int threshold, int cooldownSeconds)
    {
        var windowStart = now.AddMinutes(-5);
        while (bucket.Violations.Count > 0 && bucket.Violations.Peek() <= windowStart)
            bucket.Violations.Dequeue();
        bucket.Violations.Enqueue(now);

        if (threshold > 0 && cooldownSeconds > 0 && bucket.Violations.Count >= threshold)
        {
            bucket.CooldownUntil = now.AddSeconds(cooldownSeconds);
        }
    }

    private sealed class BucketState
    {
        public readonly object Sync = new();
        public readonly Queue<DateTimeOffset> Timestamps = new();
        public readonly Queue<DateTimeOffset> Violations = new();
        public DateTimeOffset CooldownUntil = DateTimeOffset.MinValue;
        public int InFlight;
    }

    private sealed class Lease(BucketState bucket, Action releaseGlobal) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            lock (bucket.Sync)
            {
                if (bucket.InFlight > 0) bucket.InFlight--;
            }
            releaseGlobal();
        }
    }
}
