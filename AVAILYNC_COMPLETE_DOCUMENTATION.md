# Availync Complete Technical Documentation

## 1. Project Overview

Availync is a Pakistan-focused local services marketplace built with ASP.NET Core .NET 10, Dapper, ASP.NET Core Identity, SQL Server/Azure SQL, React/Vite/Bootstrap, MapLibre/OpenStreetMap, Gemini primary AI, Groq fallback AI, and MailKit/Brevo SMTP.

The application separates identity persistence (EF Core Identity), marketplace persistence (Dapper), and search/ranking (the in-process DSA engine). It does not use an LLM to discover or rank providers.

## 2. Repository Structure

- `backend/Availync.Api` — HTTP API, authentication, AI, email, startup, and hosted services.
- `backend/Availync.Data` — Dapper marketplace repositories and SQL connection factory.
- `backend/Availync.Engine` — trie/index, spatial grid, availability, ranking, search, and team-building logic.
- `backend/Availync.Core` — shared core contracts and models.
- `backend/Availync.Identity` — ASP.NET Core Identity models and EF DbContext.
- `backend/Availync.Tests` — xUnit unit and integration tests.
- `frontend` — React/Vite customer, provider, admin, map, and messaging experience.
- `db/schema` — forward-only SQL schema scripts.
- `infrastructure/maps` — Pakistan location import and map/routing documentation.
- `.github/workflows` — CI and protected Azure deployment workflows.

## 3. Architecture Decisions

- Gemini is the primary AI provider and Groq is the fallback.
- NLP search interpretation produces validated structured parameters only. `SearchPipeline`, spatial/grid, availability, and ranking components choose providers.
- The support chatbot answers marketplace/support questions and never invokes NLP provider search or DSA provider discovery.
- Marketplace state machines, transactions, and authorization remain server-side.
- Maps use MapLibre and OpenStreetMap-compatible tiles. OSRM routing is optional and Haversine remains the fallback.
- Production startup is read-only and never creates or seeds the database automatically.

## 4. Running Locally

Prerequisites: .NET 10 SDK, Node.js 22+, npm, and an isolated local SQL Server/LocalDB instance.

```powershell
cd backend/Availync.Api
dotnet run

cd ../../frontend
npm ci
npm run dev
```

Use `.NET User Secrets` or a repository-root `.env` for local credentials. Never point local development at a teammate's or production database.

## 5. Backend Startup

`Program.cs` loads `.env`, environment variables, and appsettings. It registers forwarded headers, CORS, Identity, Dapper services, engine host, availability/catalogue, authentication, password reset, AI, health endpoints, and SPA fallback hosting.

Production startup validates:

- database connection configuration;
- exact HTTPS origins for CORS;
- production email configuration;
- SQL OTP pepper and schema mode;
- persistent Data Protection storage;
- allowed host and reverse-proxy configuration.

Startup database behavior is read-only. It never executes migration DDL or seed writes.

## 6. Authentication

Customer authentication uses ASP.NET Core Identity cookies and optional Google OAuth. Email/password accounts require verified email where configured. Passwordless login and registration verification use HMAC-SHA256 OTP records.

Admin authentication is separate. Administrators authenticate with credentials and TOTP MFA or recovery codes. The MFA setup token is time-limited and bound to user ID and security stamp. Live-admin authorization additionally requires role, active status, and MFA claim requirements.

Ordinary and Google OAuth registration cannot elevate users to Admin. Initial admin provisioning is opt-in and disabled by default.

## 7. OTP and Email

OTP values are generated with a cryptographic random generator and stored only as HMAC-SHA256 hashes with a random salt and stable pepper. Verification uses fixed-time comparison, expiration, failed attempts, cooldowns, and consumption state.

SQL OTP mode uses `dbo.AuthOtpCodes` and transaction/row locks for resend and verification atomicity. In-memory mode is for development/tests only.

Production email must use SMTP. Brevo SMTP is the intended provider. Console and Disabled senders are development-only. SMTP failures must not be reported as successful registration or verification delivery.

## 8. AI Architecture

### NLP Search

The NLP service normalizes English and Roman Urdu, applies rule dictionaries/regex/Trie/location validation, and calls Gemini then Groq only when structured extraction is required. Extracted parameters are validated against real catalogue/location data and passed into `SearchPipeline`.

### Support Chatbot

The support service maintains owner-isolated conversation state and answers platform/support questions through Gemini/Groq routing. It does not inject or call `INlpSearchService` and never attaches provider search results.

### Usage and Budgets

AI reservations and usage are tracked server-side. Authenticated usage uses the server-side user ID; anonymous usage uses a controlled guest/IP key. SQL usage mode stores day/month ledger records in `dbo.AiUsageLedger`.

## 9. AI Runtime Settings

