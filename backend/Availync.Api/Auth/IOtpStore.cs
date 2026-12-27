using Availync.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using System.Security.Cryptography;

namespace Availync.Api.Auth;

public interface IOtpStore
{
    Task<OtpIssueOutcome> IssueAsync(int userId, string email, OtpPurpose purpose, CancellationToken ct = default);
    Task<OtpVerifyOutcome> VerifyAndConsumeAsync(int expectedUserId, string email, OtpPurpose purpose, string? candidateCode, CancellationToken ct = default);
}

public sealed class InMemoryOtpStore : IOtpStore
{
    private readonly OtpService _service;

    public InMemoryOtpStore(OtpService service) => _service = service;

    public Task<OtpIssueOutcome> IssueAsync(int userId, string email, OtpPurpose purpose, CancellationToken ct = default)
        => Task.FromResult(_service.Issue(userId, email, purpose));

    public Task<OtpVerifyOutcome> VerifyAndConsumeAsync(int expectedUserId, string email, OtpPurpose purpose, string? candidateCode, CancellationToken ct = default)
        => Task.FromResult(_service.VerifyAndConsume(expectedUserId, email, purpose, candidateCode));
}

public sealed class SqlOtpStore : IOtpStore
{
    private readonly ISqlConnectionFactory _connectionFactory;
    private readonly byte[] _pepper;
    private readonly int _expiryMinutes;
    private readonly int _maxAttempts;
    private readonly int _cooldownSeconds;

