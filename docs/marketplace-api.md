# Availync Marketplace & Negotiation API Specification

**Author:** Jawad Ahmad (`jawad` slice)  
**Scope:** Service Requests, Negotiation State Machine, Concurrency-Safe Job Booking, and Job Lifecycle.

---

## 1. Architectural Principles & Concurrency Guarantees

1. **Zero Client-Supplied Identity Trust:**
   - Client endpoints never accept or trust a `customer_user_id` or `provider_user_id` in request payloads.
   - User identity and permissions are strictly resolved server-side through `ICurrentUser` extracted from authenticated security tokens (`ClaimsPrincipal`).

2. **Hierarchical Lock Ordering (Deadlock Prevention):**
   - In any transaction that transitions state or books a job, rows are locked in a strict, uniform global hierarchy:
     $$\text{Provider} \longrightarrow \text{ServiceRequest} \longrightarrow \text{RequestOffer}$$
   - SQL Server hints `WITH (UPDLOCK, HOLDLOCK)` ensure serializable isolation on candidate rows, preventing cycle deadlocks between concurrent booking attempts.

3. **Double-Booking Prevention via Half-Open Intervals:**
   - Overlap between scheduled intervals $[S_1, E_1)$ and $[S_2, E_2)$ is defined as:
     $$S_1 < E_2 \quad \text{AND} \quad S_2 < E_1$$
   - Verified atomically under provider-level locks against all `Accepted` and `InProgress` jobs. If an overlap is detected, the transaction aborts with HTTP `409 Conflict` (`DoubleBookingException`).

4. **Append-Only Audit Guarantee:**
   - Every transition in a Job's lifecycle (`Accepted`, `InProgress`, `Completed`, `Cancelled`) writes an immutable record to `JobStatusHistory` in the same transaction.
   - Database triggers enforce that rows in `JobStatusHistory` can never be updated or deleted.

5. **Automatic Deadlock Retries:**
   - SQL Server Error 1205 (deadlock victim) is automatically intercepted and retried with exponential backoff and random jitter up to 5 times before failing.

---

## 2. Text State Machine Diagrams

### 2.1 Service Request State Machine

```
      [ Customer Creates Request ]
                   |
                   v
              +----------+
              |   Open   | <---------------------------+
              +----------+                             |
                   |                                   | (All pending offers
                   | Provider submits offer            |  rejected or withdrawn)
                   v                                   |
            +--------------+                           |
            |  Negotiating | --------------------------+
            +--------------+
              |          |
   Offer      |          | Customer cancels
   accepted   |          | request
              v          v
        +----------+  +-----------+
        | Accepted |  | Cancelled | [FINAL]
        +----------+  +-----------+
          [FINAL]
```

### 2.2 Offer Negotiation State Machine

```
       [ Provider Submits Offer ]
                   |
                   v
              +---------+
              | Pending |
              +---------+
              /    |    \
   Counter   /     |     \  Withdraw
   by other /      |      \ by creator
   party   /       |       \
          v        |        v
    +-----------+  |    +-----------+
    | Countered |  |    | Withdrawn | [FINAL]
    +-----------+  |    +-----------+
                   |
        +----------+----------+
        |                     |
        | Accept              | Reject
        v                     v
  +----------+          +----------+
  | Accepted |          | Rejected | [FINAL]
  +----------+          +----------+
    [FINAL]
```

### 2.3 Job Execution State Machine

```
   [ Offer Accepted -> Job Created ]
                   |
                   v
             +----------+
             | Accepted | -------------------------+
             +----------+                          |
                   |                               |
                   | Provider starts job           | Cancelled by
                   v                               | either party
            +------------+                         | with reason
            | InProgress | ------------------------+
            +------------+                         |
                   |                               |
                   | Provider completes job        |
                   v                               v
            +-----------+                    +-----------+
            | Completed |                    | Cancelled |
            +-----------+                    +-----------+
               [FINAL]                          [FINAL]
```

---

## 3. API Endpoints Reference

All endpoints are protected under the `VerifiedActiveUser` authorization policy and require an authenticated session.

---

### 3.1 Service Requests (`/api/requests`)

#### `POST /api/requests`
Creates a new service request directed at a provider listing.