`013_admin_ai_runtime_settings.sql` creates `dbo.AdminAiRuntimeSettings`. It stores provider preference, fallback mode, token budgets, spend limits, warning threshold, hard-stop mode, update time, and updater ID. Provider API keys are never stored in this table.

The admin update endpoint persists and validates settings before activating them in memory. Startup loads persisted settings and falls back to validated appsettings only when no row exists.

## 10. Database and Migrations

Scripts are reviewed, forward-only, and sequential:

`000`, `001`, `002`, `003`, `004`, `005`, `006`, `007`, `008`, `009`, `010`, `011`, `012`, `013`.

Migration rules:

- never execute automatically at startup;
- never drop existing tables or records;
- rerunning 010/012/013 must be safe and idempotent;
- scripts register their filename in `dbo.SchemaScripts` exactly once;
- startup performs read-only schema checks.

Required or conditional tables:

- `AiUsageLedger` for `AI:UsageStore:Mode=SqlServer`;
- `AuthOtpCodes` for `Otp:StoreMode=SqlServer`;
- `AdminAiRuntimeSettings` for persistent admin AI configuration.

## 11. Search and Marketplace

The search pipeline uses service indexes, tries, candidate intersection, uniform spatial grid, Haversine eligibility, availability rules, ranking weights, Top-K selection, and relaxation diagnosis. Providers are not selected by the AI provider.

Marketplace workflows include requests, offers, counteroffers, immutable destination snapshots, jobs, status history, reviews, notifications, messaging, and completion privacy clearing.

## 12. Maps and Routing

MapLibre renders OpenStreetMap-compatible tiles. Provider coordinates and location catalogue data come from SQL. Radius filtering remains in the search pipeline.

OSRM routing requires an explicitly configured base URL. Empty routing configuration or provider errors use a labeled Haversine fallback. Request cancellation is rethrown and never converted into fallback behavior.

## 13. Azure Deployment

The Docker image is a single-container ASP.NET Core deployment embedding the Vite production bundle. It listens on port 8080, uses a non-root app user, and exposes `/api/health/live` plus `/api/health/db`.

Production requires:

- Azure SQL connection string or managed identity SQL configuration;
- Key Vault secret references;
- managed identity for Key Vault and Blob Storage;
- Blob container URL for persistent Data Protection keys;
- SMTP configuration;
- Google OAuth credentials and callback origin;
- Gemini/Groq API keys;
- stable OTP pepper;
- protected GitHub OIDC variables and federated credential;
- GHCR publication permissions.

No Azure resource or database migration is created or executed from this repository.

## 14. Environment Variables

Core production variables:

- `ConnectionStrings__DefaultConnection`
- `AllowedHosts`
- `Frontend__BaseUrl`
- `Frontend__AllowedOrigins__0`
- `Authentication__Google__ClientId`
- `Authentication__Google__ClientSecret`
- `Email__Provider`, `Email__Host`, `Email__Port`, `Email__UseStartTls`, `Email__User`, `Email__Password`, `Email__FromAddress`
- `Otp__StoreMode`, `Otp__Pepper`
- `AI__UsageStore__Mode`
- `AI__PreferredProvider`, `AI__AutoFallbackEnabled`
- `AI__Gemini__ApiKey`, `AI__Groq__ApiKey`
- `DataProtection__BlobContainerUrl`, `DataProtection__KeyVaultKeyIdentifier`
- `Database__EnableStartupInitialization=false`
- `Routing__OsrmBaseUrl`

## 15. Testing

Run:

```powershell
dotnet restore Availync.slnx
dotnet build Availync.slnx -c Release --no-restore
dotnet test backend/Availync.Tests/Availync.Tests.csproj -c Release --no-build
npm --prefix frontend ci
npm --prefix frontend run lint
npm --prefix frontend test -- --run
npm --prefix frontend run build
```

SQL integration and E2E tests require an isolated SQL Server test environment and external credentials. Docker verification requires Docker or a compatible container runtime.

## 16. Security and Known Limitations

- Never deploy until SQL migrations and location import are reviewed and explicitly applied by an authorized DBA/operator.
- Keep one replica while in-memory AI rate limiting is in use. SQL usage persistence does not distribute the process-local AI rate limiter.
- Docker, Azure, SMTP, Google OAuth, Key Vault, and external SQL availability are runtime dependencies and cannot be invented or validated without credentials.
- The public demo OSRM endpoint is not a production dependency; production routing requires an explicitly managed provider or Haversine fallback.

## 17. Development History

The project evolved through R1/R2/R3 implementation phases covering the DSA engine, marketplace state machines, SQL schema, authentication, MFA, AI/NLP, OpenStreetMap mapping, notifications, and Azure deployment preparation. Historical patch notes and release milestones should be retained in source control history rather than as duplicated root documentation.
