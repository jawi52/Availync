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
- **Single-replica note:** Until shared distributed counters (Redis/SQL distributed lock) are added for `SlidingWindowAiRateLimiter`, run **ACA scaling with `minReplicas: 1` (or `0`) and `maxReplicas: 1`** so per-IP/global AI rate limits & concurrent budget reservations remain consistent across requests, and enable `AI__UsageStore__Mode=SqlServer` after `010_ai_usage_ledger.sql` is applied so daily/monthly spend survives container restarts.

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
- **Manual Deployment (`.github/workflows/deploy-azure.yml`):** Triggers **only** via `workflow_dispatch` with explicit `confirm_deploy=DEPLOY` confirmation. Azure login uses GitHub OIDC variables `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, and `AZURE_SUBSCRIPTION_ID`; no Azure client secret is required. Configure protected GitHub environment variables and a federated credential for the pre-existing Azure identity. Never executes SQL migrations or seeding.
- **Rollback:** Re-point the Container App revision or run `az containerapp update --image ghcr.io/<owner>/availync:<previous-sha>` via GitHub Actions revision history / Azure Portal.

---

## 5. External Pre-Deployment Blockers Remaining (Owner Action Required)

1. Authorize & review SQL scripts `008`, `009`, `010`, and (if needed on a fresh DB) `011` before running them on Azure SQL (see [DATABASE_COMPATIBILITY_AND_SCRIPTS.md](DATABASE_COMPATIBILITY_AND_SCRIPTS.md)).
2. Supply production `Authentication:Google:ClientSecret`, `AI:Gemini:ApiKey`, `AI:Groq:ApiKey`, and `Email:User`/`Email:Password` (Brevo SMTP) in Azure Container Apps secrets / Key Vault.
3. Configure pre-existing Azure Container Apps (for example `availync-app`), GitHub OIDC variables (`AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`) and federated credentials, and register the production `/signin-google` redirect URI in Google Cloud Console.
4. Decide on self-hosted OSRM URL vs `HaversineFallback` for production directions.
