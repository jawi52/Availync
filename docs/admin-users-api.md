# Admin Users API

## `GET /api/admin/users`

Requires the `Admin` authorization policy. Returns a paginated list of accounts for the admin user-management screen.

Query parameters:

| Parameter | Default | Behavior |
|---|---:|---|
| `page` | 1 | Normalized to 1 or greater. |
| `pageSize` | 20 | Normalized to 1–100. |
| `search` | — | Optional substring search across display name and email; maximum 100 characters. |
| `isActive` | — | Optional `true`/`false` account-active filter. |
| `emailConfirmed` | — | Optional `true`/`false` email-confirmation filter. |

The paged response includes `items`, `totalCount`, `page`, and `pageSize`. Each user item includes ID, display name, email, roles, active status, email-confirmation status, and account creation time.

Existing account operations remain:

- `POST /api/admin/users/{id}/deactivate`
- `POST /api/admin/users/{id}/reactivate`

The list endpoint returns only the current account directory; it does not expose password hashes, security stamps, or other Identity internals.
