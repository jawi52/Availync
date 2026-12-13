# Availync Transactional Email & OTP Security Architecture

## 1. Brevo SMTP Configuration

Outbound transactional mail runs through `SmtpAuthEmailSender` (`MailKit.Net.Smtp.SmtpClient` with `SecureSocketOptions.StartTls`) wired to `IAvailyncEmailService`, `IEmailSender`, and `IPasswordResetEmailSender`.

- **Host:** `smtp-relay.brevo.com`
- **Port:** `587` (`Email:UseStartTls = true`)
- **Sender Identity:** `Availync <support@availync.app>` (`Email:FromName`, `Email:FromAddress`, `Email:ReplyToAddress`)
- **Credentials:** Passed via `Email:User` (Brevo SMTP login) and `Email:Password` (Brevo SMTP key) using `.env` locally (gitignored) or Azure Container Apps / Key Vault secrets in production. Startup throws immediately if `Email:Provider=Smtp` is enabled without required host, user, password, or from-address values.

## 2. Central Responsive Email Design System (`AvailyncEmailTemplates`)

All transactional messages share one responsive inline-styled HTML layout + plain-text alternative (`Availync <support@availync.app>` branding, XSS HTML encoding, zero localhost dependencies, zero broken image links):

1. Welcome after registration (`BuildWelcomeEmail`)
2. Email verification 6-digit OTP (`BuildEmailVerificationOtpEmail`)
3. Passwordless Email OTP sign-in (`BuildPasswordlessLoginOtpEmail`)
4. Password reset 6-digit OTP + secure reset link (`BuildPasswordResetEmail`)
5. Password updated security confirmation (`BuildPasswordChangedEmail`)
6. New email address verification OTP (`BuildEmailChangeOtpEmail`)
7. Old email address security alert after change (`BuildEmailChangedSecurityAlertEmail`)
8. New login & security alerts (`BuildSecurityAlertEmail`)
9. Customer request created (`NotificationOutboxWorker` → `NotificationEventTypes.RequestCreated`)
10. Offer received / accepted / counter-offered / rejected (`OfferReceived`, `OfferAccepted`, `OfferCountered`, `OfferRejected`)
11. Job cancelled or completed (`JobCancelled`, `JobCompleted`)
12. Important Admin announcements & account suspension/reactivation notices (`AdminAnnouncement`, `AccountSuspended`, `AccountReactivated`)

Direct customer–provider chat messages (`NewMessage`) are excluded from outbound email to prevent spam, and optional marketplace notification emails strictly honor `NotificationPreferences` via `NotificationOutboxWorker`. Transient SMTP failures log warnings without rolling back bookings, offers, or in-app notifications.

## 3. Cryptographically Secure OTP Handling (`OtpService`)

- Uses `RandomNumberGenerator.GetInt32(0, 1_000_000)` formatted as a 6-digit code.
- Stores only salted HMAC-SHA256 digests (`Salt` + `Otp:Pepper`), never plaintext OTPs in memory, storage, or logs.
- Enforces configurable expiry (default **5 minutes**), max verification attempts (**5**), resend cooldown (**60 seconds**), single-use atomic lock consumption, prior-OTP invalidation on reissue, and strict `(userId, email, purpose)` binding.
- Responses on `/api/auth/otp/resend-verification`, `/api/auth/otp/login/request`, and `/api/auth/forgot-password` return `202 Accepted` generic messages to prevent account enumeration.
- **Note on multi-instance scaling:** `OtpService` uses an in-memory store by default (`Otp:StoreMode=InMemory`), matching single-replica Azure Container Apps deployment (`maxReplicas=1`). Optional table schema `db/schema/012_auth_otp_codes.sql` is provided separately if distributed SQL persistence is later authorized.

## 4. Complete Environment Variable Inventory (Names Only)

