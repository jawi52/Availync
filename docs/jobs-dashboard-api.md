# Jobs and Dashboard API

All routes derive user identity from the authenticated session. Clients must not send customer/provider user IDs to choose whose data is returned.

## 1. List my jobs

`GET /api/jobs/my-jobs?page=1&pageSize=20&status=InProgress`

Requires the `VerifiedActiveUser` policy. Returns jobs where the authenticated user is either the customer or the assigned provider. A user who is both roles sees jobs in either relationship. The optional `status` filter accepts `Accepted`, `InProgress`, `Completed`, or `Cancelled`.

The response uses the standard paged shape: `items`, `totalCount`, `page`, and `pageSize`. Each item includes the request description, category/service, customer/provider names, accepted-offer price and schedule, job status, and lifecycle timestamps.

Jobs remain linked to their originating service request. The existing `/api/requests/my-requests`, `/api/requests/inbox`, and `/api/requests/{id}` endpoints remain the source for request negotiation and full job history. A Jobs screen can use this endpoint for its job list and open the parent request for negotiation/audit details.

## 2. Customer dashboard

`GET /api/dashboard/customer`

Requires `VerifiedActiveUser`. Returns counts for the authenticated customer's requests by status and jobs by lifecycle status.

## 3. Provider dashboard

`GET /api/dashboard/provider`

Requires the `Provider` policy (verified active account and active provider profile). Returns incoming request counts, job counts, completed job value, completed job value in the last 30 days, and value currently tied to accepted/in-progress jobs.

**Financial limitation:** the database does not record payments, refunds, fees, or payout settlements. `completedJobValuePkr` and `completedJobValueLast30DaysPkr` are sums of accepted offer amounts for completed jobs. They are gross agreed service values, not verified cash received or net earnings. `activeJobValuePkr` is the accepted offer value for jobs still Accepted or InProgress.

## 4. Admin dashboard

`GET /api/dashboard/admin`

Requires the `Admin` policy. Returns high-level user, provider, request, job, and hidden-review counts.

## Example provider response

```json
{
  "totalIncomingRequests": 12,
  "openRequests": 4,
  "negotiatingRequests": 2,
  "totalJobs": 8,
  "acceptedJobs": 1,
  "inProgressJobs": 2,
  "completedJobs": 4,
  "cancelledJobs": 1,
  "completedJobValuePkr": 28500.00,
  "completedJobValueLast30DaysPkr": 8500.00,
  "activeJobValuePkr": 6000.00,
  "earningsNote": "These values are agreed offer amounts for completed jobs, not verified payouts or cash received. Availync does not currently record payment settlements."
}
```
