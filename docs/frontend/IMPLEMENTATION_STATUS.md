# Availync Frontend Implementation Status

## 1. Current Environment & Build Commands

- **Git Branch:** `rayan`
- **Frontend:** `frontend/` (Vite 8.3.5 + React 19.3.1 + Bootstrap 5.3.8 + `react-router-dom` 7.18.4, JavaScript)
  - Install: `cd frontend && npm install`
  - Dev server: `cd frontend && npm run dev` (proxies `/api` to `http://localhost:5002`)
  - Production build: `cd frontend && npm run build`
  - Lint: `cd frontend && npm run lint`
- **Backend:** `backend/Availync.Api/` (.NET 10)
  - Build: `dotnet build backend/Availync.Api/Availync.Api.csproj`
  - Run: `dotnet run --project backend/Availync.Api/Availync.Api.csproj --launch-profile http` (listens on `http://localhost:5002`)
- **Database:** Azure SQL configured in `backend/Availync.Api/appsettings.Development.json` (not committed). Engine loads 20 providers, 10 categories, 42 skills at startup.

## 2. Known Backend Blocker (Discovered During Reconnaissance)

- **Antiforgery Filter Registration (`500 Internal Server Error` on all MVC endpoints):**
  - `backend/Availync.Api/Extensions/AuthExtensions.cs` registers `new AutoValidateAntiforgeryTokenAttribute()` globally on `MvcOptions`.
  - `backend/Availync.Api/Program.cs` calls `builder.Services.AddControllers()` instead of `AddControllersWithViews()`, so `AutoValidateAntiforgeryTokenAuthorizationFilter` is not registered in DI.
  - Result: Any HTTP request to `/api/*` currently throws `System.InvalidOperationException: No service for type 'Microsoft.AspNetCore.Mvc.ViewFeatures.Filters.AutoValidateAntiforgeryTokenAuthorizationFilter' has been registered.`
  - Per project rules, backend code is preserved untouched; the frontend is wired to the exact backend contracts and surfaces clear error states when the API returns 500/unavailable.

## 3. Confirmed Backend Endpoints & Contracts

### Health & Catalogue
- `GET /api/health/db` — Database connectivity check
- `GET /api/catalogue/categories` — Active service categories (`id`, `name`, `slug`)
- `GET /api/catalogue/categories/{id}/skills` — Active skills for a category (`id`, `name`, `slug`)
- `GET /api/catalogue/areas` — Active areas (`id`, `name`, `latitude`, `longitude`)

### Search & Problem Matching
- `GET /api/search/autocomplete?q=&type=category|skill&categoryId=&limit=8`
- `POST /api/search` — Exact search (`categoryId`, `requiredSkillIds`, `customerLatitude`, `customerLongitude`, `searchRadiusKm`, `requestedStartUtc`, `requestedEndUtc`, `budget`, `minRating`, `minExperienceYears`, `topK`) -> returns `results`, `stageFunnel`, `independentCounts`, `diagnosis`, `relaxationSuggestions`, `appliedRelaxations`
- `POST /api/search/relaxed` — Relaxed search (`query`, `acceptedRelaxations`)
- `POST /api/search/describe` — Deterministic keyword matcher (`{ description }`) -> returns `suggestions` (`categoryId`, `categoryName`, `matchScore`, `matchedTerms`, `matchingSkills`)
- `GET /api/search/engine/health` — Engine readiness & counts
- `POST /api/search/engine/rebuild` — Admin-only index rebuild
- `POST /api/team-builder` — Multi-skill team builder

### Authentication & Identity (`/api/auth`)
- Cookie auth (`availync.auth`, `HttpOnly`, `SameSite=Lax`, `SecurePolicy=Always`) + CSRF token (`GET /api/auth/csrf` -> `requestToken`, `headerName: "X-XSRF-TOKEN"`).
- `POST /api/auth/register` (`displayName`, `email`, `password`, `confirmPassword`, `acceptTerms`)
- `POST /api/auth/login` (`email`, `password`, `rememberMe`)
- `POST /api/auth/logout`
- `GET /api/auth/me` -> `{ id, displayName, email, roles, hasProviderProfile }`
- `POST /api/auth/confirm-email`, `POST /api/auth/resend-confirmation`
- `POST /api/auth/forgot-password`, `POST /api/auth/reset-password`