| Name | Category | Purpose |
|---|---|---|
| `ASPNETCORE_ENVIRONMENT` | Runtime | Environment mode (`Development` / `Production`) |
| `ASPNETCORE_URLS` | Runtime | Kestrel listening URLs |
| `ConnectionStrings__DefaultConnection` | Database | SQL Server / Azure SQL connection string |
| `Database__EnableStartupInitialization` | Database | Must be `false` against external DBs |
| `AdminSeed__EnableStartupProvisioning` | Auth | Must stay `false` in normal operation |
| `Frontend__BaseUrl` | Frontend | Canonical frontend origin for links & OAuth |
| `Frontend__AllowedOrigins__0` | Frontend | Allowed CORS & OAuth redirect origin |
| `Authentication__RequireVerifiedEmailOtpOnRegister` | Auth / OTP | Require 6-digit email OTP verification on signup |
| `Authentication__Google__ClientId` | OAuth | Google Web OAuth Client ID |
| `Authentication__Google__ClientSecret` | OAuth | Google Web OAuth Client Secret (backend only) |
| `Authentication__CookieDomain` | Auth | Optional shared cookie domain |
| `Otp__StoreMode` | OTP | `InMemory` (default) |
| `Otp__ExpiryMinutes` | OTP | OTP validity window (default `5`) |
| `Otp__MaxVerificationAttempts` | OTP | Max failed attempts before invalidation (`5`) |
| `Otp__ResendCooldownSeconds` | OTP | Minimum seconds between resends (`60`) |
| `Otp__Pepper` | OTP | Server-side secret HMAC pepper for hashed OTP storage |
| `Email__Provider` | Email | `Smtp`, `Console` (dev only), or `Disabled` |
| `Email__Host` | Email | SMTP relay hostname (`smtp-relay.brevo.com`) |
| `Email__Port` | Email | SMTP port (`587`) |
| `Email__UseStartTls` | Email | Require STARTTLS (`true`) |
| `Email__User` | Email | SMTP login username |
| `Email__Password` | Email | SMTP key / password (backend secret) |
| `Email__FromAddress` | Email | Verified sender email (`support@availync.app`) |
| `Email__FromName` | Email | Sender display name (`Availync`) |
| `Email__ReplyToAddress` | Email | Reply-to support email |
| `Email__SendLoginAlerts` | Email | Dispatch non-blocking sign-in security alerts (`true`) |
| `AI__PreferredProvider` | AI | `Gemini` (primary) or `Groq` (manual selection) |
| `AI__AutoFallbackEnabled` | AI | Auto-fallback to Groq on recoverable failures (`true`) |
| `AI__MaxRetries` | AI | Bounded per-provider retry count |
| `AI__CircuitBreakerSeconds` | AI | Cooldown window after provider failures |
| `AI__Gemini__ApiKey` | AI | Google Gemini API key (backend secret) |
| `AI__Gemini__Model` | AI | Gemini model ID (`gemini-3.1-flash-lite`) |
| `AI__Gemini__BaseUrl` | AI | Gemini REST base URL |
| `AI__Gemini__InputCostPer1MTokensUsd` | AI | Gemini input cost rate for spend tracking |
| `AI__Gemini__OutputCostPer1MTokensUsd` | AI | Gemini output cost rate for spend tracking |
| `AI__Groq__ApiKey` | AI | Groq Cloud API key (backend secret) |
| `AI__Groq__Model` | AI | Groq model ID (`openai/gpt-oss-120b`) |
| `AI__Groq__BaseUrl` | AI | Groq OpenAI-compatible base URL |
| `AI__Groq__InputCostPer1MTokensUsd` | AI | Groq input cost rate for spend tracking |
| `AI__Groq__OutputCostPer1MTokensUsd` | AI | Groq output cost rate for spend tracking |
| `AI__UsageStore__Mode` | AI | `InMemory` or `SqlServer` (requires script `010`) |
| `AI__Budget__DailyTokenBudget` | AI | Daily token ceiling |
| `AI__Budget__MonthlyTokenBudget` | AI | Monthly token ceiling |
| `AI__Budget__DailySpendLimitUsd` | AI | Daily USD hard stop |
| `AI__Budget__MonthlySpendLimitUsd` | AI | Monthly USD hard stop |
| `AI__Budget__HardStopOnBudgetExceeded` | AI | Enforce strict budget stops (`true`) |
| `Routing__OsrmBaseUrl` | Maps | OSRM routing endpoint or empty for Haversine fallback |
