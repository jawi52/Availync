Reviews API
The reviews API lets a customer review a completed job, lets anyone view a provider's visible reviews, and lets an administrator hide or restore a review.

Base path: /api
1. Submit a review
POST /api/jobs/{jobId}/review

Requires an authenticated user who satisfies the VerifiedActiveUser authorization policy. The user must be the customer associated with the job.
Request body
{
  "rating": 5,
  "comment": "Excellent work."
}
- rating — required integer from 1 through 5.
- comment — optional string or null; maximum length is 2,000 characters. Blank comments are stored as null.
Success
Returns 201 Created.

Location points to /api/providers/{providerUserId}/reviews.
{
  "reviewId": 123,
  "providerUserId": 45
}
After creating a review, the API refreshes the provider's search index entry.
Errors
Status	Meaning
400 Bad Request	Rating is outside 1–5, comment exceeds 2,000 characters, job is not completed, or another review rule is violated.
401 Unauthorized	User is not authenticated or does not satisfy authentication requirements.
403 Forbidden	Authenticated user is not the customer who booked the job.
404 Not Found	Job does not exist.
409 Conflict	The job has already been reviewed.


The database enforces one review per job. Reviews are not deleted as part of the review workflow.
2. Get a provider's reviews
GET /api/providers/{providerUserId}/reviews

This endpoint allows anonymous access. Only reviews whose visibility is Visible are returned. Results are ordered newest first, with review ID as a deterministic secondary sort.
Query parameters
Parameter	Default	Behavior
page	1	Values below 1 are normalized to 1.
pageSize	20	Normalized to a range of 1–100.


Example:

GET /api/providers/45/reviews?page=1&pageSize=20
Success
Returns 200 OK.
{
  "items": [
    {
      "reviewId": 123,
      "jobId": 456,
      "providerUserId": 45,
      "customerUserId": 78,
      "customerName": "Customer Name",
      "rating": 5,
      "comment": "Excellent work.",
      "createdAtUtc": "2026-01-01T12:00:00"
    }
  ],
  "totalCount": 1,
  "page": 1,
  "pageSize": 20
}
totalCount counts visible reviews for the provider, not just the items on the current page. items may be empty when the page is beyond the available results or the provider has no visible reviews.
3. List reviews for moderation (admin)
GET /api/admin/reviews

Requires the Admin authorization policy. Returns all reviews, including hidden reviews, with provider and customer identity fields for the moderation table.

Query parameters:

| Parameter | Default | Behavior |
|---|---:|---|
| `page` | 1 | Values below 1 are normalized to 1. |
| `pageSize` | 20 | Normalized to 1–100. |
| `visibility` | — | Optional `Visible` or `Hidden` filter. |
| `search` | — | Optional substring search across customer name, provider name, and comment; maximum 100 characters. |

The response uses the standard paged shape (`items`, `totalCount`, `page`, `pageSize`). Each item includes `reviewId`, `jobId`, provider/customer IDs and names, rating, comment, visibility, and creation time. Results are ordered newest first, then by review ID descending.

4. Hide or restore a review (admin)
PATCH /api/admin/reviews/{reviewId}/visibility

Requires the Admin authorization policy.
Request body
To hide a review:
{
  "visible": false
}
To restore a hidden review:
{
  "visible": true
}
Success
Returns 200 OK with the updated visibility result.
{
  "reviewId": 123,
  "providerUserId": 45,
  "visibility": "Hidden"
}
The API refreshes the provider's search index entry after a visibility change. Hidden reviews are excluded from the public review list and from visible-review rating statistics; restoring visibility includes them again.
Errors
Status	Meaning
401 Unauthorized	User is not authenticated.
403 Forbidden	User does not satisfy the Admin policy.
404 Not Found	Review does not exist.


Review rules
- A review is submitted for a job, not directly for a provider.
- Only the customer who booked the job can submit its review.
- The job must have status Completed.
- Rating must be from 1 to 5.
- A job can have only one review.
- Reviews start with visibility Visible.
- Administrators can change visibility to Hidden or Visible; the review is retained rather than deleted.
- Provider review listing and visible-review statistics exclude hidden reviews.