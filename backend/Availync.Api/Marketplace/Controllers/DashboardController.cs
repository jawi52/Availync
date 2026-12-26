using Availync.Api.Auth;
using Availync.Data.Marketplace;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Availync.Api.Marketplace.Controllers;

[ApiController]
[Route("api/dashboard")]
public sealed class DashboardController(
    IMarketplaceRepository repository,
    ICurrentUser currentUser) : ControllerBase
{
    [HttpGet("customer")]
    [Authorize(Policy = AuthPolicies.VerifiedActiveUser)]
    public async Task<IActionResult> GetCustomerDashboard(
        CancellationToken cancellationToken)
    {
        var stats = await repository.GetCustomerDashboardAsync(
            currentUser.RequireUserId(),
            cancellationToken);

        return Ok(stats);
    }

    [HttpGet("provider")]
    [Authorize(Policy = AuthPolicies.Provider)]
    public async Task<IActionResult> GetProviderDashboard(
        CancellationToken cancellationToken)
    {
        var stats = await repository.GetProviderDashboardAsync(
            currentUser.RequireUserId(),
            cancellationToken);

        return Ok(new
        {
            stats.TotalIncomingRequests,
            stats.OpenRequests,
            stats.NegotiatingRequests,
            stats.TotalJobs,
            stats.AcceptedJobs,
            stats.InProgressJobs,
            stats.CompletedJobs,
            stats.CancelledJobs,
            stats.CompletedJobValuePkr,
            stats.CompletedJobValueLast30DaysPkr,
            stats.ActiveJobValuePkr,
            stats.TotalInspections,
            stats.PendingInspections,
            stats.AcceptedInspections,
            stats.InProgressInspections,
            stats.CompletedInspections,
            stats.CancelledInspections,
            stats.RejectedInspections,
            stats.CompletedInspectionValuePkr,
            stats.CompletedInspectionValueLast30DaysPkr,
            stats.ActiveInspectionValuePkr,
            stats.TotalEarningsPkr,
            stats.TotalEarningsLast30DaysPkr,
            earningsNote = "These values are agreed offer and inspection fee amounts for completed work, not verified payouts or cash received. Availync does not currently record payment settlements."
        });
    }

    [HttpGet("admin")]
    [Authorize(Policy = AuthPolicies.Admin)]
    public async Task<IActionResult> GetAdminDashboard(
        CancellationToken cancellationToken)
    {
        var stats = await repository.GetAdminDashboardAsync(
            cancellationToken);

        return Ok(stats);
    }
}
