using System.Reflection;
using Availync.Api.Auth;
using Availync.Api.Controllers;
using Availync.Api.Services;
using Availync.Data.Availability;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Availync.Tests.AvailabilityApi;

public sealed class AvailabilityControllerTests
{
    [Fact]
    public void Controller_RequiresVerifiedActiveProviderOnboarding()
    {
        var attributes = typeof(AvailabilityController)
            .GetCustomAttributes<AuthorizeAttribute>();

        Assert.Contains(attributes, a => a.Policy == AuthPolicies.VerifiedActiveUser);
        Assert.Contains(attributes, a => a.Policy == AuthPolicies.ProviderOnboarding);
    }

    [Fact]
    public async Task GetRules_UsesAuthenticatedProviderId()
    {
        var repository = new FakeAvailabilityRepository();
        var currentUser = new FakeCurrentUser(23);
        var controller = CreateController(repository, currentUser);

        await controller.GetRules(CancellationToken.None);

        Assert.Equal(23, repository.LastProviderId);
    }

    [Fact]
    public async Task CreateException_ReturnsCreatedWithExceptionId()
    {
        var repository = new FakeAvailabilityRepository
        {
            CreatedExceptionId = 42
        };

        var controller = CreateController(
            repository,
            new FakeCurrentUser(23));

        var request = new CreateAvailabilityExceptionRequest(
            new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 11, 27, 11, 0, 0, TimeSpan.Zero),
            true,
            "Extra availability");

        var result = await controller.CreateException(
            request,
            CancellationToken.None);

        var response = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status201Created, response.StatusCode);

        var exceptionId = (int)response.Value!
            .GetType()
            .GetProperty("exceptionId")!
            .GetValue(response.Value)!;

        Assert.Equal(42, exceptionId);
        Assert.Equal(23, repository.LastProviderId);
    }

    [Fact]
    public async Task DeleteException_ReturnsNotFoundWhenExceptionDoesNotExist()
    {
        var repository = new FakeAvailabilityRepository
        {
            DeleteResult = false
        };

        var controller = CreateController(
            repository,
            new FakeCurrentUser(23));

        var result = await controller.DeleteException(
            99,
            CancellationToken.None);

        var notFound = Assert.IsAssignableFrom<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status404NotFound, notFound.StatusCode);
        Assert.Equal(23, repository.LastProviderId);
        Assert.Equal(99, repository.LastExceptionId);
    }

    private static AvailabilityController CreateController(
        FakeAvailabilityRepository repository,
        FakeCurrentUser currentUser)
    {
        var controller = new AvailabilityController(
            repository,
            currentUser,
            new FakeProviderIndexRefresher(),
            new Availync.Engine.Availability.AvailabilityChecker());

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext()
        };

        return controller;
    }

    private sealed class FakeCurrentUser(int userId) : ICurrentUser
    {
        public int? UserId => userId;
        public string? Email => "provider@test.local";
        public bool IsAuthenticated => true;
        public IEnumerable<string> Roles => ["Provider"];

        public int RequireUserId() => userId;
    }

    private sealed class FakeProviderIndexRefresher : IProviderIndexRefresher
    {
        public Task RefreshProviderAsync(int providerId) => Task.CompletedTask;
    }

    private sealed class FakeAvailabilityRepository : IAvailabilityRepository
    {
        public int LastProviderId { get; private set; }
        public int LastExceptionId { get; private set; }
        public int CreatedExceptionId { get; init; } = 42;
        public bool DeleteResult { get; init; } = true;

        public Task<IReadOnlyList<WeeklyRuleDto>> GetRulesAsync(
            int providerUserId,
            CancellationToken cancellationToken = default)
        {
            LastProviderId = providerUserId;
            return Task.FromResult<IReadOnlyList<WeeklyRuleDto>>([]);
        }

        public Task ReplaceRulesAsync(
            int providerUserId,
            IReadOnlyCollection<WeeklyRuleDto> rules,
            CancellationToken cancellationToken = default)
        {
            LastProviderId = providerUserId;
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<AvailabilityExceptionDto>> GetExceptionsAsync(
            int providerUserId,
            DateTime? fromUtc = null,
            DateTime? toUtc = null,
            CancellationToken cancellationToken = default)
        {
            LastProviderId = providerUserId;
            return Task.FromResult<IReadOnlyList<AvailabilityExceptionDto>>([]);
        }

        public Task<int> AddExceptionAsync(
            int providerUserId,
            CreateAvailabilityExceptionCommand command,
            CancellationToken cancellationToken = default)
        {
            LastProviderId = providerUserId;
            return Task.FromResult(CreatedExceptionId);
        }

        public Task<bool> DeleteExceptionAsync(
            int providerUserId,
            int exceptionId,
            CancellationToken cancellationToken = default)
        {
            LastProviderId = providerUserId;
            LastExceptionId = exceptionId;
            return Task.FromResult(DeleteResult);
        }

        public Task<ProviderAvailabilityDto?> GetAvailabilityAsync(
            int providerUserId,
            DateTime fromUtc,
            DateTime toUtc,
            CancellationToken cancellationToken = default)
        {
            LastProviderId = providerUserId;
            return Task.FromResult<ProviderAvailabilityDto?>(null);
        }
    }
}
