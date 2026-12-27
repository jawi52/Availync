using System.Threading.Channels;
using Availync.Api.Email;

namespace Availync.Api.Auth;

public sealed record BackgroundEmailWorkItem(string RecipientEmail, EmailContent Content);

public interface IBackgroundEmailQueue
{
    bool TryEnqueue(string recipientEmail, EmailContent content);
}

/// <summary>
/// Tracked in-process background queue for non-essential transactional emails
/// (welcome notices, login alerts, password-changed confirmations) so auth
/// responses return immediately without blocking on SMTP latency.
/// </summary>
public sealed class BackgroundEmailQueue : IBackgroundEmailQueue
{
    private readonly Channel<BackgroundEmailWorkItem> _channel = Channel.CreateBounded<BackgroundEmailWorkItem>(
        new BoundedChannelOptions(256)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });

    public ChannelReader<BackgroundEmailWorkItem> Reader => _channel.Reader;

    public bool TryEnqueue(string recipientEmail, EmailContent content)
    {
        if (string.IsNullOrWhiteSpace(recipientEmail))
            return false;
        return _channel.Writer.TryWrite(new BackgroundEmailWorkItem(recipientEmail.Trim(), content));
    }
}

public sealed class BackgroundEmailHostedService(
    BackgroundEmailQueue queue,
    IServiceScopeFactory scopeFactory,
    ILogger<BackgroundEmailHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var item in queue.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var emailService = scope.ServiceProvider.GetService<IAvailyncEmailService>();
                if (emailService is null || !emailService.IsDeliveryEnabled)
                    continue;

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));
                await emailService.SendTemplatedAsync(item.RecipientEmail, item.Content, timeoutCts.Token);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex,
                    "Background transactional email dispatch failed for Subject={Subject}.",
                    item.Content.Subject);
            }
        }
    }
}
