# Authentication API (Google OAuth phase)

All routes are under `/api/auth`. Browser authentication uses ASP.NET Core Identity cookies. Email/password registration, email confirmation, resend confirmation, and email password recovery are intentionally disabled; they return `410 Gone`. No email sender is registered.

## Active routes

| Method | Route | Purpose |
|---|---|---|
| GET | `/api/auth/google/start?returnOrigin=<exact-allowed-origin>` | Starts Google OAuth after validating the requested frontend origin against `Frontend:AllowedOrigins` |
| POST | `/api/auth/google` | JSON-based legacy start endpoint; requires `{ "acceptTerms": true, "returnOrigin": "<exact-allowed-origin>" }` |
| GET | `/api/auth/google-callback` | Completes account creation/sign-in and redirects to the exact allowlisted frontend origin captured before OAuth |
| GET | `/api/auth/csrf` | Issues an antiforgery request token |
| GET | `/api/auth/me` | Returns authenticated user, roles, and provider-profile flag |
| POST | `/api/auth/logout` | Signs out; requires the antiforgery token in `X-XSRF-TOKEN` |

## Google account behavior

New Google accounts require a verified Google email and are created as active, email-confirmed `Customer` users. A Google external-login key is stored in the existing ASP.NET Identity login table. Existing accounts with the same email are not silently linked; callback status `account_exists_link_required` is returned. A secure authenticated account-linking workflow is not included in this phase.

Set `Authentication__Google__ClientId` and `Authentication__Google__ClientSecret` through environment variables or a secret manager. For a split user/admin deployment, configure exact entries in `Frontend__AllowedOrigins__0`, `Frontend__AllowedOrigins__1`, and so on. The browser supplies its own origin to `/api/auth/google/start`; the API accepts it only when it exactly matches this allowlist. Register the API callback URI `https://<API hostname>/api/auth/google-callback` in Google Cloud Console. For apps on separate subdomains of the same domain, set `Authentication__CookieDomain` to the shared parent domain (for example `.availync.com`) so the HttpOnly authentication cookie is sent to the API from both frontends.

## Disabled email routes

These routes return `410 Gone` with a message to use Google sign-in:

- `POST /api/auth/register`
- `POST /api/auth/login`
- `POST /api/auth/confirm-email`
- `POST /api/auth/resend-confirmation`
- `POST /api/auth/forgot-password`
- `POST /api/auth/reset-password`

## Cookies and antiforgery

Call `GET /api/auth/csrf` with credentials before unsafe requests, then submit the returned `requestToken` in the header named by `headerName` (currently `X-XSRF-TOKEN`). Include browser credentials for API calls that use the authentication cookie. Production requires HTTPS; application and antiforgery cookies are Secure, HttpOnly, and SameSite=None. The application cookie can use the optional `Authentication:CookieDomain` setting for a deliberate shared-subdomain deployment. Local development uses SameSite=Lax and request-sensitive Secure settings for localhost.

## Admin user management

The `Admin` role is created at startup. To bootstrap an administrator under Google-only authentication, set `AdminSeed__Email` to the exact Gmail or Google Workspace email intended to receive admin access. A verified Google sign-in from that exact address receives the `Admin` role; an existing active account at that address can be linked during this explicit bootstrap. Do not expose or let users modify this setting. There is no local password-based admin login in this phase.

All routes below require the `Admin` authorization policy.

### List users

`GET /api/admin/users`

Query parameters:

| Parameter | Default | Behavior |
|---|---:|---|
| `page` | 1 | Values below 1 are normalized to 1. |
| `pageSize` | 20 | Normalized to 1–100. |
| `search` | — | Optional substring search across display name and email; maximum 100 characters. |
| `isActive` | — | Optional `true`/`false` filter. |
| `emailConfirmed` | — | Optional `true`/`false` filter. |

Results are ordered by creation time descending, then user ID descending. The response includes only fields needed for administration; it does not expose password hashes, security stamps, or other Identity internals.

Example response:

```json
{
  "items": [
    {
      "id": 123,
      "displayName": "Example User",
      "email": "person@example.com",
      "roles": ["Customer"],
      "isActive": true,
      "emailConfirmed": true,
      "createdAtUtc": "2026-01-01T12:00:00Z"
    }
  ],
  "totalCount": 1,
  "page": 1,
  "pageSize": 20
}
```

### Deactivate and reactivate

- `POST /api/admin/users/{id}/deactivate`
- `POST /api/admin/users/{id}/reactivate`

Both return `204 No Content` on success and `404 Not Found` when the account cannot be found or updated.
