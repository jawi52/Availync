# Availync Local Development & Azure Container Apps Deployment Guide

## 1. Local Development Setup

### Prerequisites
- .NET 10 SDK (`dotnet`)
- Node.js 22+ & npm
- Local isolated SQL Server Express / LocalDB test instance (never point local dev or tests at the external production Azure SQL DB)
- Python 3.11+ (optional, for `import_pakistan_locations.py`)

### Backend Secrets (`.NET User Secrets` — Never Commit Credentials)
```powershell
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=localhost\SQLEXPRESS;Database=availync_test;Trusted_Connection=True;TrustServerCertificate=True;" --project backend/Availync.Api/Availync.Api.csproj
dotnet user-secrets set "Authentication:Google:ClientId" "<YOUR_GOOGLE_CLIENT_ID>" --project backend/Availync.Api/Availync.Api.csproj
dotnet user-secrets set "Authentication:Google:ClientSecret" "<YOUR_GOOGLE_CLIENT_SECRET>" --project backend/Availync.Api/Availync.Api.csproj
dotnet user-secrets set "AI:Gemini:ApiKey" "<YOUR_GEMINI_API_KEY>" --project backend/Availync.Api/Availync.Api.csproj
dotnet user-secrets set "AI:Groq:ApiKey" "<YOUR_GROQ_API_KEY>" --project backend/Availync.Api/Availync.Api.csproj
dotnet user-secrets set "Email:Provider" "Smtp" --project backend/Availync.Api/Availync.Api.csproj
dotnet user-secrets set "Email:Host" "smtp-relay.brevo.com" --project backend/Availync.Api/Availync.Api.csproj
dotnet user-secrets set "Email:User" "<YOUR_BREVO_SMTP_LOGIN>" --project backend/Availync.Api/Availync.Api.csproj
dotnet user-secrets set "Email:Password" "<YOUR_BREVO_SMTP_KEY>" --project backend/Availync.Api/Availync.Api.csproj
```
Alternatively, copy `.env.example` to `.env` at the repository root or inside `backend/Availync.Api/`; `Program.cs` loads `.env` automatically in development before environment overrides.

Google Cloud Console OAuth 2.0 Web Application settings (local):
- **Authorized JavaScript origin:** `http://localhost:5173`
- **Authorized redirect URI:** `http://localhost:5002/signin-google`

---

## 2. Production Packaging Architecture (Azure Container Apps)

`Dockerfile` packages the compiled Vite + React frontend (`frontend/dist`) directly inside `Availync.Api/wwwroot` as a single same-origin ASP.NET Core `.NET 10` container listening on port `8080`.

Why single container for ACA:
- **Zero cross-origin cookie headaches:** Same-origin `availync.auth` (HttpOnly) & `availync.csrf` cookies work seamlessly under HTTPS without managing third-party cookie blockers.
- **Cost efficiency:** Single Azure Container Apps Consumption app (~$0–$10/mo under student traffic), paired with the pre-existing external Azure SQL database.
- **Single-replica note:** Until shared distributed state (e.g., Redis or SQL-backed store) replaces the in-memory `SlidingWindowAiRateLimiter` and `AssistantConversationStore`, run **ACA scaling with `minReplicas: 1` (or `0`) and `maxReplicas: 1`** so per-IP/global AI rate limits, assistant conversation histories, and concurrent budget reservations remain consistent across requests, and enable `AI__UsageStore__Mode=SqlServer` after `010_ai_usage_ledger.sql` is applied so daily/monthly spend survives container restarts.
- **Distributed state plan before scaling `maxReplicas > 1`:**
  1. Back `IAiRateLimiter` (`SlidingWindowAiRateLimiter`) with Redis (`IDistributedCache`/Lua sliding window) or a SQL Server fixed-window table.
  2. Back `AssistantConversationStore` with Redis TTL entries or a SQL conversation table keyed by guest/user session ID.
  3. Keep `AI__UsageStore__Mode=SqlServer` and `Otp__StoreMode=SqlServer` (already durable).

