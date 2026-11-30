using Availync.Api.Hubs;
using Availync.Data.Notifications;
using Microsoft.AspNetCore.SignalR;

namespace Availync.Api.Services;

public sealed class NotificationOutboxWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IHubContext<NotificationHub> _hubContext;
    private readonly ILogger<NotificationOutboxWorker> _logger;
    private readonly TimeSpan _pollInterval;

    public NotificationOutboxWorker(
        IServiceScopeFactory scopeFactory,
        IHubContext<NotificationHub> hubContext,
        ILogger<NotificationOutboxWorker> logger,
        IConfiguration configuration)
    {
        _scopeFactory = scopeFactory;
        _hubContext = hubContext;
        _logger = logger;
        int intervalMs = configuration.GetValue("Notifications:OutboxPollIntervalMs", 1500);
        _pollInterval = TimeSpan.FromMilliseconds(Math.Clamp(intervalMs, 250, 30_000));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessBatchAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unhandled error in NotificationOutboxWorker loop.");
            }

            try
            {
                await Task.Delay(_pollInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    public async Task<int> ProcessBatchAsync(CancellationToken ct = default)
    {
        using var scope = _scopeFactory.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<INotificationRepository>();

        var batch = await repo.ClaimPendingOutboxBatchAsync(50, ct);
        if (batch.Count == 0)
        {
            return 0;
        }

        foreach (var item in batch)
        {
            try
            {
                await _hubContext.Clients
                    .Group(NotificationHub.UserGroup(item.RecipientUserId))
                    .SendAsync("NotificationReceived", new
                    {
                        item.NotificationId,
                        item.RecipientUserId,
                        item.EventType,
                        item.Title,
                        item.Description,
                        item.RelatedEntityType,
                        item.RelatedEntityId,
                        isRead = false,
                        item.CreatedAtUtc
                    }, ct);

                await repo.MarkOutboxDeliveredAsync(item.OutboxId, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "Failed to deliver outbox notification {OutboxId} for recipient {RecipientUserId} (attempt {RetryCount}).",
                    item.OutboxId, item.RecipientUserId, item.RetryCount + 1);

                await repo.MarkOutboxRetryOrFailedAsync(
                    item.OutboxId,
                    item.RetryCount,
                    item.MaxRetries,
                    ex.Message,
                    ct);
            }
        }

        return batch.Count;
    }
}
