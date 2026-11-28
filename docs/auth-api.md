# Authentication API

All routes are under `/api/auth`. Authentication uses ASP.NET Core Identity cookies. POST requests pass the antiforgery token returned by `GET /api/auth/csrf` in the `X-XSRF-TOKEN` header.

## Existing routes

| Method | Route | Purpose |
|---|---|---|
| GET | `/api/auth/csrf` | Issue an antiforgery request token |
| POST | `/api/auth/register` | Register an account and send email confirmation |
| POST | `/api/auth/confirm-email` | Confirm an email using `userId` and token |
| POST | `/api/auth/resend-confirmation` | Resend confirmation instructions subject to cooldown |
| POST | `/api/auth/login` | Sign in with confirmed, active account |
| POST | `/api/auth/logout` | Sign out |
| GET | `/api/auth/me` | Return the authenticated user's profile summary |

## Forgot password

`POST /api/auth/forgot-password`

Request:

```json
{
  "email": "person@example.com"
}
```

Response: `202 Accepted`

```json
{
  "message": "If an eligible account exists, password-reset instructions will be sent."
}
```

The status and response body are identical for unknown, inactive, unconfirmed and eligible accounts. An eligible account is active and email-confirmed. A reset link is sent by the configured email provider.

## Reset password

`POST /api/auth/reset-password`

Request:

```json
{
  "userId": 123,
  "token": "URL_SAFE_IDENTITY_TOKEN",
  "newPassword": "a-new-password",
  "confirmPassword": "a-new-password"
}
```

Successful response: `200 OK`

```json
{
  "message": "Password reset successfully."
}
```

Invalid, expired, reused or password-policy-rejected token: `400 Bad Request` with a generic error message. The Identity password validators enforce the configured password rules. On success, the security stamp is refreshed so existing sessions on other devices are invalidated when their cookie is next checked.

## Limits and token lifetime

Both password-reset routes use a per-IP fixed-window rate limit of 5 requests per 15 minutes. The existing authentication policy also applies at controller level. The resend-confirmation route retains its per-email 60-second cooldown and existing authentication rate limit.

Password-reset and email-confirmation tokens use Identity's Data Protection token provider with a one-hour lifetime in this implementation. The reset token is invalidated after a successful reset through security-stamp rotation.

Email provider configuration is documented in [email-setup.md](email-setup.md).


## Admin user management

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
