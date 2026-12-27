using Availync.Api.Auth;
using Availync.Api.Marketplace.Controllers;
using Availync.Api.Services;
using Availync.Core.Models;
using Availync.Data.Marketplace;
using Availync.Data.Marketplace.StateMachines;
using Microsoft.AspNetCore.Mvc;

namespace Availync.Tests.Marketplace;

public sealed class InspectionWorkflowUnitTests
{
    [Theory]
    [InlineData(InspectionStatus.Pending, InspectionStatus.Accepted, true)]
    [InlineData(InspectionStatus.Pending, InspectionStatus.Rejected, true)]
    [InlineData(InspectionStatus.Pending, InspectionStatus.Cancelled, true)]
    [InlineData(InspectionStatus.Accepted, InspectionStatus.InProgress, true)]
    [InlineData(InspectionStatus.Accepted, InspectionStatus.Cancelled, true)]
    [InlineData(InspectionStatus.InProgress, InspectionStatus.Completed, true)]
    [InlineData(InspectionStatus.InProgress, InspectionStatus.Cancelled, false)]
    [InlineData(InspectionStatus.Pending, InspectionStatus.InProgress, false)]
    [InlineData(InspectionStatus.Pending, InspectionStatus.Completed, false)]
    [InlineData(InspectionStatus.Accepted, InspectionStatus.Completed, false)]
    [InlineData(InspectionStatus.Accepted, InspectionStatus.Rejected, false)]
    [InlineData(InspectionStatus.Completed, InspectionStatus.Cancelled, false)]
    [InlineData(InspectionStatus.Completed, InspectionStatus.InProgress, false)]
    [InlineData(InspectionStatus.Cancelled, InspectionStatus.Accepted, false)]
    [InlineData(InspectionStatus.Rejected, InspectionStatus.Accepted, false)]
    public void InspectionStateMachine_EnforcesValidTransitions(
        InspectionStatus from, InspectionStatus to, bool expected)
    {
        Assert.Equal(expected, InspectionStateMachine.CanTransition(from, to));

        if (expected)
        {
            var ex = Record.Exception(() => InspectionStateMachine.ValidateTransition(from, to));
            Assert.Null(ex);
        }
        else
        {
            Assert.Throws<IllegalTransitionException>(() => InspectionStateMachine.ValidateTransition(from, to));
        }
    }