---

## 3. Required Production Environment Variables & Secrets (ACA / Key Vault)

| Variable Name | Secret? | Example / Value | Notes |
|---|---|---|---|
| `ASPNETCORE_ENVIRONMENT` | No | `Production` | Enforces HSTS, `Secure=Always` cookies, and blocks startup DB init |
| `ConnectionStrings__DefaultConnection` | **Yes** | External Azure SQL conn string | Managed separately; **never commit or print** |
| `Frontend__BaseUrl` | No | `https://<app-hostname>` | Exact origin without trailing slash |
| `Frontend__AllowedOrigins__0` | No | `https://<app-hostname>` | Exact CORS & OAuth origin allowlist (no `*`) |
| `Authentication__Google__ClientId` | Secret/Config | `<Google OAuth Client ID>` | Must register `https://<app-hostname>/signin-google` in GCP Console |
| `Authentication__Google__ClientSecret` | **Yes** | `<Google OAuth Client Secret>` | Server-side only |
| `AI__PreferredProvider` | No | `Gemini` | `Gemini` (primary) or `Groq` |
| `AI__AutoFallbackEnabled` | No | `true` | Automatic fallback to Groq Cloud on recoverable failures |
| `AI__Gemini__ApiKey` | **Yes** | `<Gemini API Key>` | Server-side only |
| `AI__Groq__ApiKey` | **Yes** | `<Groq Cloud API Key>` | Server-side only |
| `AI__Groq__Model` | No | `openai/gpt-oss-120b` | Default Groq fallback model |
| `Email__Provider` | No | `Smtp` | `Smtp` (Brevo), `Console` (dev only), or `Disabled` |
| `Email__Host` | No | `smtp-relay.brevo.com` | Brevo SMTP host |
| `Email__Port` | No | `587` | STARTTLS port |
| `Email__UseStartTls` | No | `true` | Enforce TLS upgrade |
| `Email__User` | **Yes/Config** | `<Brevo SMTP login>` | Verified Brevo SMTP login identity |
| `Email__Password` | **Yes** | `<Brevo SMTP key>` | Server-side secret only |
| `Email__FromAddress` | No | `support@availync.app` | Verified sender domain/address |
| `Authentication__RequireVerifiedEmailOtpOnRegister` | No | `true` | Enforces 6-digit email verification OTP on email signup |
| `Otp__Pepper` | **Yes** | `<Random 32+ char secret>` | Server-side HMAC-SHA256 OTP hashing pepper |
| `AI__UsageStore__Mode` | No | `SqlServer` (once `010` applied) or `InMemory` | Enables persistent `dbo.AiUsageLedger` reconstruction |
| `AI__Budget__DailySpendLimitUsd` | No | `5.00` | Configurable daily hard stop in USD |
| `AI__Budget__MonthlySpendLimitUsd` | No | `50.00` | Configurable monthly hard stop in USD |
| `Routing__OsrmBaseUrl` | No | Self-hosted OSRM URL or empty | Avoid demo `router.project-osrm.org` for production SLAs |
| `Database__EnableStartupInitialization` | No | `false` | Must stay `false`; startup performs read-only check only |
| `AdminSeed__EnableStartupProvisioning` | No | `false` | Must stay `false`; provision roles via `011` and admins manually |

---

## 4. Health Probes, CI/CD Workflows & Rollback