    public SqlOtpStore(IConfiguration configuration, ISqlConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
        _expiryMinutes = Math.Clamp(configuration.GetValue("Otp:ExpiryMinutes", 5), 2, 15);
        _maxAttempts = Math.Clamp(configuration.GetValue("Otp:MaxVerificationAttempts", 5), 3, 10);
        _cooldownSeconds = Math.Clamp(configuration.GetValue("Otp:ResendCooldownSeconds", 60), 15, 300);

        var pepper = configuration["Otp:Pepper"];
        if (string.IsNullOrWhiteSpace(pepper))
            throw new InvalidOperationException("Otp:Pepper is required when Otp:StoreMode=SqlServer.");
        _pepper = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(pepper));
    }

    public async Task<OtpIssueOutcome> IssueAsync(int userId, string email, OtpPurpose purpose, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);
        var normalizedEmail = email.Trim().ToLowerInvariant();
        var now = DateTimeOffset.UtcNow;

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);

        var existing = await conn.QuerySingleOrDefaultAsync<OtpRow>(new CommandDefinition("""
            SELECT TOP (1) otp_id AS OtpId, user_id AS UserId, normalized_email AS NormalizedEmail,
                   purpose AS PurposeText, salt_base64 AS SaltBase64, hash_base64 AS HashBase64,
                   failed_attempts AS FailedAttempts, is_consumed AS IsConsumed,
                   issued_at_utc AS IssuedAtUtc, expires_at_utc AS ExpiresAtUtc
            FROM dbo.AuthOtpCodes WITH (UPDLOCK, HOLDLOCK)
            WHERE normalized_email=@Email AND purpose=@Purpose AND is_consumed=0
            ORDER BY issued_at_utc DESC;
            """, new { Email = normalizedEmail, Purpose = purpose.ToString() }, tx, cancellationToken: ct));

        if (existing is not null && ToUtcOffset(existing.ExpiresAtUtc) > now)
        {
            var elapsed = (now - ToUtcOffset(existing.IssuedAtUtc)).TotalSeconds;
            if (elapsed < _cooldownSeconds)
            {
                await tx.CommitAsync(ct);
                return new OtpIssueOutcome(false, null, _expiryMinutes,
                    Math.Max(1, (int)Math.Ceiling(_cooldownSeconds - elapsed)));
            }
        }

        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = ComputeHash(userId, normalizedEmail, purpose, salt, code);

        await conn.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.AuthOtpCodes
            SET is_consumed=1
            WHERE normalized_email=@Email AND purpose=@Purpose AND is_consumed=0;

            INSERT INTO dbo.AuthOtpCodes
                (user_id, normalized_email, purpose, salt_base64, hash_base64, failed_attempts,
                 is_consumed, issued_at_utc, expires_at_utc)
            VALUES
                (@UserId, @Email, @Purpose, @Salt, @Hash, 0, 0, @IssuedAt, @ExpiresAt);
            """, new
            {
                UserId = userId,
                Email = normalizedEmail,
                Purpose = purpose.ToString(),
                Salt = Convert.ToBase64String(salt),
                Hash = Convert.ToBase64String(hash),
                IssuedAt = now.UtcDateTime,
                ExpiresAt = now.AddMinutes(_expiryMinutes).UtcDateTime
            }, tx, cancellationToken: ct));

        await tx.CommitAsync(ct);
        return new OtpIssueOutcome(true, code, _expiryMinutes);
    }

    public async Task<OtpVerifyOutcome> VerifyAndConsumeAsync(int expectedUserId, string email, OtpPurpose purpose, string? candidateCode, CancellationToken ct = default)
    {
        var cleanCode = (candidateCode ?? string.Empty).Trim();
        if (cleanCode.Length != 6 || !cleanCode.All(char.IsDigit))
            return new OtpVerifyOutcome(false, "invalid_otp_format", "Enter the 6-digit verification code.");

        var normalizedEmail = email.Trim().ToLowerInvariant();
        var now = DateTimeOffset.UtcNow;

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);

        var record = await conn.QuerySingleOrDefaultAsync<OtpRow>(new CommandDefinition("""
            SELECT TOP (1) otp_id AS OtpId, user_id AS UserId, normalized_email AS NormalizedEmail,
                   purpose AS PurposeText, salt_base64 AS SaltBase64, hash_base64 AS HashBase64,
                   failed_attempts AS FailedAttempts, is_consumed AS IsConsumed,
                   issued_at_utc AS IssuedAtUtc, expires_at_utc AS ExpiresAtUtc
            FROM dbo.AuthOtpCodes WITH (UPDLOCK, HOLDLOCK)
            WHERE normalized_email=@Email AND purpose=@Purpose AND is_consumed=0
            ORDER BY issued_at_utc DESC;
            """, new { Email = normalizedEmail, Purpose = purpose.ToString() }, tx, cancellationToken: ct));

        if (record is null)
        {
            await tx.CommitAsync(ct);
            return new OtpVerifyOutcome(false, "otp_invalid_or_expired", "Verification code is invalid or expired.");
        }

        if (ToUtcOffset(record.ExpiresAtUtc) <= now)
        {
            await conn.ExecuteAsync(new CommandDefinition("UPDATE dbo.AuthOtpCodes SET is_consumed=1 WHERE otp_id=@OtpId;",
                new { record.OtpId }, tx, cancellationToken: ct));
            await tx.CommitAsync(ct);
            return new OtpVerifyOutcome(false, "otp_expired", "Verification code has expired. Please request a new code.");
        }

        if (record.FailedAttempts >= _maxAttempts)
        {
            await conn.ExecuteAsync(new CommandDefinition("UPDATE dbo.AuthOtpCodes SET is_consumed=1 WHERE otp_id=@OtpId;",
                new { record.OtpId }, tx, cancellationToken: ct));
            await tx.CommitAsync(ct);
            return new OtpVerifyOutcome(false, "otp_attempts_exceeded", "Too many incorrect verification attempts. Request a new code.");
        }

        if (record.UserId != expectedUserId)
        {
            await tx.CommitAsync(ct);
            return new OtpVerifyOutcome(false, "otp_invalid_or_expired", "Verification code is invalid or expired.");
        }

        var salt = Convert.FromBase64String(record.SaltBase64);
        var candidateHash = ComputeHash(expectedUserId, normalizedEmail, purpose, salt, cleanCode);
        var storedHash = Convert.FromBase64String(record.HashBase64);

        if (!CryptographicOperations.FixedTimeEquals(storedHash, candidateHash))
        {
            var failed = record.FailedAttempts + 1;
            await conn.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.AuthOtpCodes
                SET failed_attempts=@Failed, is_consumed=CASE WHEN @Failed >= @MaxAttempts THEN 1 ELSE is_consumed END
                WHERE otp_id=@OtpId;
                """, new { Failed = failed, MaxAttempts = _maxAttempts, record.OtpId }, tx, cancellationToken: ct));
            await tx.CommitAsync(ct);
            return failed >= _maxAttempts
                ? new OtpVerifyOutcome(false, "otp_attempts_exceeded", "Too many incorrect verification attempts. Request a new code.")
                : new OtpVerifyOutcome(false, "otp_incorrect", "Incorrect verification code.");
        }

        await conn.ExecuteAsync(new CommandDefinition("UPDATE dbo.AuthOtpCodes SET is_consumed=1 WHERE otp_id=@OtpId;",
            new { record.OtpId }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return new OtpVerifyOutcome(true);
    }

    public async Task<int> PurgeExpiredAndConsumedAsync(CancellationToken ct = default)
    {
        const int batchSize = 500;
        const int maxBatches = 20;
        int totalDeleted = 0;

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);

        for (int batch = 0; batch < maxBatches; batch++)
        {
            int deleted = await conn.ExecuteAsync(new CommandDefinition("""
                DELETE TOP (@BatchSize)
                FROM dbo.AuthOtpCodes
                WHERE is_consumed = 1 OR expires_at_utc < SYSUTCDATETIME();
                """, new { BatchSize = batchSize }, cancellationToken: ct));
            totalDeleted += deleted;
            if (deleted < batchSize)
                break;
        }

        return totalDeleted;
    }

    private byte[] ComputeHash(int userId, string normalizedEmail, OtpPurpose purpose, byte[] salt, string code)
    {
        var payload = System.Text.Encoding.UTF8.GetBytes($"{(int)purpose}|{userId}|{normalizedEmail}|{code}");
        var combined = new byte[salt.Length + payload.Length];
        salt.CopyTo(combined, 0);
        payload.CopyTo(combined, salt.Length);
        return HMACSHA256.HashData(_pepper, combined);
    }

    private static DateTimeOffset ToUtcOffset(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private sealed class OtpRow
    {
        public long OtpId { get; init; }
        public int UserId { get; init; }
        public string NormalizedEmail { get; init; } = "";
        public string PurposeText { get; init; } = "";
        public string SaltBase64 { get; init; } = "";
        public string HashBase64 { get; init; } = "";
        public int FailedAttempts { get; init; }
        public bool IsConsumed { get; init; }
        public DateTime IssuedAtUtc { get; init; }
        public DateTime ExpiresAtUtc { get; init; }
    }
}

public sealed class OtpCleanupHostedService(
    SqlOtpStore sqlOtpStore,
    ILogger<OtpCleanupHostedService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            await RunCleanupPassAsync(stoppingToken);

            using var timer = new PeriodicTimer(Interval);
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await RunCleanupPassAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task RunCleanupPassAsync(CancellationToken ct)
    {
        try
        {
            int removed = await sqlOtpStore.PurgeExpiredAndConsumedAsync(ct);
            if (removed > 0)
                logger.LogInformation("Purged {Count} expired or consumed OTP records.", removed);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Periodic OTP cleanup pass failed.");
        }
    }
}

// Defines in-memory and SQL Server OTP persistence plus periodic cleanup of expired and consumed records.
