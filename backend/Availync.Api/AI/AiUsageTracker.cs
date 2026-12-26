using System.Collections.Concurrent;
using Availync.Data;
using Dapper;
using Microsoft.Extensions.Options;

namespace Availync.Api.AI;

public sealed record AiProviderUsageSummary(
    long Requests,
    long InputTokens,
    long OutputTokens,
    long Failures,
    decimal? EstimatedCostUsd,
    bool CostEstimateAvailable);

public sealed record AiBudgetConfigurationSummary(
    long DailyTokenBudget,
    long MonthlyTokenBudget,
    decimal? DailySpendLimitUsd,
    decimal? MonthlySpendLimitUsd,
    int WarningThresholdPercent,
    bool HardStopOnBudgetExceeded);

public sealed record AiUsageSnapshot(
    DateOnly UtcDay,
    string UtcMonth,
    AiProviderUsageSummary Gemini,
    AiProviderUsageSummary Groq,
    long TotalFallbacks,
    long TotalRateLimitEvents,
    long DailyTokensUsed,
    long MonthlyTokensUsed,
    decimal? DailyEstimatedCostUsd,
    decimal? MonthlyEstimatedCostUsd,
    bool BudgetWarningActive,
    bool BudgetHardStopped,
    string? BudgetStatusMessage,
    string PersistenceMode,
    bool PersistenceHealthy,
    IReadOnlyDictionary<string, long> TopAccountTokens,
    AiBudgetConfigurationSummary BudgetConfig);

public sealed record AiPersistedPeriodTotals(
    DateOnly UtcDay,
    string UtcMonth,
    long DailyTokens,
    decimal DailyCostUsd,
    bool DailyCostAllKnown,
    long MonthlyTokens,
    decimal MonthlyCostUsd,
    bool MonthlyCostAllKnown,
    long GeminiRequests,
    long GeminiInputTokens,
    long GeminiOutputTokens,
    long GroqRequests,
    long GroqInputTokens,
    long GroqOutputTokens,
    long TotalFallbacks,
    IReadOnlyDictionary<string, long> AccountTokens);

public interface IAiBudgetReservation : IDisposable
{
    Task CommitAsync(string providerName, int inputTokens, int outputTokens, bool fallbackUsed, string? accountKey, CancellationToken ct = default);
}

public interface IAiUsageTracker
{
    Task EnsureHydratedAsync(CancellationToken ct = default);
    IAiBudgetReservation ReserveBudget(int estimatedTokens, out string? warningMessage);
    void CheckBudgetOrThrow(out string? warningMessage);
    Task RecordSuccessAsync(string providerName, int inputTokens, int outputTokens, bool fallbackUsed, string? accountKey = null, CancellationToken ct = default);
    void RecordFailure(string providerName);
    void RecordRateLimitEvent(string? accountKey = null);
    void UpdateRuntimeBudget(
        long? dailyTokenBudget,
        long? monthlyTokenBudget,
        decimal? dailySpendLimitUsd,
        decimal? monthlySpendLimitUsd,
        int? warningThresholdPercent,
        bool? hardStopOnBudgetExceeded);
    AiUsageSnapshot GetSnapshot();
}

