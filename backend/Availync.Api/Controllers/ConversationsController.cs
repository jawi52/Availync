using Availync.Api.Auth;
using Availync.Api.Hubs;
using Availync.Api.Services;
using Availync.Data.Messaging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

namespace Availync.Api.Controllers;

[ApiController]
[Route("api/conversations")]
[Authorize(Policy = AuthPolicies.VerifiedActiveUser)]
public sealed class ConversationsController : ControllerBase
{
    private readonly IMessagingRepository _messaging;
    private readonly ICurrentUser _currentUser;
    private readonly IMessageRateLimiter _rateLimiter;
    private readonly IHubContext<ChatHub> _chatHub;

    public ConversationsController(
        IMessagingRepository messaging,
        ICurrentUser currentUser,
        IMessageRateLimiter rateLimiter,
        IHubContext<ChatHub> chatHub)
    {
        _messaging = messaging ?? throw new ArgumentNullException(nameof(messaging));
        _currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));
        _rateLimiter = rateLimiter ?? throw new ArgumentNullException(nameof(rateLimiter));
        _chatHub = chatHub ?? throw new ArgumentNullException(nameof(chatHub));
    }

    [HttpGet]
    public async Task<IActionResult> GetConversations(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        int userId = _currentUser.RequireUserId();
        var result = await _messaging.GetConversationsAsync(userId, page, pageSize, ct);
        return Ok(result);
    }

    [HttpGet("unread-count")]
    public async Task<IActionResult> GetUnreadCount(CancellationToken ct = default)
    {
        int userId = _currentUser.RequireUserId();
        int unreadCount = await _messaging.GetTotalUnreadMessageCountAsync(userId, ct);
        return Ok(new { unreadCount });
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetConversation(int id, CancellationToken ct = default)
    {
        int userId = _currentUser.RequireUserId();
        try
        {
            var conv = await _messaging.GetConversationByIdAsync(id, userId, ct);
            if (conv == null)
            {
                return NotFound(new { error = "NotFound", message = $"Conversation #{id} was not found." });
            }

            return Ok(conv);
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { error = "Forbidden", message = ex.Message });
        }
    }

    [HttpGet("{id:int}/messages")]
    public async Task<IActionResult> GetMessages(
        int id,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
    {
        int userId = _currentUser.RequireUserId();
        try
        {
            var messages = await _messaging.GetMessagesAsync(id, userId, page, pageSize, ct);
            return Ok(messages);
        }
        catch (ConversationNotFoundException ex)
        {
            return NotFound(new { error = "NotFound", message = ex.Message });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { error = "Forbidden", message = ex.Message });
        }
        catch (ConversationClearedException ex)
        {
            return StatusCode(StatusCodes.Status410Gone, new { error = "ConversationCleared", message = ex.Message });
        }
    }

    [HttpPost("{id:int}/messages")]
    public async Task<IActionResult> SendMessage(
        int id,
        [FromBody] SendMessageApiRequest request,
        CancellationToken ct = default)
    {
        if (request == null || string.IsNullOrWhiteSpace(request.Content))
        {
            return BadRequest(new { error = "ValidationError", message = "Message content is required." });
        }

        int senderUserId = _currentUser.RequireUserId();
        if (!_rateLimiter.TryAcquire(senderUserId))
        {
            return StatusCode(StatusCodes.Status429TooManyRequests, new
            {
                error = "RateLimitExceeded",
                message = "Too many messages sent. Please wait a moment."
            });
        }

        try
        {
            var result = await _messaging.SendMessageAsync(id, senderUserId, request.Content, ct);

            await _chatHub.Clients.Group(ChatHub.UserGroup(senderUserId))
                .SendAsync("MessageReceived", result.Message, ct);
            await _chatHub.Clients.Group(ChatHub.UserGroup(result.RecipientUserId))
                .SendAsync("MessageReceived", result.Message, ct);

            return StatusCode(StatusCodes.Status201Created, result.Message);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = "ValidationError", message = ex.Message });
        }
        catch (ConversationNotFoundException ex)
        {
            return NotFound(new { error = "NotFound", message = ex.Message });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { error = "Forbidden", message = ex.Message });
        }
        catch (ConversationClearedException ex)
        {
            return StatusCode(StatusCodes.Status410Gone, new { error = "ConversationCleared", message = ex.Message });
        }
    }

    [HttpPost("{id:int}/read")]
    public async Task<IActionResult> MarkRead(int id, CancellationToken ct = default)
    {
        int userId = _currentUser.RequireUserId();
        try
        {
            var result = await _messaging.MarkConversationReadAsync(id, userId, ct);

            var payload = new
            {
                result.ConversationId,
                readByUserId = userId,
                result.LastReadMessageId,
                result.ReadAtUtc
            };

            await _chatHub.Clients.Group(ChatHub.UserGroup(result.OtherParticipantUserId))
                .SendAsync("MessagesRead", payload, ct);
            await _chatHub.Clients.Group(ChatHub.UserGroup(userId))
                .SendAsync("MessagesRead", payload, ct);

            return Ok(result);
        }
        catch (ConversationNotFoundException ex)
        {
            return NotFound(new { error = "NotFound", message = ex.Message });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { error = "Forbidden", message = ex.Message });
        }
        catch (ConversationClearedException ex)
        {
            return StatusCode(StatusCodes.Status410Gone, new { error = "ConversationCleared", message = ex.Message });
        }
    }

    [HttpPost("{id:int}/report")]
    public async Task<IActionResult> ReportConversation(
        int id,
        [FromBody] ReportConversationApiRequest request,
        CancellationToken ct = default)
    {
        if (request == null || string.IsNullOrWhiteSpace(request.Reason))
        {
            return BadRequest(new { error = "ValidationError", message = "A report reason is required." });
        }

        int userId = _currentUser.RequireUserId();
        try
        {
            var result = await _messaging.ReportConversationAsync(id, userId, request.Reason, ct);
            return StatusCode(StatusCodes.Status201Created, new
            {
                result.ReportId,
                result.ConversationId,
                message = "Conversation report submitted for moderation review."
            });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = "ValidationError", message = ex.Message });
        }
        catch (ConversationNotFoundException ex)
        {
            return NotFound(new { error = "NotFound", message = ex.Message });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { error = "Forbidden", message = ex.Message });
        }
    }
}

public sealed record SendMessageApiRequest(string Content);

public sealed record ReportConversationApiRequest(string Reason);
