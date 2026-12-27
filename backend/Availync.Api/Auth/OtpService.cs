using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace Availync.Api.Auth;

public enum OtpPurpose
{
    EmailVerification,
    PasswordlessLogin,
    PasswordReset,
    EmailChange,
    EmailChangeReauth
}

public sealed record OtpIssueOutcome(
    bool Issued,
    string? Code,
    int ExpiryMinutes,
    int CooldownRemainingSeconds = 0);

public sealed record OtpVerifyOutcome(
    bool Succeeded,
    string? ErrorCode = null,
    string? Message = null);

public sealed class OtpOptions
{
    public const string SectionName = "Otp";
    public int CodeDigits { get; set; } = 6;
    public int ExpiryMinutes { get; set; } = 5;
    public int MaxVerificationAttempts { get; set; } = 5;
    public int ResendCooldownSeconds { get; set; } = 60;
    public string? Pepper { get; set; }
}

/// <summary>
/// Thread-safe, cryptographically secure, hashed, single-use OTP manager bound strictly to (userId, email, purpose).
/// Never stores or logs plaintext OTP values. Prevents replay, brute force, and concurrent double-verification races.
/// </summary>
public sealed class OtpService
{
    private sealed class OtpRecord
    {
        public required int UserId { get; init; }
        public required string NormalizedEmail { get; init; }
        public required OtpPurpose Purpose { get; init; }
        public required byte[] Salt { get; init; }
        public required byte[] Hash { get; init; }
        public required DateTimeOffset IssuedAtUtc { get; init; }
        public required DateTimeOffset ExpiresAtUtc { get; init; }
        public int FailedAttempts { get; set; }
        public bool Consumed { get; set; }
        public object Sync { get; } = new();
    }

    private readonly ConcurrentDictionary<string, OtpRecord> _records = new(StringComparer.Ordinal);
    private readonly byte[] _pepperBytes;
    private readonly int _expiryMinutes;
    private readonly int _maxAttempts;
    private readonly int _cooldownSeconds;
    private readonly Func<DateTimeOffset> _clock;

    public OtpService(IConfiguration configuration, Func<DateTimeOffset>? clock)
        : this(configuration, null, clock)
    {
    }

    public OtpService(IConfiguration configuration, IHostEnvironment? environment = null, Func<DateTimeOffset>? clock = null)
    {
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _expiryMinutes = Math.Clamp(configuration.GetValue("Otp:ExpiryMinutes", 5), 2, 15);
        _maxAttempts = Math.Clamp(configuration.GetValue("Otp:MaxVerificationAttempts", 5), 3, 10);
        _cooldownSeconds = Math.Clamp(configuration.GetValue("Otp:ResendCooldownSeconds", 60), 15, 300);

        var configuredPepper = configuration["Otp:Pepper"];
        if (!string.IsNullOrWhiteSpace(configuredPepper))
        {
            _pepperBytes = SHA256.HashData(Encoding.UTF8.GetBytes(configuredPepper));
        }
        else if (environment?.IsProduction() == true)
        {
            throw new InvalidOperationException(
                "Otp:Pepper must be configured in production, including when Sql OTP storage is enabled.");
        }
        else
        {
            _pepperBytes = RandomNumberGenerator.GetBytes(32);
        }
    }

    public int ExpiryMinutes => _expiryMinutes;