/// <summary>
/// Hydrates durable AI usage totals from IAiUsageStore asynchronously during host startup
/// so request threads never block on sync-over-async SQL I/O.
/// </summary>
public sealed class AiUsageHydrationHostedService(
    IAiUsageTracker usageTracker,
    ILogger<AiUsageHydrationHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await usageTracker.EnsureHydratedAsync(cancellationToken);
        logger.LogInformation("AI usage tracker hydration completed.");
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

public interface IAiUsageStore
{
    string Mode { get; }
    bool IsHealthy { get; }
    Task<AiPersistedPeriodTotals?> LoadCurrentPeriodTotalsAsync(DateOnly utcDay, string utcMonth, CancellationToken ct = default);
    Task<bool> TryPersistDeltaAsync(string providerName, long inputTokens, long outputTokens, decimal? costUsd, bool fallbackUsed, string? accountKey, CancellationToken ct = default);
}

public sealed class InMemoryAiUsageStore : IAiUsageStore
{
    public string Mode => "InMemory (Single-Replica)";
    public bool IsHealthy => true;

    public Task<AiPersistedPeriodTotals?> LoadCurrentPeriodTotalsAsync(DateOnly utcDay, string utcMonth, CancellationToken ct = default)
        => Task.FromResult<AiPersistedPeriodTotals?>(null);

    public Task<bool> TryPersistDeltaAsync(string providerName, long inputTokens, long outputTokens, decimal? costUsd, bool fallbackUsed, string? accountKey, CancellationToken ct = default)
        => Task.FromResult(true);
}

/// <summary>
/// Durable SQL Server ledger adapter for dbo.AiUsageLedger (script 010).
/// Never executes DDL at runtime; reconstructs active UTC day/month totals on startup/first use,
/// and marks IsHealthy=false if the ledger table is missing or unreachable so hard-budget enforcement fails safely.
/// </summary>
public sealed class SqlAiUsageStore(
    ISqlConnectionFactory connectionFactory,
    ILogger<SqlAiUsageStore> logger) : IAiUsageStore
{
    private volatile bool _healthy = true;
    public string Mode => "SqlServer";
    public bool IsHealthy => _healthy;

    public async Task<AiPersistedPeriodTotals?> LoadCurrentPeriodTotalsAsync(DateOnly utcDay, string utcMonth, CancellationToken ct = default)
    {
        const string checkSql = "SELECT CASE WHEN OBJECT_ID(N'dbo.AiUsageLedger', N'U') IS NOT NULL THEN 1 ELSE 0 END;";
        const string monthlySql = """
            SELECT
                provider_name AS ProviderName,
                COUNT_BIG(*) AS Requests,
                COALESCE(SUM(input_tokens), 0) AS InputTokens,
                COALESCE(SUM(output_tokens), 0) AS OutputTokens,
                COALESCE(SUM(CASE WHEN utc_day = @UtcDay THEN input_tokens + output_tokens ELSE 0 END), 0) AS DailyTokens,
                COALESCE(SUM(estimated_cost_usd), 0) AS MonthlyCostUsd,
                COALESCE(SUM(CASE WHEN utc_day = @UtcDay THEN estimated_cost_usd ELSE 0 END), 0) AS DailyCostUsd,
                CAST(COALESCE(SUM(CASE WHEN estimated_cost_usd IS NULL THEN 1 ELSE 0 END), 0) AS BIGINT) AS MissingMonthlyCostCount,
                CAST(COALESCE(SUM(CASE WHEN utc_day = @UtcDay AND estimated_cost_usd IS NULL THEN 1 ELSE 0 END), 0) AS BIGINT) AS MissingDailyCostCount,
                CAST(COALESCE(SUM(CASE WHEN fallback_used = 1 THEN 1 ELSE 0 END), 0) AS BIGINT) AS Fallbacks
            FROM dbo.AiUsageLedger
            WHERE utc_month = @UtcMonth
            GROUP BY provider_name;
            """;
        const string accountsSql = """
            SELECT TOP 25
                account_key AS AccountKey,
                SUM(input_tokens + output_tokens) AS Tokens
            FROM dbo.AiUsageLedger
            WHERE utc_month = @UtcMonth AND account_key IS NOT NULL
            GROUP BY account_key
            ORDER BY Tokens DESC;
            """;

        try
        {
            await using var conn = connectionFactory.Create();
            await conn.OpenAsync(ct);

            var exists = await conn.ExecuteScalarAsync<int>(new CommandDefinition(checkSql, cancellationToken: ct));
            if (exists == 0)
            {
                _healthy = false;
                logger.LogWarning("AI:UsageStore:Mode is SqlServer but dbo.AiUsageLedger is missing (apply db/schema/010_ai_usage_ledger.sql). Marking SQL usage persistence unhealthy.");
                return null;
            }

            var dayDt = utcDay.ToDateTime(TimeOnly.MinValue);
            var rows = (await conn.QueryAsync<ProviderAggregateRow>(
                new CommandDefinition(monthlySql, new { UtcDay = dayDt, UtcMonth = utcMonth }, cancellationToken: ct))).ToList();
            var accountRows = (await conn.QueryAsync<AccountAggregateRow>(
                new CommandDefinition(accountsSql, new { UtcMonth = utcMonth }, cancellationToken: ct))).ToList();

            long dailyTokens = 0, monthlyTokens = 0, gemReq = 0, gemIn = 0, gemOut = 0, groqReq = 0, groqIn = 0, groqOut = 0, fallbacks = 0;
            decimal dailyCost = 0m, monthlyCost = 0m;
            bool dailyCostKnown = true, monthlyCostKnown = true;

            foreach (var r in rows)
            {
                dailyTokens += r.DailyTokens;
                monthlyTokens += r.InputTokens + r.OutputTokens;
                dailyCost += r.DailyCostUsd;
                monthlyCost += r.MonthlyCostUsd;
                fallbacks += r.Fallbacks;
                if (r.MissingDailyCostCount > 0) dailyCostKnown = false;
                if (r.MissingMonthlyCostCount > 0) monthlyCostKnown = false;

                if (r.ProviderName.Equals("Gemini", StringComparison.OrdinalIgnoreCase))
                {
                    gemReq += r.Requests;
                    gemIn += r.InputTokens;
                    gemOut += r.OutputTokens;
                }
                else if (r.ProviderName.Equals("Groq", StringComparison.OrdinalIgnoreCase))
                {
                    groqReq += r.Requests;
                    groqIn += r.InputTokens;
                    groqOut += r.OutputTokens;
                }
            }

            var accounts = accountRows.ToDictionary(a => a.AccountKey, a => a.Tokens, StringComparer.OrdinalIgnoreCase);
            _healthy = true;
            return new AiPersistedPeriodTotals(
                utcDay, utcMonth, dailyTokens, dailyCost, dailyCostKnown,
                monthlyTokens, monthlyCost, monthlyCostKnown,
                gemReq, gemIn, gemOut, groqReq, groqIn, groqOut, fallbacks, accounts);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _healthy = false;
            logger.LogWarning(ex, "Could not hydrate AI usage totals from dbo.AiUsageLedger.");
            return null;
        }
    }

    public async Task<bool> TryPersistDeltaAsync(string providerName, long inputTokens, long outputTokens, decimal? costUsd, bool fallbackUsed, string? accountKey, CancellationToken ct = default)
    {
        const string sql = """
            INSERT INTO dbo.AiUsageLedger (utc_day, utc_month, provider_name, input_tokens, output_tokens, estimated_cost_usd, fallback_used, account_key)
            VALUES (@UtcDay, @UtcMonth, @ProviderName, @InputTokens, @OutputTokens, @CostUsd, @FallbackUsed, @AccountKey);
            """;
        try
        {
            var now = DateTime.UtcNow;
            await using var conn = connectionFactory.Create();
            await conn.OpenAsync(ct);
            await conn.ExecuteAsync(new CommandDefinition(sql, new
            {
                UtcDay = now.Date,
                UtcMonth = now.ToString("yyyy-MM"),
                ProviderName = providerName,
                InputTokens = inputTokens,
                OutputTokens = outputTokens,
                CostUsd = costUsd,
                FallbackUsed = fallbackUsed,
                AccountKey = accountKey?.Length > 100 ? accountKey[..100] : accountKey
            }, cancellationToken: ct));
            _healthy = true;
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _healthy = false;
            logger.LogWarning(ex, "Could not persist AI usage delta to dbo.AiUsageLedger.");
            return false;
        }
    }

    private sealed record ProviderAggregateRow(
        string ProviderName,
        long Requests,
        long InputTokens,
        long OutputTokens,
        long DailyTokens,
        decimal MonthlyCostUsd,
        decimal DailyCostUsd,
        long MissingMonthlyCostCount,
        long MissingDailyCostCount,
        long Fallbacks);

    private sealed record AccountAggregateRow(string AccountKey, long Tokens);
}

public sealed class AiUsageTracker : IAiUsageTracker
{
    private readonly IOptionsMonitor<AiOptions> _options;
    private readonly IAiUsageStore _store;
    private readonly ILogger<AiUsageTracker> _logger;
    private readonly object _sync = new();
    private readonly SemaphoreSlim _hydrationLock = new(1, 1);

    private volatile bool _hydrated;
    private DateOnly _currentDay = DateOnly.FromDateTime(DateTime.UtcNow);
    private string _currentMonth = DateTime.UtcNow.ToString("yyyy-MM");

    private long _geminiReq, _geminiIn, _geminiOut, _geminiFail;
    private long _groqReq, _groqIn, _groqOut, _groqFail;
    private long _fallbacks, _rateLimitEvents;

    private long _dailyTokens, _monthlyTokens;
    private long _reservedDailyTokens, _reservedMonthlyTokens;
    private decimal _dailyCostUsd, _monthlyCostUsd;
    private decimal _reservedDailyCostUsd, _reservedMonthlyCostUsd;
    private bool _dailyCostAvailable = true, _monthlyCostAvailable = true;

    private long? _runtimeDailyTokenBudget;
    private long? _runtimeMonthlyTokenBudget;
    private decimal? _runtimeDailySpendLimitUsd;
    private decimal? _runtimeMonthlySpendLimitUsd;
    private int? _runtimeWarningThresholdPercent;
    private bool? _runtimeHardStopOnBudgetExceeded;

    private readonly ConcurrentDictionary<string, long> _perAccountTokens = new();

    public AiUsageTracker(
        IOptionsMonitor<AiOptions> options,
        ILogger<AiUsageTracker> logger,
        IAiUsageStore? store = null)
    {
        _options = options;
        _logger = logger;
        _store = store ?? new InMemoryAiUsageStore();
        if (_store is InMemoryAiUsageStore)
            _hydrated = true;
    }

    public void UpdateRuntimeBudget(
        long? dailyTokenBudget,
        long? monthlyTokenBudget,
        decimal? dailySpendLimitUsd,
        decimal? monthlySpendLimitUsd,
        int? warningThresholdPercent,
        bool? hardStopOnBudgetExceeded)
    {
        if (dailyTokenBudget is < 0)
            throw new ArgumentException("DailyTokenBudget cannot be negative.");
        if (monthlyTokenBudget is < 0)
            throw new ArgumentException("MonthlyTokenBudget cannot be negative.");
        if (dailySpendLimitUsd is < 0)
            throw new ArgumentException("DailySpendLimitUsd cannot be negative.");
        if (monthlySpendLimitUsd is < 0)
            throw new ArgumentException("MonthlySpendLimitUsd cannot be negative.");
        if (warningThresholdPercent is < 1 or > 100)
            throw new ArgumentException("WarningThresholdPercent must be between 1 and 100.");

        lock (_sync)
        {
            if (dailyTokenBudget.HasValue) _runtimeDailyTokenBudget = dailyTokenBudget.Value;
            if (monthlyTokenBudget.HasValue) _runtimeMonthlyTokenBudget = monthlyTokenBudget.Value;
            if (dailySpendLimitUsd.HasValue) _runtimeDailySpendLimitUsd = dailySpendLimitUsd.Value;
            if (monthlySpendLimitUsd.HasValue) _runtimeMonthlySpendLimitUsd = monthlySpendLimitUsd.Value;
            if (warningThresholdPercent.HasValue) _runtimeWarningThresholdPercent = warningThresholdPercent.Value;
            if (hardStopOnBudgetExceeded.HasValue) _runtimeHardStopOnBudgetExceeded = hardStopOnBudgetExceeded.Value;
        }
    }

    public IAiBudgetReservation ReserveBudget(int estimatedTokens, out string? warningMessage)
    {
        warningMessage = null;
        var safeEstimate = Math.Max(1, estimatedTokens);
        var opts = _options.CurrentValue;
        var budget = EffectiveBudgetLocked(opts);
        var estimatedCostUsd = EstimateConservativeReservationCost(safeEstimate, opts);

        if (budget.HardStopOnBudgetExceeded && (!_store.IsHealthy || !_hydrated))
        {
            throw new LlmCallException("Budget", LlmFailureKind.BudgetExceeded,
                !_hydrated
                    ? "AI usage persistence has not finished hydrating yet."
                    : "AI usage persistence is unavailable while hard budget enforcement is active.");
        }

        lock (_sync)
        {
            RolloverWindowsIfNeeded();
            EvaluateBudgetLocked(budget, safeEstimate, estimatedCostUsd, out warningMessage);

            _reservedDailyTokens += safeEstimate;
            _reservedMonthlyTokens += safeEstimate;
            _reservedDailyCostUsd += estimatedCostUsd;
            _reservedMonthlyCostUsd += estimatedCostUsd;
        }

        return new Reservation(this, safeEstimate, estimatedCostUsd);
    }

    public void CheckBudgetOrThrow(out string? warningMessage)
    {
        warningMessage = null;
        var budget = EffectiveBudgetLocked(_options.CurrentValue);
        if (budget.HardStopOnBudgetExceeded && (!_store.IsHealthy || !_hydrated))
        {
            throw new LlmCallException("Budget", LlmFailureKind.BudgetExceeded,
                !_hydrated
                    ? "AI usage persistence has not finished hydrating yet."
                    : "AI usage persistence is unavailable while hard budget enforcement is active.");
        }

        lock (_sync)
        {
            RolloverWindowsIfNeeded();
            EvaluateBudgetLocked(budget, 0, 0m, out warningMessage);
        }
    }

    private AiBudgetOptions EffectiveBudgetLocked(AiOptions opts)
    {
        var b = opts.Budget;
        return new AiBudgetOptions
        {
            DailyTokenBudget = _runtimeDailyTokenBudget ?? b.DailyTokenBudget,
            MonthlyTokenBudget = _runtimeMonthlyTokenBudget ?? b.MonthlyTokenBudget,
            DailySpendLimitUsd = _runtimeDailySpendLimitUsd ?? b.DailySpendLimitUsd,
            MonthlySpendLimitUsd = _runtimeMonthlySpendLimitUsd ?? b.MonthlySpendLimitUsd,
            WarningThresholdPercent = _runtimeWarningThresholdPercent ?? b.WarningThresholdPercent,
            HardStopOnBudgetExceeded = _runtimeHardStopOnBudgetExceeded ?? b.HardStopOnBudgetExceeded
        };
    }

    public async Task EnsureHydratedAsync(CancellationToken ct = default)
    {
        if (_hydrated)
            return;

        await _hydrationLock.WaitAsync(ct);
        try
        {
            if (_hydrated)
                return;

            if (_store is InMemoryAiUsageStore)
            {
                _hydrated = true;
                return;
            }

            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var month = DateTime.UtcNow.ToString("yyyy-MM");
            var totals = await _store.LoadCurrentPeriodTotalsAsync(today, month, ct);

            lock (_sync)
            {
                if (_hydrated)
                    return;

                if (totals is not null)
                {
                    _currentDay = totals.UtcDay;
                    _currentMonth = totals.UtcMonth;
                    _dailyTokens = totals.DailyTokens;
                    _monthlyTokens = totals.MonthlyTokens;
                    _dailyCostUsd = totals.DailyCostUsd;
                    _monthlyCostUsd = totals.MonthlyCostUsd;
                    _dailyCostAvailable = totals.DailyCostAllKnown;
                    _monthlyCostAvailable = totals.MonthlyCostAllKnown;
                    _geminiReq = totals.GeminiRequests;
                    _geminiIn = totals.GeminiInputTokens;
                    _geminiOut = totals.GeminiOutputTokens;
                    _groqReq = totals.GroqRequests;
                    _groqIn = totals.GroqInputTokens;
                    _groqOut = totals.GroqOutputTokens;
                    _fallbacks = totals.TotalFallbacks;
                    foreach (var kv in totals.AccountTokens)
                        _perAccountTokens.AddOrUpdate(kv.Key, kv.Value, (_, cur) => Math.Max(cur, kv.Value));
                }

                _hydrated = true;
            }
        }
        finally
        {
            _hydrationLock.Release();
        }
    }

    private void EvaluateBudgetLocked(AiBudgetOptions budget, int additionalTokens, decimal additionalCostUsd, out string? warningMessage)
    {
        warningMessage = null;
        long projectedDaily = _dailyTokens + _reservedDailyTokens + additionalTokens;
        long projectedMonthly = _monthlyTokens + _reservedMonthlyTokens + additionalTokens;
        decimal projectedDailyCost = _dailyCostUsd + _reservedDailyCostUsd + additionalCostUsd;
        decimal projectedMonthlyCost = _monthlyCostUsd + _reservedMonthlyCostUsd + additionalCostUsd;

        if (budget.DailyTokenBudget > 0)
        {
            if (projectedDaily > budget.DailyTokenBudget && budget.HardStopOnBudgetExceeded)
                throw new LlmCallException("Budget", LlmFailureKind.BudgetExceeded, "Daily AI token budget has been reached.");

            if (projectedDaily * 100 >= budget.DailyTokenBudget * Math.Clamp(budget.WarningThresholdPercent, 1, 100))
                warningMessage = "Daily AI token usage has reached the warning threshold.";
        }

        if (budget.MonthlyTokenBudget > 0)
        {
            if (projectedMonthly > budget.MonthlyTokenBudget && budget.HardStopOnBudgetExceeded)
                throw new LlmCallException("Budget", LlmFailureKind.BudgetExceeded, "Monthly AI token budget has been reached.");

            if (projectedMonthly * 100 >= budget.MonthlyTokenBudget * Math.Clamp(budget.WarningThresholdPercent, 1, 100))
                warningMessage ??= "Monthly AI token usage has reached the warning threshold.";
        }

        if (budget.DailySpendLimitUsd is decimal dailyLimit && _dailyCostAvailable && projectedDailyCost > dailyLimit)
        {
            if (budget.HardStopOnBudgetExceeded)
                throw new LlmCallException("Budget", LlmFailureKind.BudgetExceeded, "Daily AI spending limit has been reached.");
            warningMessage ??= "Daily AI spending limit reached.";
        }

        if (budget.MonthlySpendLimitUsd is decimal monthlyLimit && _monthlyCostAvailable && projectedMonthlyCost > monthlyLimit)
        {
            if (budget.HardStopOnBudgetExceeded)
                throw new LlmCallException("Budget", LlmFailureKind.BudgetExceeded, "Monthly AI spending limit has been reached.");
            warningMessage ??= "Monthly AI spending limit reached.";
        }
    }

    internal void ReleaseReservation(int reservedTokens, decimal reservedCostUsd)
    {
        lock (_sync)
        {
            _reservedDailyTokens = Math.Max(0, _reservedDailyTokens - reservedTokens);
            _reservedMonthlyTokens = Math.Max(0, _reservedMonthlyTokens - reservedTokens);
            _reservedDailyCostUsd = Math.Max(0m, _reservedDailyCostUsd - reservedCostUsd);
            _reservedMonthlyCostUsd = Math.Max(0m, _reservedMonthlyCostUsd - reservedCostUsd);
        }
    }

    public async Task RecordSuccessAsync(string providerName, int inputTokens, int outputTokens, bool fallbackUsed, string? accountKey = null, CancellationToken ct = default)
    {
        await EnsureHydratedAsync(ct);
        var opts = _options.CurrentValue;
        var safeIn = Math.Max(0, inputTokens);
        var safeOut = Math.Max(0, outputTokens);
        var total = (long)safeIn + safeOut;

        var cost = ComputeCost(providerName, safeIn, safeOut, opts);

        lock (_sync)
        {
            RolloverWindowsIfNeeded();

            if (providerName.Equals("Gemini", StringComparison.OrdinalIgnoreCase))
            {
                _geminiReq++;
                _geminiIn += safeIn;
                _geminiOut += safeOut;
            }
            else if (providerName.Equals("Groq", StringComparison.OrdinalIgnoreCase))
            {
                _groqReq++;
                _groqIn += safeIn;
                _groqOut += safeOut;
            }

            if (fallbackUsed) _fallbacks++;

            _dailyTokens += total;
            _monthlyTokens += total;

            if (cost.HasValue)
            {
                _dailyCostUsd += cost.Value;
                _monthlyCostUsd += cost.Value;
            }
            else if (total > 0)
            {
                _dailyCostAvailable = false;
                _monthlyCostAvailable = false;
            }
        }

        var normalizedKey = string.IsNullOrWhiteSpace(accountKey) ? "anonymous" : accountKey.Trim();
        if (total > 0)
        {
            _perAccountTokens.AddOrUpdate(normalizedKey, total, (_, prev) => prev + total);
            var persisted = await _store.TryPersistDeltaAsync(providerName, safeIn, safeOut, cost, fallbackUsed, normalizedKey, ct);
            if (!persisted)
                throw new LlmCallException("Budget", LlmFailureKind.BudgetExceeded,
                    "AI usage could not be persisted. The request result is withheld to prevent budget bypass.");
        }
    }

    public void RecordFailure(string providerName)
    {
        lock (_sync)
        {
            RolloverWindowsIfNeeded();
            if (providerName.Equals("Gemini", StringComparison.OrdinalIgnoreCase))
                _geminiFail++;
            else if (providerName.Equals("Groq", StringComparison.OrdinalIgnoreCase))
                _groqFail++;
        }
    }

    public void RecordRateLimitEvent(string? accountKey = null)
    {
        Interlocked.Increment(ref _rateLimitEvents);
        _logger.LogWarning("AI rate limit triggered for key={AccountKey}.", accountKey ?? "unknown");
    }

    public AiUsageSnapshot GetSnapshot()
    {
        var opts = _options.CurrentValue;
        lock (_sync)
        {
            RolloverWindowsIfNeeded();
            var budget = EffectiveBudgetLocked(opts);

            var gCost = ComputeCost("Gemini", _geminiIn, _geminiOut, opts);
            var xCost = ComputeCost("Groq", _groqIn, _groqOut, opts);

            bool warn = false;
            bool stopped = false;
            string? msg = null;

            if (!_hydrated && _store is not InMemoryAiUsageStore)
            {
                if (budget.HardStopOnBudgetExceeded)
                {
                    stopped = true;
                    msg = "AI usage persistence has not finished hydrating yet.";
                }
                else
                {
                    warn = true;
                    msg = "AI usage persistence has not finished hydrating yet.";
                }
            }
            else if (budget.HardStopOnBudgetExceeded && !_store.IsHealthy)
            {
                stopped = true;
                msg = "SQL AI usage store is unavailable while hard budget stop is enabled.";
            }

            if (!stopped && budget.DailyTokenBudget > 0)
            {
                if (_dailyTokens >= budget.DailyTokenBudget && budget.HardStopOnBudgetExceeded)
                {
                    stopped = true;
                    msg = "Daily token budget exceeded.";
                }
                else if (_dailyTokens * 100 >= budget.DailyTokenBudget * Math.Clamp(budget.WarningThresholdPercent, 1, 100))
                {
                    warn = true;
                    msg = "Daily token usage above warning threshold.";
                }
            }

            if (!stopped && budget.MonthlyTokenBudget > 0 && _monthlyTokens >= budget.MonthlyTokenBudget && budget.HardStopOnBudgetExceeded)
            {
                stopped = true;
                msg = "Monthly token budget exceeded.";
            }

            if (!stopped && budget.DailySpendLimitUsd is decimal dLim && _dailyCostAvailable && _dailyCostUsd >= dLim && budget.HardStopOnBudgetExceeded)
            {
                stopped = true;
                msg = "Daily USD spending limit exceeded.";
            }

            if (!stopped && budget.MonthlySpendLimitUsd is decimal mLim && _monthlyCostAvailable && _monthlyCostUsd >= mLim && budget.HardStopOnBudgetExceeded)
            {
                stopped = true;
                msg = "Monthly USD spending limit exceeded.";
            }

            var topAccounts = _perAccountTokens
                .OrderByDescending(kv => kv.Value)
                .Take(20)
                .ToDictionary(kv => kv.Key, kv => kv.Value);

            return new AiUsageSnapshot(
                _currentDay,
                _currentMonth,
                new AiProviderUsageSummary(_geminiReq, _geminiIn, _geminiOut, _geminiFail, gCost, gCost.HasValue),
                new AiProviderUsageSummary(_groqReq, _groqIn, _groqOut, _groqFail, xCost, xCost.HasValue),
                Interlocked.Read(ref _fallbacks),
                Interlocked.Read(ref _rateLimitEvents),
                _dailyTokens,
                _monthlyTokens,
                _dailyCostAvailable ? Math.Round(_dailyCostUsd, 6) : null,
                _monthlyCostAvailable ? Math.Round(_monthlyCostUsd, 6) : null,
                warn,
                stopped,
                msg,
                _store.Mode,
                _store.IsHealthy,
                topAccounts,
                new AiBudgetConfigurationSummary(
                    budget.DailyTokenBudget,
                    budget.MonthlyTokenBudget,
                    budget.DailySpendLimitUsd,
                    budget.MonthlySpendLimitUsd,
                    budget.WarningThresholdPercent,
                    budget.HardStopOnBudgetExceeded));
        }
    }

    private void RolloverWindowsIfNeeded()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (today != _currentDay)
        {
            _currentDay = today;
            _dailyTokens = 0;
            _reservedDailyTokens = 0;
            _dailyCostUsd = 0;
            _reservedDailyCostUsd = 0;
            _dailyCostAvailable = true;
        }

        var month = DateTime.UtcNow.ToString("yyyy-MM");
        if (!string.Equals(month, _currentMonth, StringComparison.Ordinal))
        {
            _currentMonth = month;
            _monthlyTokens = 0;
            _reservedMonthlyTokens = 0;
            _monthlyCostUsd = 0;
            _reservedMonthlyCostUsd = 0;
            _monthlyCostAvailable = true;
            _perAccountTokens.Clear();
        }
    }

    private static decimal EstimateConservativeReservationCost(int estimatedTotalTokens, AiOptions opts)
    {
        decimal maxRatePer1M = 0m;
        if (opts.Gemini.OutputCostPer1MTokensUsd is decimal gOut) maxRatePer1M = Math.Max(maxRatePer1M, gOut);
        if (opts.Groq.OutputCostPer1MTokensUsd is decimal xOut) maxRatePer1M = Math.Max(maxRatePer1M, xOut);
        if (maxRatePer1M <= 0m) return 0m;
        return (estimatedTotalTokens / 1_000_000m) * maxRatePer1M;
    }

    private static decimal? ComputeCost(string providerName, long inputTokens, long outputTokens, AiOptions opts)
    {
        decimal? inRate;
        decimal? outRate;
        if (providerName.Equals("Gemini", StringComparison.OrdinalIgnoreCase))
        {
            inRate = opts.Gemini.InputCostPer1MTokensUsd;
            outRate = opts.Gemini.OutputCostPer1MTokensUsd;
        }
        else if (providerName.Equals("Groq", StringComparison.OrdinalIgnoreCase))
        {
            inRate = opts.Groq.InputCostPer1MTokensUsd;
            outRate = opts.Groq.OutputCostPer1MTokensUsd;
        }
        else
        {
            return null;
        }

        if (!inRate.HasValue || !outRate.HasValue)
            return null;

        return (inputTokens / 1_000_000m) * inRate.Value + (outputTokens / 1_000_000m) * outRate.Value;
    }

    private sealed class Reservation(AiUsageTracker tracker, int reservedTokens, decimal reservedCostUsd) : IAiBudgetReservation
    {
        private int _completed;

        public async Task CommitAsync(string providerName, int inputTokens, int outputTokens, bool fallbackUsed, string? accountKey, CancellationToken ct = default)
        {
            if (Interlocked.Exchange(ref _completed, 1) != 0) return;
            tracker.ReleaseReservation(reservedTokens, reservedCostUsd);
            await tracker.RecordSuccessAsync(providerName, inputTokens, outputTokens, fallbackUsed, accountKey, ct);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _completed, 1) != 0) return;
            tracker.ReleaseReservation(reservedTokens, reservedCostUsd);
        }
    }
}
