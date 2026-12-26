using Availync.Core.Models;

namespace Availync.Data.Marketplace.StateMachines;

public class IllegalTransitionException : InvalidOperationException
{
    public IllegalTransitionException(string entityName, string fromState, string toState, string reason)
        : base($"Cannot transition {entityName} from '{fromState}' to '{toState}': {reason}")
    {
    }
}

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

public static class InspectionStateMachine
{
    public static bool CanTransition(InspectionStatus from, InspectionStatus to)
    {
        return (from, to) switch
        {
            (InspectionStatus.Pending, InspectionStatus.Accepted) => true,
            (InspectionStatus.Pending, InspectionStatus.Rejected) => true,
            (InspectionStatus.Pending, InspectionStatus.Cancelled) => true,
            (InspectionStatus.Accepted, InspectionStatus.InProgress) => true,
            (InspectionStatus.Accepted, InspectionStatus.Cancelled) => true,
            (InspectionStatus.InProgress, InspectionStatus.Completed) => true,
            (InspectionStatus.Completed, _) => false,
            (InspectionStatus.Cancelled, _) => false,
            (InspectionStatus.Rejected, _) => false,
            _ => false
        };
    }

    public static void ValidateTransition(InspectionStatus from, InspectionStatus to)
    {
        if (from == to)
        {
            return;
        }

        if (from is InspectionStatus.Completed or InspectionStatus.Cancelled or InspectionStatus.Rejected)
        {
            throw new IllegalTransitionException("ServiceInspection", from.ToString(), to.ToString(),
                $"Status '{from}' is a terminal final state and cannot be modified.");
        }

        if (from == InspectionStatus.InProgress && to == InspectionStatus.Cancelled)
        {
            throw new IllegalTransitionException("ServiceInspection", from.ToString(), to.ToString(),
                "An inspection cannot be cancelled once it is in progress.");
        }

        if (!CanTransition(from, to))
        {
            throw new IllegalTransitionException("ServiceInspection", from.ToString(), to.ToString(),
                $"Transition from '{from}' to '{to}' is not allowed.");
        }
    }
}

// Enforces valid marketplace transitions for requests, offers, jobs, and service inspections.