    public OtpIssueOutcome Issue(int userId, string email, OtpPurpose purpose)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);
        if (string.IsNullOrWhiteSpace(email))
            throw new ArgumentException("Email is required.", nameof(email));

        SweepExpired();

        var now = _clock();
        var normEmail = NormalizeEmail(email);
        var key = BuildKey(normEmail, purpose);

        if (_records.TryGetValue(key, out var existing))
        {
            lock (existing.Sync)
            {
                if (!existing.Consumed && existing.ExpiresAtUtc > now)
                {
                    var elapsed = (now - existing.IssuedAtUtc).TotalSeconds;
                    if (elapsed < _cooldownSeconds)
                    {
                        return new OtpIssueOutcome(
                            false,
                            null,
                            _expiryMinutes,
                            Math.Max(1, (int)Math.Ceiling(_cooldownSeconds - elapsed)));
                    }
                }
            }
        }

        var code = GenerateSixDigitCode();
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = ComputeHash(userId, normEmail, purpose, salt, code);

        var nextRecord = new OtpRecord
        {
            UserId = userId,
            NormalizedEmail = normEmail,
            Purpose = purpose,
            Salt = salt,
            Hash = hash,
            IssuedAtUtc = now,
            ExpiresAtUtc = now.AddMinutes(_expiryMinutes)
        };

        // Atomically replaces any previous active OTP for the same (email, purpose), invalidating prior codes
        _records[key] = nextRecord;
        return new OtpIssueOutcome(true, code, _expiryMinutes);
    }

    public OtpVerifyOutcome VerifyAndConsume(int expectedUserId, string email, OtpPurpose purpose, string? candidateCode)
    {
        var cleanCode = (candidateCode ?? string.Empty).Trim();
        if (cleanCode.Length != 6 || !cleanCode.All(char.IsDigit))
            return new OtpVerifyOutcome(false, "invalid_otp_format", "Enter the 6-digit verification code.");

        var now = _clock();
        var normEmail = NormalizeEmail(email);
        var key = BuildKey(normEmail, purpose);

        if (!_records.TryGetValue(key, out var record))
            return new OtpVerifyOutcome(false, "otp_invalid_or_expired", "Verification code is invalid or expired.");

        lock (record.Sync)
        {
            if (record.Consumed)
                return new OtpVerifyOutcome(false, "otp_already_used", "This verification code has already been used.");

            if (record.ExpiresAtUtc <= now)
            {
                record.Consumed = true;
                _records.TryRemove(KeyValuePair.Create(key, record));
                return new OtpVerifyOutcome(false, "otp_expired", "Verification code has expired. Please request a new code.");
            }

            if (record.FailedAttempts >= _maxAttempts)
            {
                record.Consumed = true;
                _records.TryRemove(KeyValuePair.Create(key, record));
                return new OtpVerifyOutcome(false, "otp_attempts_exceeded", "Too many incorrect verification attempts. Request a new code.");
            }

            if (record.UserId != expectedUserId || !string.Equals(record.NormalizedEmail, normEmail, StringComparison.Ordinal))
                return new OtpVerifyOutcome(false, "otp_invalid_or_expired", "Verification code is invalid or expired.");

            var candidateHash = ComputeHash(expectedUserId, normEmail, purpose, record.Salt, cleanCode);
            bool match = CryptographicOperations.FixedTimeEquals(record.Hash, candidateHash);

            if (!match)
            {
                record.FailedAttempts++;
                if (record.FailedAttempts >= _maxAttempts)
                {
                    record.Consumed = true;
                    _records.TryRemove(KeyValuePair.Create(key, record));
                    return new OtpVerifyOutcome(false, "otp_attempts_exceeded", "Too many incorrect verification attempts. Request a new code.");
                }
                return new OtpVerifyOutcome(false, "otp_incorrect", "Incorrect verification code.");
            }

            record.Consumed = true;
            _records.TryRemove(KeyValuePair.Create(key, record));
            return new OtpVerifyOutcome(true);
        }
    }

    private void SweepExpired()
    {
        var now = _clock();
        foreach (var kv in _records)
        {
            if (kv.Value.Consumed || kv.Value.ExpiresAtUtc <= now)
            {
                _records.TryRemove(KeyValuePair.Create(kv.Key, kv.Value));
            }
        }
    }

    private byte[] ComputeHash(int userId, string normEmail, OtpPurpose purpose, byte[] salt, string code)
    {
        var payload = $"{(int)purpose}|{userId}|{normEmail}|{code}";
        var payloadBytes = Encoding.UTF8.GetBytes(payload);
        var combined = new byte[salt.Length + payloadBytes.Length];
        Buffer.BlockCopy(salt, 0, combined, 0, salt.Length);
        Buffer.BlockCopy(payloadBytes, 0, combined, salt.Length, payloadBytes.Length);
        return HMACSHA256.HashData(_pepperBytes, combined);
    }

    private static string GenerateSixDigitCode() =>
        RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

    private static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();
    private static string BuildKey(string normEmail, OtpPurpose purpose) => $"{(int)purpose}:{normEmail}";
}

// Generates and verifies salted HMAC-SHA256 one-time codes scoped by user, email, and purpose.
