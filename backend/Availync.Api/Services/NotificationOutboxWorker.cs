using Availync.Api.Email;
using Availync.Api.Hubs;
using Availync.Data;
using Availync.Data.Notifications;
using Dapper;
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
        var emailService = scope.ServiceProvider.GetService<IAvailyncEmailService>();
        var dbFactory = scope.ServiceProvider.GetService<ISqlConnectionFactory>();
        var config = scope.ServiceProvider.GetService<IConfiguration>();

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

                await TrySendTransactionalNotificationEmailAsync(item, emailService, dbFactory, config, ct);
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

    private async Task TrySendTransactionalNotificationEmailAsync(
        OutboxDispatchItem item,
        IAvailyncEmailService? emailService,
        ISqlConnectionFactory? dbFactory,
        IConfiguration? config,
        CancellationToken ct)
    {
        // Never send emails for chat messages (NewMessage) or low-value noise
        if (emailService is null || !emailService.IsDeliveryEnabled || dbFactory is null || !ShouldSendEmailForEvent(item.EventType))
            return;

        try
        {
            await using var conn = dbFactory.Create();
            await conn.OpenAsync(ct);

            var recipient = await conn.QuerySingleOrDefaultAsync<RecipientRow>(new CommandDefinition(
                """
                SELECT Email, DisplayName, EmailConfirmed, IsActive
                FROM AspNetUsers
                WHERE Id = @UserId;
                """,
                new { UserId = item.RecipientUserId },
                cancellationToken: ct));

            if (recipient is null || !recipient.IsActive || !recipient.EmailConfirmed || string.IsNullOrWhiteSpace(recipient.Email))
                return;

            var baseUrl = config?["Frontend:BaseUrl"]?.TrimEnd('/')
                ?? config?.GetSection("Frontend:AllowedOrigins").Get<string[]>()?.FirstOrDefault()?.TrimEnd('/')
                ?? "https://availync.app";

            var (categoryLabel, actionPath) = MapCategoryAndRoute(item.EventType);
            var content = AvailyncEmailTemplates.BuildMarketplaceNotificationEmail(
                recipient.DisplayName ?? recipient.Email,
                categoryLabel,
                item.Title,
                item.Description,
                $"{baseUrl}{actionPath}");

            await emailService.SendTemplatedAsync(recipient.Email, content, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Never let SMTP transient errors fail in-app notification delivery or marketplace flows
            _logger.LogWarning(ex,
                "Non-blocking transactional email failure for NotificationId={NotificationId}, Event={EventType}.",
                item.NotificationId, item.EventType);
        }
    }

    public static bool ShouldSendEmailForEvent(string eventType) =>
        eventType is
            NotificationEventTypes.RequestCreated or
            NotificationEventTypes.NewRequestOpportunity or
            NotificationEventTypes.RequestCancelled or
            NotificationEventTypes.OfferReceived or
            NotificationEventTypes.CounterOfferReceived or
            NotificationEventTypes.OfferAccepted or
            NotificationEventTypes.OfferRejected or
            NotificationEventTypes.OfferWithdrawn or
            NotificationEventTypes.JobCreated or
            NotificationEventTypes.JobStarted or
            NotificationEventTypes.JobCompleted or
            NotificationEventTypes.JobCancelled or
            NotificationEventTypes.AccountSuspended or
            NotificationEventTypes.AccountReactivated or
            NotificationEventTypes.ProviderStatusChanged or
            NotificationEventTypes.ReviewModerated or
            NotificationEventTypes.ConversationReported or
            NotificationEventTypes.ConversationReportConfirmed or
            "AdminAnnouncement";

    private static (string CategoryLabel, string ActionPath) MapCategoryAndRoute(string eventType) =>
        eventType switch
        {
            NotificationEventTypes.RequestCreated or NotificationEventTypes.RequestCancelled
                => ("Service Request", "/customer/requests"),
            NotificationEventTypes.NewRequestOpportunity
                => ("New Service Opportunity", "/provider/requests"),
            NotificationEventTypes.OfferReceived or NotificationEventTypes.CounterOfferReceived
                or NotificationEventTypes.OfferAccepted or NotificationEventTypes.OfferRejected
                or NotificationEventTypes.OfferWithdrawn
                => ("Offer Update", "/customer/requests"),
            NotificationEventTypes.JobCreated or NotificationEventTypes.JobStarted
                or NotificationEventTypes.JobCompleted or NotificationEventTypes.JobCancelled
                => ("Job Status", "/customer/jobs"),
            NotificationEventTypes.AccountSuspended or NotificationEventTypes.AccountReactivated
                or NotificationEventTypes.ProviderStatusChanged or NotificationEventTypes.ReviewModerated
                or NotificationEventTypes.ConversationReported or NotificationEventTypes.ConversationReportConfirmed
                => ("Account & Safety Notice", "/notifications"),
            _ => ("Platform Notification", "/notifications")
        };

    private sealed record RecipientRow(string? Email, string? DisplayName, bool EmailConfirmed, bool IsActive);
}
