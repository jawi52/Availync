# Availync

## Current authentication and setup

This phase uses Google OAuth only. Email sending and email/password account flows are disabled. Configure the Azure SQL connection string and Google OAuth credentials outside source control, then follow [the frontend integration guide](docs/frontend-integration-guide.md). Do not run EF migrations; the supplied Azure SQL schema is immutable.

A source-level audit and environment verification limitations are recorded in [the audit report](docs/audit-and-verification-report.md). The project has not been certified production-ready because .NET/SQL Server and Google OAuth runtime verification were unavailable during this repair pass.

## Frontend integration and split deployments

The React/Vite frontend now contains separate production build targets for the customer/provider application and the administrator application:

```bash
cd frontend
npm ci
npm test
npm run build:user
npm run build:admin
```

Deploy the `frontend/dist` output from `build:user` to the public customer/provider origin and the output from `build:admin` to the restricted admin origin. Build them separately because Vite writes both outputs to `dist`.

For a split production deployment, configure the API with exact origins and a shared parent-domain authentication cookie (only when both apps are subdomains of a domain you control):

```text
Frontend__AllowedOrigins__0=https://app.availync.com
Frontend__AllowedOrigins__1=https://admin.availync.com
Authentication__CookieDomain=.availync.com
Authentication__Google__ClientId=<Google OAuth client ID>
Authentication__Google__ClientSecret=<Google OAuth client secret>
ConnectionStrings__DefaultConnection=<Azure SQL connection string>
AllowedHosts=<API hostname>
```

Register `https://<API hostname>/api/auth/google-callback` as the Google OAuth authorized redirect URI. The frontend starts Google sign-in through `/api/auth/google/start`; the requested return origin is accepted only when it exactly matches `Frontend:AllowedOrigins`. Never use wildcard credentialed CORS.

The API must be HTTPS in production. The authentication cookie is HttpOnly, Secure and SameSite=None in production. `Authentication:CookieDomain` is optional for single-origin/local development and should be set to the shared parent domain only for the split-subdomain deployment.

### Provider activation correction

Provider activation now requires an existing provider profile, at least one active listing and at least one weekly availability rule. The API reconciles existing non-suspended provider statuses at startup and after profile/listing/weekly-rule writes. A Suspended profile remains Suspended. Draft providers can configure availability because the availability self-service routes require a verified active account but no longer require an already-active provider profile; data access remains scoped to the authenticated user's own provider profile. This resolves the onboarding circular dependency without a database schema change.

A SQL verification script is available at `db/tests/verify_provider_activation.sql` and runs transactionally against a disposable/test database.

### Release scope

Messaging and notifications are intentionally deferred. No message/notification tables or APIs were added. Online payments and cash-settlement recording are not part of this release; offer negotiation and job lifecycle remain backed by the existing APIs. Portfolio management continues to use the existing provider-submitted HTTP(S) media URL contract; no unsupported file-upload behavior is simulated.
