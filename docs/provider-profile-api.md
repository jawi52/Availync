# Provider Profile API

Base path: `/api/provider/profile`.

All routes require an authenticated user who satisfies the `VerifiedActiveUser` authorization policy. The profile is scoped to the authenticated user; clients do not supply a provider user ID.

## Read my provider profile

`GET /api/provider/profile`

Returns the current user's saved provider profile, including its moderation/activation status and editable profile fields.

Example response:

```json
{
  "providerUserId": 45,
  "profileStatus": "Draft",
  "bio": "Experienced service provider.",
  "claimedExperienceYears": 5,
  "areaId": 12,
  "areaName": "Example Area",
  "addressText": "Example address",
  "latitude": 31.5204,
  "longitude": 74.3587,
  "serviceRadiusKm": 10,
  "createdAtUtc": "2026-01-01T12:00:00Z",
  "updatedAtUtc": "2026-01-02T12:00:00Z"
}
```

Returns `404 Not Found` when the authenticated user has not created a provider profile yet. Returns `401 Unauthorized` when the user is not authenticated or does not satisfy the verified-active-user policy.

## Save my provider profile

`PUT /api/provider/profile`

Accepts the existing `ProviderProfileRequest` body and returns the resulting `profileStatus`. The read endpoint returns the saved data so the provider dashboard can display and edit the current profile without relying on the public profile endpoint (which only exposes active profiles).
