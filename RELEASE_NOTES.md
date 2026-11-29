# Availync frontend integration release

## Included

- Replaced the Vite health-check placeholder with a responsive React marketplace application styled to the supplied Coral / Flame / Aubergine visual guide.
- Added public landing and explore pages, a custom login experience, Google-only sign-in, and a separate admin build target.
- Added customer and provider workspaces with a visible workspace switch.
- Connected customer/provider dashboards, deterministic problem-description matching, provider search, accepted search relaxations, team builder, public provider profiles, service requests, offer negotiation, jobs, reviews, provider profiles, listings, portfolio URL entries, weekly availability, exceptions and effective availability preview.
- Added admin dashboard, user activation/deactivation, review moderation and search-engine health/rebuild interfaces.
- Added a credentialed API client with automatic antiforgery token handling, friendly API errors and Pakistan-time scheduling helpers.
- Added responsive layouts, keyboard focus states, reduced-motion handling, hover/focus feedback, native action tooltips and custom 404 handling.
- Updated Google OAuth to support a validated frontend return origin, enabling separate user/admin origins. Added optional shared-domain authentication cookie configuration.
- Corrected provider activation to require an active listing and weekly availability while preserving Suspended status. Made availability self-service accessible during Draft onboarding so activation is not circular.
- Added frontend Node test coverage and a transactional SQL verification script for provider activation.

## Intentionally deferred / existing backend limitations

- Messaging and notifications: not implemented in this release; no database schema changes were made for them.
- Online payments and cash settlement tracking: not implemented. Existing offer negotiation and job lifecycle remain connected. The database does not record cash received.
- Portfolio file upload: not implemented. The existing API and schema accept HTTP(S) media URLs only. No upload behavior is simulated; Azure Blob Storage requires a configured storage account and a new backend upload contract.
- Terms and privacy policy content: the supplied archive did not contain approved legal policy text. The sign-in consent references the expected `/terms` and `/privacy` paths; publish reviewed policy documents before public production use.

## Verification performed in this environment

- Frontend dependency installation (npm ci): **passed**.
- Frontend Node tests: **7 passed**.
- Frontend lint: **passed** with zero errors and zero warnings.
- Vite production, user and admin builds: **all passed**.
- .NET solution tests: **341 passed, 0 failed**; one non-blocking generated-entry-point warning was reported.
- Live Azure SQL, Google OAuth, CORS, cookie-domain and browser end-to-end tests: **not run**; these require deployment configuration and a running Azure environment.

The source includes deployment instructions for the two frontend builds and the required backend environment configuration. Do not treat the unexecuted production builds or live OAuth/database integration as verified until they are run in the configured environment.
