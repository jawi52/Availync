using System.Collections.Concurrent;

namespace Availync.Api.Auth;

public sealed class ConfirmationCooldown
{
    private readonly ConcurrentDictionary<string, DateTimeOffset>
        _nextAllowed = new(StringComparer.OrdinalIgnoreCase);

    public bool TryAcquire(
        string normalizedEmail,
        DateTimeOffset now)
    {
        while (true)
        {
            if (!_nextAllowed.TryGetValue(
                normalizedEmail,
                out var next))
            {
                return _nextAllowed.TryAdd(
                    normalizedEmail,
                    now.AddSeconds(60));
            }

            if (next > now)
                return false;

            if (_nextAllowed.TryUpdate(
                normalizedEmail,
                now.AddSeconds(60),
                next))
            {
                return true;
            }
        }
    }
}
