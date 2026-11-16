using Availync.Data.Marketplace.StateMachines;
using Availync.Core.Models;

namespace Availync.Tests.Marketplace;

public class StateMachineTests
{
    #region Request State Machine Tests

    [Theory]
    [InlineData(RequestStatus.Open, RequestStatus.Negotiating)]
    [InlineData(RequestStatus.Negotiating, RequestStatus.Open)]
    [InlineData(RequestStatus.Negotiating, RequestStatus.Accepted)]
    [InlineData(RequestStatus.Open, RequestStatus.Cancelled)]
    [InlineData(RequestStatus.Negotiating, RequestStatus.Cancelled)]
    public void RequestStateMachine_AllowsValidTransitions(RequestStatus from, RequestStatus to)
    {
        Assert.True(RequestStateMachine.CanTransition(from, to));
        RequestStateMachine.ValidateTransition(from, to); // Should not throw
    }

    [Theory]
    [InlineData(RequestStatus.Accepted, RequestStatus.Open)]
    [InlineData(RequestStatus.Accepted, RequestStatus.Negotiating)]
    [InlineData(RequestStatus.Accepted, RequestStatus.Cancelled)]
    [InlineData(RequestStatus.Cancelled, RequestStatus.Open)]
    [InlineData(RequestStatus.Cancelled, RequestStatus.Accepted)]
    public void RequestStateMachine_RejectsTerminalTransitions(RequestStatus from, RequestStatus to)
    {
        Assert.False(RequestStateMachine.CanTransition(from, to));
        var ex = Assert.Throws<IllegalTransitionException>(() => RequestStateMachine.ValidateTransition(from, to));
        Assert.Contains("terminal", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    #endregion

    #region Job State Machine Tests

    [Fact]
    public void JobStateMachine_AllowsFullHappyPath()
    {
        // Accepted -> InProgress
        Assert.True(JobStateMachine.CanTransition(JobStatus.Accepted, JobStatus.InProgress));
        JobStateMachine.ValidateTransition(JobStatus.Accepted, JobStatus.InProgress);

        // InProgress -> Completed
        Assert.True(JobStateMachine.CanTransition(JobStatus.InProgress, JobStatus.Completed));
        JobStateMachine.ValidateTransition(JobStatus.InProgress, JobStatus.Completed);
    }

    [Theory]
    [InlineData(JobStatus.Accepted, JobStatus.Cancelled)]
    [InlineData(JobStatus.InProgress, JobStatus.Cancelled)]
    public void JobStateMachine_AllowsCancellation(JobStatus from, JobStatus to)
    {
        Assert.True(JobStateMachine.CanTransition(from, to));
        JobStateMachine.ValidateTransition(from, to);
    }

    [Theory]
    [InlineData(JobStatus.Accepted, JobStatus.Completed)] // Cannot jump straight to completed
    [InlineData(JobStatus.Completed, JobStatus.InProgress)] // Terminal
    [InlineData(JobStatus.Completed, JobStatus.Cancelled)]  // Terminal
    [InlineData(JobStatus.Cancelled, JobStatus.Accepted)]   // Terminal
    public void JobStateMachine_RejectsIllegalTransitions(JobStatus from, JobStatus to)
    {
        Assert.False(JobStateMachine.CanTransition(from, to));
        Assert.Throws<IllegalTransitionException>(() => JobStateMachine.ValidateTransition(from, to));
    }

    #endregion

    #region Offer State Machine Tests

    [Theory]
    [InlineData(OfferStatus.Pending, OfferStatus.Accepted)]
    [InlineData(OfferStatus.Pending, OfferStatus.Rejected)]
    [InlineData(OfferStatus.Pending, OfferStatus.Countered)]
    [InlineData(OfferStatus.Pending, OfferStatus.Withdrawn)]
    public void OfferStateMachine_AllowsResolutionFromPending(OfferStatus from, OfferStatus to)
    {
        Assert.True(OfferStateMachine.CanTransition(from, to));
        OfferStateMachine.ValidateTransition(from, to);
    }

    [Theory]
    [InlineData(OfferStatus.Accepted, OfferStatus.Withdrawn)]
    [InlineData(OfferStatus.Rejected, OfferStatus.Accepted)]
    [InlineData(OfferStatus.Countered, OfferStatus.Accepted)]
    [InlineData(OfferStatus.Withdrawn, OfferStatus.Pending)]
    public void OfferStateMachine_RejectsModifyingResolvedOffers(OfferStatus from, OfferStatus to)
    {
        Assert.False(OfferStateMachine.CanTransition(from, to));
        var ex = Assert.Throws<IllegalTransitionException>(() => OfferStateMachine.ValidateTransition(from, to));
        Assert.Contains("resolved", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    #endregion
}
