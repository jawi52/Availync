using Availync.Core.Models;

namespace Availync.Data.Marketplace.StateMachines;

/// <summary>
/// Domain exception thrown when an illegal state transition is attempted in the marketplace workflow.
/// </summary>
public class IllegalTransitionException : InvalidOperationException
{
    public IllegalTransitionException(string entityName, string fromState, string toState, string reason)
        : base($"Cannot transition {entityName} from '{fromState}' to '{toState}': {reason}")
    {
    }
}

/// <summary>
/// Pure, unit-testable state machine for ServiceRequest lifecycle.
/// 
/// Valid Transitions:
/// - Open -> Negotiating (when an offer is created)
/// - Negotiating -> Open (when all pending offers are rejected or withdrawn)
/// - Negotiating -> Accepted (when an offer is accepted -> job created)
/// - Open -> Cancelled (by customer or system)
/// - Negotiating -> Cancelled (after closing/withdrawing pending offer)
/// 
/// Terminal States:
/// - Accepted
/// - Cancelled
/// </summary>
public static class RequestStateMachine
{
    public static bool CanTransition(RequestStatus from, RequestStatus to)
    {
        return (from, to) switch
        {
            (RequestStatus.Open, RequestStatus.Negotiating) => true,
            (RequestStatus.Negotiating, RequestStatus.Open) => true,
            (RequestStatus.Negotiating, RequestStatus.Accepted) => true,
            (RequestStatus.Open, RequestStatus.Accepted) => true,
            (RequestStatus.Open, RequestStatus.Cancelled) => true,
            (RequestStatus.Negotiating, RequestStatus.Cancelled) => true,
            (RequestStatus.Accepted, _) => false,
            (RequestStatus.Cancelled, _) => false,
            _ => false
        };
    }

    public static void ValidateTransition(RequestStatus from, RequestStatus to)
    {
        if (from == to)
        {
            return;
        }

        if (from is RequestStatus.Accepted or RequestStatus.Cancelled)
        {
            throw new IllegalTransitionException("ServiceRequest", from.ToString(), to.ToString(),
                $"Status '{from}' is a terminal final state and cannot be modified.");
        }

        if (!CanTransition(from, to))
        {
            throw new IllegalTransitionException("ServiceRequest", from.ToString(), to.ToString(),
                $"Transition from '{from}' to '{to}' is not permitted by marketplace policy.");
        }
    }
}

/// <summary>
/// Pure, unit-testable state machine for Job lifecycle.
/// 
/// Valid Transitions:
/// - Accepted -> InProgress (started by provider)
/// - InProgress -> Completed (completed by provider)
/// - Accepted -> Cancelled (cancelled by customer or provider with reason)
/// - InProgress -> Cancelled (cancelled by customer or provider with reason)
/// 
/// Terminal States:
/// - Completed
/// - Cancelled
/// </summary>
public static class JobStateMachine
{
    public static bool CanTransition(JobStatus from, JobStatus to)
    {
        return (from, to) switch
        {
            (JobStatus.Accepted, JobStatus.InProgress) => true,
            (JobStatus.InProgress, JobStatus.Completed) => true,
            (JobStatus.Accepted, JobStatus.Cancelled) => true,
            (JobStatus.InProgress, JobStatus.Cancelled) => true,
            (JobStatus.Completed, _) => false,
            (JobStatus.Cancelled, _) => false,
            _ => false
        };
    }

    public static void ValidateTransition(JobStatus from, JobStatus to)
    {
        if (from == to)
        {
            return;
        }

        if (from is JobStatus.Completed or JobStatus.Cancelled)
        {
            throw new IllegalTransitionException("Job", from.ToString(), to.ToString(),
                $"Status '{from}' is a terminal final state and cannot be changed.");
        }

        if (!CanTransition(from, to))
        {
            throw new IllegalTransitionException("Job", from.ToString(), to.ToString(),
                $"Transition from '{from}' to '{to}' is not allowed.");
        }
    }
}

/// <summary>
/// State machine for RequestOffer lifecycle.
/// Statuses: Pending, Accepted, Rejected, Countered, Withdrawn.
/// Terminal States: Accepted, Rejected, Countered, Withdrawn.
/// </summary>
public enum OfferStatus
{
    Pending,
    Accepted,
    Rejected,
    Countered,
    Withdrawn
}

public static class OfferStateMachine
{
    public static bool CanTransition(OfferStatus from, OfferStatus to)
    {
        if (from != OfferStatus.Pending)
        {
            return false;
        }

        return to is OfferStatus.Accepted or OfferStatus.Rejected or OfferStatus.Countered or OfferStatus.Withdrawn;
    }

    public static void ValidateTransition(OfferStatus from, OfferStatus to)
    {
        if (from == to)
        {
            return;
        }

        if (from != OfferStatus.Pending)
        {
            throw new IllegalTransitionException("RequestOffer", from.ToString(), to.ToString(),
                $"Offer is already in resolved status '{from}' and cannot be altered.");
        }

        if (!CanTransition(from, to))
        {
            throw new IllegalTransitionException("RequestOffer", from.ToString(), to.ToString(),
                $"Cannot transition offer from '{from}' to '{to}'.");
        }
    }
}