### Providers (Public & Self-Service)
- `GET /api/providers/{id}` — Public active provider profile
- `GET /api/providers/{providerUserId}/reviews?page=1&pageSize=20` — Public visible reviews
- `GET /api/provider/profile`, `PUT /api/provider/profile` (`bio`, `claimedExperienceYears`, `areaId` or `latitude`/`longitude`, `addressText`, `serviceRadiusKm`)
- `GET /api/provider/listings`, `POST /api/provider/listings`, `PUT /api/provider/listings/{id}`, `DELETE /api/provider/listings/{id}`
- `GET /api/provider/portfolio`, `POST /api/provider/portfolio`, `PUT /api/provider/portfolio/{id}`, `DELETE /api/provider/portfolio/{id}`
- `GET /api/provider/availability/rules`, `PUT /api/provider/availability/rules`
- `GET /api/provider/availability/exceptions`, `POST /api/provider/availability/exceptions`, `DELETE /api/provider/availability/exceptions/{exceptionId}`
- `GET /api/provider/availability/preview?from=&to=`

### Marketplace (Requests, Offers, Jobs, Dashboards, Reviews)
- `POST /api/requests`, `GET /api/requests/my-requests`, `GET /api/requests/inbox`, `GET /api/requests/{id}`, `POST /api/requests/{id}/cancel`
- `POST /api/requests/{requestId}/offers`, `POST /api/offers/{id}/counter`, `POST /api/offers/{id}/accept`, `POST /api/offers/{id}/reject`, `POST /api/offers/{id}/withdraw`
- `GET /api/jobs/my-jobs`, `POST /api/jobs/{id}/start`, `POST /api/jobs/{id}/complete`, `POST /api/jobs/{id}/cancel`
- `POST /api/jobs/{jobId}/review`
- `GET /api/dashboard/customer`, `GET /api/dashboard/provider`, `GET /api/dashboard/admin`

### Admin
- `GET /api/admin/users`, `POST /api/admin/users/{id}/deactivate`, `POST /api/admin/users/{id}/reactivate`
- `GET /api/admin/reviews`, `PATCH /api/admin/reviews/{reviewId}/visibility`
- `GET /api/search/engine/health`, `POST /api/search/engine/rebuild`

## 4. Missing / Limited Backend Capabilities
- **No "Get 3 quotes" multi-provider broadcast endpoint:** `POST /api/requests` requires a single `providerServiceId`. The "Get 3 quotes" CTA in the search results UI can guide the user to select/submit to top matched providers individually or explain the single-listing constraint.
- **No standalone Pakistan city/province hierarchy endpoint:** `GET /api/catalogue/areas` returns flat `Areas` rows (currently 21 Lahore areas in seed data), while `SearchController` and `ProviderProfileController` accept any `latitude`/`longitude` across Pakistan. The frontend supports both backend `Areas` and Pakistan-wide coordinate/city entry.
- **No dedicated guide articles endpoint:** Explore page cost/maintenance/project guides are static educational cards linking into category search.

## 5. Implementation Progress
- [x] Step 0 & 1: Repository, branch, PDFs, and backend reconnaissance complete.
- [ ] Milestone 1: API client, `.env.example`, design tokens, motion system, and app shell.
- [ ] Milestone 2: Landing, Explore, Search/Refinement/Why-not-found, Provider Profile & Estimate Request.
- [ ] Milestone 3: Auth (Login, Register, Forgot/Reset Password) & 3-step Provider Onboarding Stepper.
- [ ] Milestone 4: Customer Dashboard, Provider Dashboard, Availability Manager, Admin Dashboard & Users.
