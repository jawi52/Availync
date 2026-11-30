using System.Collections.Concurrent;

namespace Availync.Api.Services;

public interface IMessageRateLimiter
{
    bool TryAcquire(int userId);
}

public sealed class SlidingWindowMessageRateLimiter : IMessageRateLimiter
{
    private readonly ConcurrentDictionary<int, Queue<DateTime>> _windows = new();
    private readonly int _maxMessages;
    private readonly TimeSpan _window;

    public SlidingWindowMessageRateLimiter(IConfiguration configuration)
    {
        _maxMessages = configuration.GetValue("Messaging:RateLimitMaxMessages", 25);
        int windowSeconds = configuration.GetValue("Messaging:RateLimitWindowSeconds", 30);
        _window = TimeSpan.FromSeconds(Math.Max(5, windowSeconds));
    }

    public bool TryAcquire(int userId)
    {
        var now = DateTime.UtcNow;
        var queue = _windows.GetOrAdd(userId, _ => new Queue<DateTime>());

        lock (queue)
        {
            while (queue.Count > 0 && now - queue.Peek() > _window)
            {
                queue.Dequeue();
            }

            if (queue.Count >= _maxMessages)
            {
                return false;
            }

            queue.Enqueue(now);
            return true;
        }
    }
}
