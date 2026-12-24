# Availync Frontend Handoff

## Branch & Repository State
- **Branch:** `rayan` (latest commit before frontend work: `2072e61`)
- **Uncommitted Work:** All frontend files in `frontend/` and docs in `docs/frontend/` are uncommitted on `rayan` (ready for review and commit).
- **Backend:** Untouched (`backend/Availync.Api/`).

## What Is Complete
- **Design System & Motion (`frontend/src/styles/`):**
  - Coral Flame, Deep Aubergine, Cream, and Dark Neutral tokens (`tokens.css`)
  - Restrained CSS transitions & Intersection Observer reveals with `prefers-reduced-motion` support (`motion.css`)
  - Responsive Bootstrap 5 + custom pill/card/sidebar/stepper styles (`global.css`)
- **Centralized API Client & Modules (`frontend/src/services/`):**
  - `apiClient.js`: `fetch` with `credentials: 'include'`, `VITE_API_BASE_URL` support, and automatic `GET /api/auth/csrf` + `X-XSRF-TOKEN` header handling
  - Modules: `catalogueApi.js`, `searchApi.js`, `authApi.js`, `providersApi.js`, `availabilityApi.js`, `marketplaceApi.js`, `adminApi.js`
- **Implemented Screens (All 13 PDF Pages):**
  1. Landing Page (`/` — `LandingPage.jsx`) with autocomplete search (`GET /api/search/autocomplete`) and problem description matcher (`POST /api/search/describe`)
  2. Explore / Categories (`/explore` — `ExplorePage.jsx`) with real categories (`GET /api/catalogue/categories`)
  3. Search Refinement Modal (`SearchRefinementModal.jsx`) with category skills (`GET /api/catalogue/categories/{id}/skills`)
  4. Search Results, Filters, Ranking Reasons & "Why not found?" Funnel + Relaxed Search (`/search` — `SearchResultsPage.jsx`)
  5. Public Provider Profile & Request Estimate Form (`/providers/:id` — `ProviderProfilePage.jsx`)
  6. 3-Step Provider Onboarding Stepper with live-synced preview (`/provider/onboarding` — `ProviderOnboardingPage.jsx`)
  7. Authentication (`/login`, `/register`, `/forgot-password`, `/reset-password`, `/verify-email`)
  8. Customer Dashboard, Requests, Offer Negotiation & Review Submission (`/customer/dashboard`, `/customer/requests`, `/customer/jobs`)
  9. Provider Dashboard, Inbox Offers, Job Lifecycle, Availability Manager, Listings & Portfolio (`/provider/dashboard`, `/provider/requests`, `/provider/jobs`, `/provider/availability`, `/provider/listings`, `/provider/portfolio`)
  10. Admin Dashboard, Review Moderation, Engine Rebuild & Users Management (`/admin`, `/admin/users`, `/admin/reviews`)
- **Pakistan-Wide Support:** Removed Lahore-only copy and restrictions; areas load dynamically from `/api/catalogue/areas` and GPS/coordinates work anywhere in Pakistan.

## Commands to Run
- **Backend:**
  ```powershell
  dotnet run --project backend/Availync.Api/Availync.Api.csproj --launch-profile http
  ```
- **Frontend:**
  ```powershell
  cd frontend
  npm install
  npm run dev
  ```
- **Production Build & Lint:**
  ```powershell
  cd frontend
  npm run build
  npm run lint
  ```

## Environment Variables
- `frontend/.env.example`: `VITE_API_BASE_URL` (leave empty in dev to use Vite's `/api` proxy to `http://localhost:5002`).

## Known Backend Blocker
- **All `/api/*` endpoints currently return HTTP 500** when hit at runtime:
  - `System.InvalidOperationException: No service for type 'Microsoft.AspNetCore.Mvc.ViewFeatures.Filters.AutoValidateAntiforgeryTokenAuthorizationFilter' has been registered.`
  - Cause: `backend/Availync.Api/Program.cs` calls `builder.Services.AddControllers()`, while `backend/Availync.Api/Extensions/AuthExtensions.cs` adds `new AutoValidateAntiforgeryTokenAttribute()` (which requires `AddControllersWithViews()`).
  - Because of this backend runtime blocker, live end-to-end API calls in the browser could not return 200 OK yet.

## Next 3 Concrete Tasks
1. Fix `builder.Services.AddControllers()` -> `builder.Services.AddControllersWithViews()` in `backend/Availync.Api/Program.cs` (with team approval) and restart the backend.
2. Run both servers and verify the end-to-end flows in the browser: search -> provider profile -> login -> request estimate -> offer negotiation -> availability -> admin.
3. Review `git status` and commit/push the `rayan` branch.
