# Availync Database Compatibility & Reviewed Schema Scripts

## 1. Safety Guarantee (Zero Automatic Writes on Startup)

Availync treats the external Azure SQL database as an existing, externally owned production resource.
On startup (`backend/Availync.Api/Program.cs` & `AdminSeedHostedService.cs`):

- `Database:EnableStartupInitialization` defaults to **`false`** (and is blocked when `ASPNETCORE_ENVIRONMENT=Production`).
- `AdminSeed:EnableStartupProvisioning` defaults to **`false`**.
- Startup performs **only** a read-only check against `INFORMATION_SCHEMA.TABLES` (`dbo`) to log missing optional tables. No `CREATE TABLE`, `ALTER TABLE`, `INSERT`, `UPDATE`, `DELETE`, EF migration, or automatic seeding runs at startup.

---

## 2. Schema Script Inventory & Compatibility Matrix

| Script | Objects Created | Depends On | Applied to External Azure SQL? | Runtime Behavior If Unapplied |
|---|---|---|---|---|
| `001`–`007` | Core Identity (`AspNetUsers`, `AspNetRoles`, etc.), `Areas`, `ProviderProfiles`, `ServiceCategories`, `Skills`, `ProviderServices`, `ProviderAvailabilityRules/Exceptions`, `PortfolioItems`, `ServiceRequests`, `RequestOffers`, `Jobs`, `JobStatusHistory`, `Reviews`, `Notifications`, `Conversations`, `Messages`, `NotificationOutbox` | Previous sequential script (`001`→`007`) | **Assumed baseline** (verify via read-only check logs) | Required for core marketplace workflows. |
| `008_location_catalogue_snapshots_and_announcements.sql` | `LocationImportBatches`, `Locations`, `LocationAlternateNames`, `JobDestinationSnapshots`, `AdminAnnouncements`, `AdminAnnouncementDeliveries`, `AdminAuditLogs` | `001` (`AspNetUsers`), `005` (`Jobs`, `ServiceRequests`), `007` (`Notifications`) | **Unapplied until DBA runs** | **Gracefully degraded**: Offer acceptance skips `JobDestinationSnapshots` insert (`OBJECT_ID` check); `RoutingController` falls back to `ServiceRequests` coordinates; `LocationRepository` and `AdminAnnouncementRepository` return empty collections; `AdminAuditService` logs to app logs only. Location dropdowns & Admin Announcements listing show empty state until `008` is applied. |
| `009_user_consent_logs.sql` | `UserConsentLogs` (explicit Terms version/timestamp log; FK to `AspNetUsers.Id`) | `001` (`AspNetUsers`) | **Unapplied until DBA runs** | **Gracefully degraded**: `AspNetUsers.TermsAcceptedAtUtc` still records acceptance timestamp; per-version `UserConsentLogs` audit history waits for `009`. |
| `010_ai_usage_ledger.sql` | `AiUsageLedger` (durable UTC day/month token & USD spend ledger) | None (standalone) | **Unapplied until DBA runs** | Keep `AI:UsageStore:Mode=InMemory` (default) until `010` is applied. If `Mode=SqlServer` is enabled before `010` exists and `HardStopOnBudgetExceeded=true`, AI endpoints refuse paid calls cleanly (`PersistenceHealthy=false`). |
| `011_controlled_role_provisioning.sql` | Idempotent `AspNetRoles` rows (`Customer`, `Provider`, `Admin`) | `001` (`AspNetRoles`) | Required on fresh DBs | On fresh installations without `AspNetRoles` seeded, registration (`Customer`) and provider onboarding (`Provider`) fail cleanly with an explicit role error until `011` is applied. Existing seeded DBs already containing those 3 roles require no change. |
| `012_auth_otp_codes.sql` | Durable `AuthOtpCodes` table with attempt, expiry, cooldown, and consumed-state columns | `001` (`AspNetUsers`) | Required for `Otp:StoreMode=SqlServer` / multi-replica OTP | Keep `Otp:StoreMode=InMemory` only for development/single-process tests. Production must use SQL mode and a stable `Otp:Pepper`. |

---

## 3. Compatibility Verification Checklist (Before Authorized DBA Execution)

Before an authorized DBA applies `008`, `009`, `010`, or `011` to Azure SQL:
1. Run read-only query `SELECT ScriptName FROM dbo.SchemaScripts ORDER BY ScriptName;` and inspect `INFORMATION_SCHEMA.TABLES`.
2. Confirm `007` tables (`Notifications`, `Conversations`, `Messages`) exist cleanly because `008` declares foreign key `FK_AdminAnnouncementDeliveries_Notif` referencing `Notifications(notification_id)`.
3. Confirm `Jobs(job_id)` and `ServiceRequests(request_id)` exist before `008` (`JobDestinationSnapshots` backfill populates rows for pre-existing jobs cleanly using `WHERE NOT EXISTS`).
4. Never connect local development or Playwright runs to the Azure SQL connection string — use `.NET User Secrets` pointing exclusively to a local isolated SQL Server Express / LocalDB test instance.
