using Availync.Data;
using Dapper;

namespace Availync.Api.AI;

public sealed record AiRuntimeSettings(
    string PreferredProvider,
    bool AutoFallbackEnabled,
    long DailyTokenBudget,
    long MonthlyTokenBudget,
    decimal? DailySpendLimitUsd,
    decimal? MonthlySpendLimitUsd,
    int WarningThresholdPercent,
    bool HardStopOnBudgetExceeded);

public interface IAiRuntimeSettingsStore
{
    Task<AiRuntimeSettings?> LoadAsync(CancellationToken ct = default);
    Task SaveAsync(AiRuntimeSettings settings, int updatedByUserId, CancellationToken ct = default);
}

public sealed class SqlAiRuntimeSettingsStore(
    ISqlConnectionFactory connectionFactory,
    IHostEnvironment environment,
    ILogger<SqlAiRuntimeSettingsStore> logger) : IAiRuntimeSettingsStore
{
    public async Task<AiRuntimeSettings?> LoadAsync(CancellationToken ct = default)
    {
        try
        {
            await using var conn = connectionFactory.Create();
            await conn.OpenAsync(ct);
            var tableExists = await conn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT CASE WHEN OBJECT_ID(N'dbo.AdminAiRuntimeSettings', N'U') IS NULL THEN 0 ELSE 1 END;", cancellationToken: ct));
            if (tableExists == 0)
            {
                if (environment.IsProduction())
                    throw new InvalidOperationException("Durable AI runtime settings table is missing. Apply db/schema/013_admin_ai_runtime_settings.sql.");
                logger.LogInformation("AdminAiRuntimeSettings table is not applied in the local environment; using application defaults.");
                return null;
            }

            var row = await conn.QuerySingleOrDefaultAsync<SettingsRow>(new CommandDefinition("""
                SELECT TOP (1)
                    preferred_provider AS PreferredProvider,
                    auto_fallback_enabled AS AutoFallbackEnabled,
                    daily_token_budget AS DailyTokenBudget,
                    monthly_token_budget AS MonthlyTokenBudget,
                    daily_spend_limit_usd AS DailySpendLimitUsd,
                    monthly_spend_limit_usd AS MonthlySpendLimitUsd,
                    warning_threshold_percent AS WarningThresholdPercent,
                    hard_stop_on_budget_exceeded AS HardStopOnBudgetExceeded
                FROM dbo.AdminAiRuntimeSettings
                WHERE settings_id = 1;
                """, cancellationToken: ct));
            return row is null ? null : row.ToSettings();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Could not load durable AI runtime settings.");
            throw;
        }
    }

    public async Task SaveAsync(AiRuntimeSettings settings, int updatedByUserId, CancellationToken ct = default)
    {
        Validate(settings);
        await using var conn = connectionFactory.Create();
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        var affected = await conn.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.AdminAiRuntimeSettings
            SET preferred_provider=@PreferredProvider,
                auto_fallback_enabled=@AutoFallbackEnabled,
                daily_token_budget=@DailyTokenBudget,
                monthly_token_budget=@MonthlyTokenBudget,
                daily_spend_limit_usd=@DailySpendLimitUsd,
                monthly_spend_limit_usd=@MonthlySpendLimitUsd,
                warning_threshold_percent=@WarningThresholdPercent,
                hard_stop_on_budget_exceeded=@HardStopOnBudgetExceeded,
                updated_at_utc=SYSUTCDATETIME(),
                updated_by_user_id=@UpdatedByUserId
            WHERE settings_id=1;

            IF @@ROWCOUNT = 0
            BEGIN
                INSERT INTO dbo.AdminAiRuntimeSettings
                    (settings_id, preferred_provider, auto_fallback_enabled, daily_token_budget,
                     monthly_token_budget, daily_spend_limit_usd, monthly_spend_limit_usd,
                     warning_threshold_percent, hard_stop_on_budget_exceeded, updated_by_user_id)
                VALUES
                    (1, @PreferredProvider, @AutoFallbackEnabled, @DailyTokenBudget,
                     @MonthlyTokenBudget, @DailySpendLimitUsd, @MonthlySpendLimitUsd,
                     @WarningThresholdPercent, @HardStopOnBudgetExceeded, @UpdatedByUserId);
            END;
            """, new
            {
                settings.PreferredProvider,
                settings.AutoFallbackEnabled,
                settings.DailyTokenBudget,
                settings.MonthlyTokenBudget,
                settings.DailySpendLimitUsd,
                settings.MonthlySpendLimitUsd,
                settings.WarningThresholdPercent,
                settings.HardStopOnBudgetExceeded,
                UpdatedByUserId = updatedByUserId
            }, tx, cancellationToken: ct));

        await tx.CommitAsync(ct);
        if (affected == 0)
            throw new InvalidOperationException("Durable AI runtime settings were not updated.");
    }

    public static void Validate(AiRuntimeSettings settings)
    {
        if (settings.PreferredProvider is not ("Gemini" or "Groq"))
            throw new ArgumentException("Preferred provider must be Gemini or Groq.");
        if (settings.DailyTokenBudget < 0 || settings.MonthlyTokenBudget < 0)
            throw new ArgumentException("Token budgets cannot be negative.");
        if (settings.DailySpendLimitUsd is < 0 || settings.MonthlySpendLimitUsd is < 0)
            throw new ArgumentException("Spend limits cannot be negative.");
        if (settings.WarningThresholdPercent is < 1 or > 100)
            throw new ArgumentException("Warning threshold must be between 1 and 100.");
    }

    private sealed class SettingsRow
    {
        public string PreferredProvider { get; init; } = "Gemini";
        public bool AutoFallbackEnabled { get; init; } = true;
        public long DailyTokenBudget { get; init; }
        public long MonthlyTokenBudget { get; init; }
        public decimal? DailySpendLimitUsd { get; init; }
        public decimal? MonthlySpendLimitUsd { get; init; }
        public int WarningThresholdPercent { get; init; } = 80;
        public bool HardStopOnBudgetExceeded { get; init; } = true;
        public AiRuntimeSettings ToSettings() => new(PreferredProvider, AutoFallbackEnabled, DailyTokenBudget,
            MonthlyTokenBudget, DailySpendLimitUsd, MonthlySpendLimitUsd, WarningThresholdPercent, HardStopOnBudgetExceeded);
    }
}

public sealed class AiRuntimeSettingsHostedService(
    IAiRuntimeSettingsStore store,
    LlmProviderResolver resolver,
    IAiUsageTracker usageTracker,
    ILogger<AiRuntimeSettingsHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        AiRuntimeSettings? settings;
        try
        {
            settings = await store.LoadAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogCritical(ex, "AI runtime settings could not be loaded; refusing to start.");
            throw;
        }

        if (settings is null)
        {
            logger.LogInformation("No persisted AI runtime settings found; using validated application defaults.");
            return;
        }

        SqlAiRuntimeSettingsStore.Validate(settings);
        resolver.SetRuntimeRouting(settings.PreferredProvider, settings.AutoFallbackEnabled);
        usageTracker.UpdateRuntimeBudget(
            settings.DailyTokenBudget,
            settings.MonthlyTokenBudget,
            settings.DailySpendLimitUsd,
            settings.MonthlySpendLimitUsd,
            settings.WarningThresholdPercent,
            settings.HardStopOnBudgetExceeded);
        logger.LogInformation("Loaded persisted AI runtime settings.");
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