- **Request Body:**
```json
{
  "providerServiceId": 14,
  "description": "Kitchen tap leaking from pipe connector",
  "locationLabel": "Gulberg III",
  "addressText": "House 12, Street 4, Gulberg III, Lahore",
  "latitude": 31.5204,
  "longitude": 74.3587,
  "locationSource": "GPS",
  "scheduledStartUtc": "2026-11-20T10:00:00Z",
  "scheduledEndUtc": "2026-11-20T12:00:00Z",
  "budgetMin": 1500.00,
  "budgetMax": 3000.00
}
```

- **Success Response (201 Created):**
```json
{
  "requestId": 1052,
  "status": "Open",
  "message": "Service request created successfully."
}
```

- **Headers:** `Location: /api/requests/1052`

---

#### `GET /api/requests/my-requests?page=1&pageSize=20`
Lists service requests submitted by the currently logged-in customer.

- **Success Response (200 OK):**
```json
{
  "items": [
    {
      "requestId": 1052,
      "customerUserId": 45,
      "customerName": "Jawad Ahmad",
      "providerServiceId": 14,
      "providerUserId": 88,
      "providerName": "Lahore Plumbing Pros",
      "categoryId": 2,
      "categoryName": "Plumber",
      "description": "Kitchen tap leaking from pipe connector",
      "locationLabel": "Gulberg III",
      "latitude": 31.5204,
      "longitude": 74.3587,
      "scheduledStartUtc": "2026-11-20T10:00:00Z",
      "scheduledEndUtc": "2026-11-20T12:00:00Z",
      "budgetMin": 1500.00,
      "budgetMax": 3000.00,
      "status": "Open",
      "createdAtUtc": "2026-11-15T09:30:00Z",
      "activeOfferId": null,
      "activeOfferStatus": null,
      "activeOfferPrice": null,
      "jobId": null,
      "jobStatus": null
    }
  ],
  "totalCount": 1,
  "page": 1,
  "pageSize": 20
}
```

---

#### `GET /api/requests/inbox?page=1&pageSize=20`
Lists incoming service requests directed to the logged-in provider.

- **Success Response (200 OK):**
Same paginated schema as `my-requests`.

---

#### `GET /api/requests/{id}`
Returns complete details of a request, including all historical and current offers and active job details. Only authorized participants (customer or provider) may access.

- **Success Response (200 OK):**
```json
{
  "request": {
    "requestId": 1052,
    "customerUserId": 45,
    "customerName": "Jawad Ahmad",
    "providerServiceId": 14,
    "providerUserId": 88,
    "providerName": "Lahore Plumbing Pros",
    "categoryId": 2,
    "categoryName": "Plumber",
    "description": "Kitchen tap leaking from pipe connector",
    "locationLabel": "Gulberg III",
    "latitude": 31.5204,
    "longitude": 74.3587,
    "scheduledStartUtc": "2026-11-20T10:00:00Z",
    "scheduledEndUtc": "2026-11-20T12:00:00Z",
    "budgetMin": 1500.00,
    "budgetMax": 3000.00,
    "status": "Negotiating",
    "createdAtUtc": "2026-11-15T09:30:00Z"
  },
  "offers": [
    {
      "offerId": 301,
      "requestId": 1052,
      "offeredByUserId": 88,
      "offeredByName": "Lahore Plumbing Pros",
      "parentOfferId": null,
      "priceAmount": 2500.00,
      "proposedStartUtc": "2026-11-20T10:00:00Z",
      "proposedEndUtc": "2026-11-20T12:00:00Z",
      "scopeDescription": "Replace connector and install Teflon seal",
      "status": "Pending",
      "resolvedByUserId": null,
      "resolvedAtUtc": null,
      "createdAtUtc": "2026-11-15T09:40:00Z"
    }
  ],
  "job": null
}
```

---

#### `POST /api/requests/{id}/cancel`
Cancels an open or negotiating service request. Only the customer who created the request can cancel it. Closes any pending offer.

- **Success Response (200 OK):**
```json
{
  "message": "Request #1052 has been cancelled successfully."
}
```

---

### 3.2 Offers & Negotiation (`/api/offers`)

#### `POST /api/requests/{requestId}/offers`
Submits an initial offer from the provider. Transitions request from `Open` to `Negotiating`.

- **Request Body:**
```json
{
  "priceAmount": 2500.00,
  "proposedStartUtc": "2026-11-20T10:00:00Z",
  "proposedEndUtc": "2026-11-20T12:00:00Z",
  "scopeDescription": "Replace connector pipe and install Teflon seal"
}
```