- **Liveness probe:** `GET /api/health/live` (HTTP 200 without touching SQL Server, allowing Azure SQL Serverless to auto-pause when idle).
- **Readiness check:** `GET /api/health/db` (executes `SELECT 1`, returns 503 if SQL unavailable).
- **CI Verification (`.github/workflows/ci.yml`):** Runs automatically on PR/push for .NET build/tests, ESLint, Vitest, Vite build, and Docker image build validation (`push: false`).
- **Manual Deployment (`.github/workflows/deploy-azure-v2.yml`):** Triggers **only** via `workflow_dispatch` with explicit `confirm_deploy=DEPLOY` confirmation, targeting **`availync-prod-app-v2`** in environment **`availync-prod-wp-env`**. Azure login uses GitHub OIDC variables `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, and `AZURE_SUBSCRIPTION_ID`; no Azure client secret is required. Configure protected GitHub environment variables and a federated credential for the pre-existing Azure identity. Never executes SQL migrations or seeding.
- **Rollback:** Re-point the Container App revision or run `az containerapp update --name availync-prod-app-v2 --image ghcr.io/<owner>/availync:<previous-sha>` via GitHub Actions revision history / Azure Portal.

---

## 5. Schema Script Inventory (`000`–`015`) & External Pre-Deployment Actions

Before rolling out a new revision to a fresh or lagging database, review and apply the applicable forward-only scripts in order (`sqlcmd -I`):
- `000_create_schema_scripts.sql` — `SchemaScripts` tracking table.
- `001_identity.sql` — ASP.NET Core Identity tables (`int` keys + custom user columns).
- `002_create_areas_and_provider_profiles.sql` — `Areas` and `ProviderProfiles`.
- `003_create_catalogue.sql` — `ServiceCategories`, `Skills`, `CategorySkills`, `ProviderServices`, `ProviderServiceSkills`.
- `004_create_availability_and_portfolio.sql` — `ProviderAvailabilityRules`, `ProviderAvailabilityExceptions`, `PortfolioItems`.
- `005_create_requests_offers_jobs_reviews.sql` — `ServiceRequests`, `RequestOffers`, `Jobs`, `JobStatusHistory`, `Reviews`, `vw_ProviderStats`.
- `006_seed_reference_data.sql` — Baseline category/skill/area reference seed.
- `007_create_notifications_and_messaging.sql` — `Notifications`, `NotificationPreferences`, `NotificationOutbox`, `Conversations`, `Messages`, `ConversationReports`.
- `008_location_catalogue_snapshots_and_announcements.sql` — `LocationImportBatches`, `Locations`, `LocationAlternateNames`, `JobDestinationSnapshots`, `AdminAnnouncements`, `AdminAnnouncementDeliveries`, `AdminAuditLogs`.
- `009_user_consent_logs.sql` — `UserConsentLogs`.
- `010_ai_usage_ledger.sql` — `AiUsageLedger`.
- `011_controlled_role_provisioning.sql` — Controlled role provisioning (`Admin`/`Customer`/`Provider`).
- `012_auth_otp_codes.sql` — `AuthOtpCodes`.
- `013_admin_ai_runtime_settings.sql` — `AdminAiRuntimeSettings`.
- `014_complete_schema005_and_tracking.sql` — Schema 005 completion/tracking guard & `TR_JobStatusHistory_AppendOnly`.
- `015_create_service_inspections.sql` — `ServiceInspections`, `InspectionStatusHistory`, `TR_InspectionStatusHistory_AppendOnly`, `RequestOffers` credit columns, and `CK_Notifications_entity` update allowing `'Inspection'`.

Remaining owner-controlled external actions:
1. Supply production secrets (`Authentication:Google:ClientSecret`, `AI:Gemini:ApiKey`, `AI:Groq:ApiKey`, `Email:User`/`Email:Password`, `Otp:Pepper`) in Azure Key Vault (`availync-prod-kv-9262`).
2. Verify Container App **`availync-prod-app-v2`** in **`availync-prod-wp-env`**, GitHub OIDC variables (`AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`) and federated credentials, and register the production `/signin-google` redirect URI in Google Cloud Console.
3. Optional: configure a managed/self-hosted OSRM endpoint in `Routing__OsrmBaseUrl` if turn-by-turn road routing is desired in production; otherwise leave empty to use the clearly labelled `HaversineFallback`.
