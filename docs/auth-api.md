# Availync Authentication, Role Provisioning & Admin Security API

All routes live under `/api/auth` (standard users & providers) and `/api/admin/auth` / `/api/admin/users` (administrators). Browser authentication uses ASP.NET Core Identity cookies (`availync.auth`) protected by antiforgery tokens (`availync.csrf` + `X-XSRF-TOKEN`).

---

## 1. Public & Authenticated Customer/Provider Routes (`/api/auth`)

| Method | Route | Purpose |
|---|---|---|
| GET | `/api/auth/csrf` | Issues an antiforgery cookie and request token (`requestToken`, `headerName`). |
| POST | `/api/auth/register` | Creates an email/password `Customer` account (`acceptTerms: true` required, min 10-char password). When `Authentication:RequireVerifiedEmailOtpOnRegister=true`, issues a 6-digit email verification OTP (`verificationRequired: true`) and activates upon verification; otherwise signs in and emails Welcome. Rolls back on role assignment failure. |
| POST | `/api/auth/otp/verify-email` | Verifies the 6-digit email verification OTP, confirms email, signs user in, and dispatches Welcome email. |
| POST | `/api/auth/otp/resend-verification` | Anti-enumeration resend endpoint (`202 Accepted`) with 60s cooldown for active unverified accounts. |
| POST | `/api/auth/otp/login/request` | Requests a passwordless 6-digit login OTP for confirmed non-Admin accounts (`202 Accepted`, anti-enumeration). |
| POST | `/api/auth/otp/login/verify` | Verifies single-use login OTP (locking on repeated failures, blocking Admin accounts with `403 admin_portal_required`), signs in, and sends security login alert. |
| POST | `/api/auth/login` | Email/password sign-in with lockout (`403 email_verification_required` if unconfirmed; `403 admin_portal_required` for Admins) and security alert dispatch. |
| POST | `/api/auth/email/change-request` | Authenticated request verifying current password (if set) and emailing a 6-digit OTP to the proposed new email address. |
| POST | `/api/auth/email/change-confirm` | Verifies the `EmailChange` OTP, updates email/username/security stamp, refreshes cookie, and alerts the previous email address. |
| GET | `/api/auth/google/start?returnOrigin=...&acceptTerms=...` | Starts Google OAuth challenge after exact `Frontend:AllowedOrigins` validation (`acceptTerms` defaults to `false`). |
| POST | `/api/auth/google` | JSON start endpoint for Google OAuth; requires `acceptTerms: true` and an exact allowed `returnOrigin`. |
| GET | `/api/auth/google-callback` | Verifies authoritative Google email & explicit terms acceptance, links existing Google login, prevents unauthenticated account takeover on existing emails (`account_exists_link_required`), blocks Admin login (`admin_portal_required`), assigns `Customer` role on new accounts, records consent version in `UserConsentLogs` (when present), sends Welcome or login alert email, and signs in. |
| GET | `/api/auth/me` | Returns authenticated user ID, name, email, roles, `hasProviderProfile`, `hasPassword`, `twoFactorEnabled`, `termsAcceptedAtUtc`, `acceptedTermsVersion`, `currentTermsVersion`, and `requiresTermsAcceptance`. Enforces `amr=mfa` if user holds `Admin`. |
| POST | `/api/auth/set-password` | Allows Google-only authenticated users to set an Availync password so both sign-in methods work, and sends password-updated confirmation email. |
| POST | `/api/auth/accept-terms` | Records explicit re-acceptance of `AuthConstants.CurrentTermsVersion` (`2026-12`). |
| POST | `/api/auth/logout` | Signs out current session cleanly. |

Password recovery endpoints live under `PasswordResetController` (`POST /api/auth/forgot-password`, `POST /api/auth/reset-password`, `POST /api/auth/password-reset/otp`), issuing both a reset link and a 6-digit OTP via `IAvailyncEmailService` (`Smtp` with MailKit STARTTLS for Brevo, `Console` in dev, or `Disabled`), and sending a password-updated confirmation email upon completion.

---

## 2. Provider Onboarding & Activation Authorization

- **`AuthPolicies.ProviderOnboarding`**: requires a verified active user AND a non-suspended `ProviderProfiles` row (`Draft` or `Active`). Used by profile setup, listing creation (`ProviderListingsController`), portfolio, and availability configuration (`AvailabilityController`) so Draft providers can finish onboarding without circular authorization blockers.
- **`AuthPolicies.Provider`**: requires `Active` provider status (`provider_profiles.profile_status = 'Active'`), enforced on active marketplace operations such as submitting offers (`OffersController`) and starting/completing jobs (`JobsController`).

---

## 3. Controlled Role & Admin Provisioning (No Silent Startup Writes)

Automatic startup database writes are disabled by default (`Database:EnableStartupInitialization = false`, `AdminSeed:EnableStartupProvisioning = false`):

1. **Fresh installation role provisioning:** Execute reviewed script `db/schema/011_controlled_role_provisioning.sql` once to idempotently insert `Customer`, `Provider`, and `Admin` rows into `AspNetRoles`. Existing users and roles are never modified.
2. **Initial Administrator provisioning:** Never happens via ordinary email registration, email matching, or Google OAuth. Provision an initial administrator only through explicit offline DBA tooling or a one-time controlled startup flag (`AdminSeed:EnableStartupProvisioning=true` paired with `AdminSeed:Email` and `AdminSeed:InitialPassword`) in a controlled environment. Matching an existing non-admin email refuses automatic elevation.
3. **Provider role assignment:** Saving a valid provider profile via `POST /api/provider/profile` assigns the `Provider` role and fails explicitly if `AspNetRoles` has not been provisioned.

---

## 4. Dedicated Administrator Portal & Mandatory TOTP MFA (`/admin/login`)

- `POST /api/admin/auth/login` verifies password (with lockout on failures), checks `Admin` role (returning `403 forbidden_not_admin` and recording `AdminAuditLogs` for ordinary users/providers), and requires TOTP MFA:
  - First-time Admin: returns `mfa_setup_required` + 10-minute `DataProtection` `setupToken` to complete `/api/admin/auth/mfa/setup` & `/mfa/confirm`, which issues 10 single-use recovery codes and grants `amr=mfa`.
  - Enrolled Admin: issues short-lived 2FA pending cookie and requires `POST /api/admin/auth/mfa/verify` (6-digit TOTP or single-use recovery code).
- **`AuthPolicies.Admin` (`LiveAdminHandler`)** verifies live `IsActive`, `EmailConfirmed`, `IsInRoleAsync("Admin")`, `GetTwoFactorEnabledAsync == true`, AND session claim `amr=mfa` on every admin request (`/api/admin/users`, `/api/admin/reviews/{id}/visibility`, `/api/admin/announcements`, `/api/admin/ai/*`, `/api/admin/audit-logs`).

---

## 5. Cookies & Antiforgery Configuration

- Call `GET /api/auth/csrf` before state-changing requests and send `X-XSRF-TOKEN`.
- Production enforces `Secure = Always`, `HttpOnly = true`, and `SameSite = None` (configurable `Authentication:CookieDomain` for cross-subdomain hosting). Development uses `SameSite=Lax` and `SameAsRequest`.
- Configure Google OAuth using `.NET User Secrets` locally or Azure Key Vault / ACA secret references in production:
  - `Authentication:Google:ClientId` (`Authentication__Google__ClientId`)
  - `Authentication:Google:ClientSecret` (`Authentication__Google__ClientSecret`)
  - `Frontend:BaseUrl` / `Frontend:AllowedOrigins:0`