    [Fact]
    public void InspectionStateMachine_InProgressCancel_HasClearErrorMessage()
    {
        var ex = Assert.Throws<IllegalTransitionException>(
            () => InspectionStateMachine.ValidateTransition(InspectionStatus.InProgress, InspectionStatus.Cancelled));
        Assert.Contains("in progress", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task InspectionsController_ValidatesProposalBounds()
    {
        var repo = new StubMarketplaceRepository();
        var controller = new InspectionsController(repo, new StubCurrentUser(10));

        var start = DateTime.UtcNow.AddHours(2);
        var end = start.AddHours(1);

        Assert.IsType<BadRequestObjectResult>(
            await controller.CreateInspection(1, new CreateInspectionApiRequest(0m, start, end, "Check AC"), CancellationToken.None));
        Assert.IsType<BadRequestObjectResult>(
            await controller.CreateInspection(1, new CreateInspectionApiRequest(10_000_001m, start, end, "Check AC"), CancellationToken.None));
        Assert.IsType<BadRequestObjectResult>(
            await controller.CreateInspection(1, new CreateInspectionApiRequest(1000m, DateTime.UtcNow.AddMinutes(-30), end, "Check AC"), CancellationToken.None));
        Assert.IsType<BadRequestObjectResult>(
            await controller.CreateInspection(1, new CreateInspectionApiRequest(1000m, end, start, "Check AC"), CancellationToken.None));
        Assert.IsType<BadRequestObjectResult>(
            await controller.CreateInspection(1, new CreateInspectionApiRequest(1000m, start, end, "   "), CancellationToken.None));
        Assert.IsType<BadRequestObjectResult>(
            await controller.CreateInspection(1, new CreateInspectionApiRequest(1000m, start, end, new string('a', 1001)), CancellationToken.None));
    }

    [Fact]
    public async Task InspectionsController_ValidatesFinalOfferBoundsAndCreditFlag()
    {
        var repo = new StubMarketplaceRepository();
        var controller = new InspectionsController(repo, new StubCurrentUser(10));
        var start = DateTime.UtcNow.AddHours(2);
        var end = start.AddHours(2);

        Assert.IsType<BadRequestObjectResult>(
            await controller.CreateFinalOffer(5, new CreateFinalOfferApiRequest(0m, true, start, end, "Final work"), CancellationToken.None));
        Assert.IsType<BadRequestObjectResult>(
            await controller.CreateFinalOffer(5, new CreateFinalOfferApiRequest(10_000_001m, false, start, end, "Final work"), CancellationToken.None));
        Assert.IsType<BadRequestObjectResult>(
            await controller.CreateFinalOffer(5, new CreateFinalOfferApiRequest(5000m, true, end, start, "Final work"), CancellationToken.None));
        Assert.IsType<BadRequestObjectResult>(
            await controller.CreateFinalOffer(5, new CreateFinalOfferApiRequest(5000m, true, start, end, ""), CancellationToken.None));

        var ok = await controller.CreateFinalOffer(5, new CreateFinalOfferApiRequest(5000m, true, start, end, "Replace capacitor"), CancellationToken.None);
        var created = Assert.IsType<ObjectResult>(ok);
        Assert.Equal(201, created.StatusCode);
        Assert.NotNull(repo.LastFinalOfferCommand);
        Assert.True(repo.LastFinalOfferCommand!.CreditInspectionFee);
        Assert.Equal(5000m, repo.LastFinalOfferCommand.OriginalServicePrice);
    }

    [Fact]
    public async Task InspectionsController_RejectsInvalidRoleAndCancelReason()
    {
        var repo = new StubMarketplaceRepository();
        var controller = new InspectionsController(repo, new StubCurrentUser(10));

        Assert.IsType<BadRequestObjectResult>(
            await controller.GetMyInspections(role: "admin", ct: CancellationToken.None));
        Assert.IsType<BadRequestObjectResult>(
            await controller.CancelInspection(5, new CancelInspectionApiRequest("   "), CancellationToken.None));
        Assert.IsType<BadRequestObjectResult>(
            await controller.CancelInspection(5, new CancelInspectionApiRequest(new string('x', 301)), CancellationToken.None));
    }

    [Fact]
    public async Task InspectionsController_RefreshesProviderIndexOnAcceptCompleteCancel()
    {
        var repo = new StubMarketplaceRepository { ProviderIdToReturn = 42 };
        var refresher = new RecordingRefresher();
        var controller = new InspectionsController(repo, new StubCurrentUser(42), refresher);

        Assert.IsType<OkObjectResult>(await controller.AcceptInspection(7, CancellationToken.None));
        Assert.IsType<OkObjectResult>(await controller.CompleteInspection(7, CancellationToken.None));
        Assert.IsType<OkObjectResult>(await controller.CancelInspection(7, new CancelInspectionApiRequest("Schedule change"), CancellationToken.None));

        Assert.Equal([42, 42, 42], refresher.RefreshedProviderIds);
    }

    private sealed class RecordingRefresher : IProviderIndexRefresher
    {
        public List<int> RefreshedProviderIds { get; } = [];
        public Task RefreshProviderAsync(int providerId)
        {
            RefreshedProviderIds.Add(providerId);
            return Task.CompletedTask;
        }
    }

    private sealed class StubCurrentUser(int userId) : ICurrentUser
    {
        public int? UserId => userId;
        public string? Email => "test@availync.local";
        public bool IsAuthenticated => true;
        public IEnumerable<string> Roles => ["Customer", "Provider"];
        public int RequireUserId() => userId;
    }

    private sealed class StubMarketplaceRepository : IMarketplaceRepository
    {
        public int? ProviderIdToReturn { get; set; } = 10;
        public CreateFinalOfferFromInspectionCommand? LastFinalOfferCommand { get; private set; }

        public Task<int> CreateRequestAsync(CreateRequestCommand command, CancellationToken ct = default) => Task.FromResult(1);
        public Task<PagedResult<RequestSummaryDto>> GetCustomerRequestsAsync(int customerUserId, int page = 1, int pageSize = 20, CancellationToken ct = default) => Task.FromResult(new PagedResult<RequestSummaryDto>([], 0, page, pageSize));
        public Task<PagedResult<RequestSummaryDto>> GetProviderInboxAsync(int providerUserId, int page = 1, int pageSize = 20, CancellationToken ct = default) => Task.FromResult(new PagedResult<RequestSummaryDto>([], 0, page, pageSize));
        public Task<PagedResult<JobListItemDto>> GetMyJobsAsync(int userId, JobStatus? status = null, int page = 1, int pageSize = 20, string? role = null, CancellationToken ct = default) => Task.FromResult(new PagedResult<JobListItemDto>([], 0, page, pageSize));
        public Task<ProviderDashboardStatsDto> GetProviderDashboardAsync(int providerUserId, CancellationToken ct = default) => Task.FromResult(new ProviderDashboardStatsDto());
        public Task<CustomerDashboardStatsDto> GetCustomerDashboardAsync(int customerUserId, CancellationToken ct = default) => Task.FromResult(new CustomerDashboardStatsDto());
        public Task<AdminDashboardStatsDto> GetAdminDashboardAsync(CancellationToken ct = default) => Task.FromResult(new AdminDashboardStatsDto());
        public Task<RequestDetailDto?> GetRequestDetailsAsync(int requestId, int requestingUserId, CancellationToken ct = default) => Task.FromResult<RequestDetailDto?>(null);
        public Task CancelRequestAsync(int requestId, int actingUserId, CancellationToken ct = default) => Task.CompletedTask;
        public Task<int> CreateOfferAsync(CreateOfferCommand command, CancellationToken ct = default) => Task.FromResult(1);
        public Task<int> CounterOfferAsync(CounterOfferCommand command, CancellationToken ct = default) => Task.FromResult(1);
        public Task RejectOfferAsync(int offerId, int actingUserId, CancellationToken ct = default) => Task.CompletedTask;
        public Task WithdrawOfferAsync(int offerId, int actingUserId, CancellationToken ct = default) => Task.CompletedTask;
        public Task<int> AcceptOfferAsync(int offerId, int actingUserId, CancellationToken ct = default) => Task.FromResult(1);
        public Task StartJobAsync(int jobId, int providerUserId, CancellationToken ct = default) => Task.CompletedTask;
        public Task CompleteJobAsync(int jobId, int providerUserId, CancellationToken ct = default) => Task.CompletedTask;
        public Task CancelJobAsync(int jobId, int actingUserId, string reason, CancellationToken ct = default) => Task.CompletedTask;
        public Task<int?> GetJobProviderUserIdAsync(int jobId, CancellationToken ct = default) => Task.FromResult(ProviderIdToReturn);

        public Task<int> CreateInspectionAsync(CreateInspectionCommand command, CancellationToken ct = default) => Task.FromResult(11);
        public Task<PagedResult<InspectionListItemDto>> GetMyInspectionsAsync(int userId, InspectionStatus? status = null, int page = 1, int pageSize = 20, string? role = null, CancellationToken ct = default) => Task.FromResult(new PagedResult<InspectionListItemDto>([], 0, page, pageSize));
        public Task<InspectionDto?> GetInspectionDetailsAsync(int inspectionId, int requestingUserId, CancellationToken ct = default) => Task.FromResult<InspectionDto?>(null);
        public Task AcceptInspectionAsync(int inspectionId, int customerUserId, CancellationToken ct = default) => Task.CompletedTask;
        public Task RejectInspectionAsync(int inspectionId, int customerUserId, CancellationToken ct = default) => Task.CompletedTask;
        public Task CancelInspectionAsync(int inspectionId, int actingUserId, string reason, CancellationToken ct = default) => Task.CompletedTask;
        public Task StartInspectionAsync(int inspectionId, int providerUserId, CancellationToken ct = default) => Task.CompletedTask;
        public Task CompleteInspectionAsync(int inspectionId, int providerUserId, CancellationToken ct = default) => Task.CompletedTask;
        public Task<int> CreateFinalOfferFromInspectionAsync(CreateFinalOfferFromInspectionCommand command, CancellationToken ct = default)
        {
            LastFinalOfferCommand = command;
            return Task.FromResult(21);
        }
        public Task<int?> GetInspectionProviderUserIdAsync(int inspectionId, CancellationToken ct = default) => Task.FromResult(ProviderIdToReturn);
    }
}