- **Success Response (201 Created):**
```json
{
  "offerId": 301,
  "requestId": 1052,
  "status": "Pending",
  "message": "Offer submitted successfully."
}
```

---

#### `POST /api/offers/{id}/counter`
Counters a pending offer. Only the recipient (other party) may submit a counter-offer.

- **Request Body:**
```json
{
  "priceAmount": 2200.00,
  "proposedStartUtc": "2026-11-20T11:00:00Z",
  "proposedEndUtc": "2026-11-20T13:00:00Z",
  "scopeDescription": "Can we start at 11:00 AM for 2200 PKR?"
}
```

- **Success Response (201 Created):**
```json
{
  "offerId": 302,
  "parentOfferId": 301,
  "status": "Pending",
  "message": "Counter-offer submitted successfully."
}
```

---

#### `POST /api/offers/{id}/accept`
Accepts a pending offer and creates a booked Job. **Concurrency-Safe transaction.**

- **Success Response (200 OK):**
```json
{
  "jobId": 501,
  "status": "Accepted",
  "message": "Offer accepted and job booked successfully."
}
```

- **Conflict Responses (409 Conflict):**
```json
{
  "error": "DoubleBooking",
  "message": "The provider already has an accepted or in-progress job scheduled during this time window."
}
```
or
```json
{
  "error": "ConcurrencyConflict",
  "message": "Offer is in 'Accepted' state and cannot be accepted."
}
```

---

#### `POST /api/offers/{id}/reject`
Rejects a pending offer. If no other pending offer exists, request reverts to `Open`.

- **Success Response (200 OK):**
```json
{
  "message": "Offer #301 has been rejected."
}
```

---

#### `POST /api/offers/{id}/withdraw`
Withdraws a pending offer by its original creator. If withdrawn, request reverts to `Open`.

- **Success Response (200 OK):**
```json
{
  "message": "Offer #301 has been withdrawn."
}
```

---

### Job list screens

There is intentionally no standalone `GET /api/jobs` collection endpoint in the current API. The customer and provider request-list responses already include `jobId` and `jobStatus`. A Jobs screen should use the corresponding paginated request endpoint (`GET /api/requests/my-requests` or `GET /api/requests/inbox`) and display entries where `jobId` is not null. Use `GET /api/requests/{id}` for full job details, including the job status history. Do not invent a `/api/jobs` list route.

### 3.3 Job Execution Lifecycle (`/api/jobs`)

#### `POST /api/jobs/{id}/start`
Transitions job status from `Accepted` to `InProgress`. Only the provider can start the job.

- **Success Response (200 OK):**
```json
{
  "jobId": 501,
  "status": "InProgress",
  "message": "Job has been started successfully."
}
```

---

#### `POST /api/jobs/{id}/complete`
Transitions job status from `InProgress` to `Completed`. Only the provider can complete the job.

- **Success Response (200 OK):**
```json
{
  "jobId": 501,
  "status": "Completed",
  "message": "Job has been completed successfully."
}
```

---

#### `POST /api/jobs/{id}/cancel`
Cancels an active job (`Accepted` or `InProgress`). Either customer or provider can cancel, but must provide an explanatory reason.

- **Request Body:**
```json
{
  "reason": "Unexpected water pipe burst required municipal water shutdown."
}
```

- **Success Response (200 OK):**
```json
{
  "jobId": 501,
  "status": "Cancelled",
  "message": "Job has been cancelled."
}
```

---

## 4. Error Responses Matrix

| HTTP Status | Error Type | Cause |
|---|---|---|
| `400 Bad Request` | `ValidationError` | Missing required fields, end time before start time, negative prices. |
| `400 Bad Request` | `IllegalTransition` | State machine invariant violation (e.g. starting a Completed job). |
| `400 Bad Request` | `InvalidOperation` | Attempting to accept or reject own offer. |
| `401 Unauthorized`| `Unauthorized` | Missing or invalid authentication cookie / bearer token. |
| `403 Forbidden`   | `Forbidden` | User is not an authorized participant in the request or job. |
| `404 Not Found`   | `NotFound` | Requested resource (request, offer, or job) does not exist. |
| `409 Conflict`    | `DoubleBooking` | Provider is already booked for an overlapping time window. |
| `409 Conflict`    | `ConcurrencyConflict`| Offer was already accepted or resolved in a concurrent race. |
| `500 Server Error`| `ServerError` | Unhandled database or system exception. |
