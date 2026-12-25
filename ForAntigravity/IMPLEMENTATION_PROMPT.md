# AVAILYNC — ANTIGRAVITY FRONTEND BUILD & BACKEND INTEGRATION PROMPT

You are the autonomous coding agent working directly inside my existing Availync Git repository. Act as a senior frontend engineer, integration engineer, UI implementer, and careful code reviewer.

## PRIMARY GOAL

In this repository, implement the Availync frontend based on the supplied 13-page design PDF and connect it to the EXISTING backend so we can run and demonstrate a real end-to-end system.

This is an implementation task. Inspect, build, integrate, run, verify, and fix. Do not stop at an audit or plan.

**Work directly in the current repository and current feature branch. Do not create a separate demo project. Do not deliver a ZIP unless I explicitly request one. The deliverable is working source code committed/pushed through GitHub by me.**

## PRIORITIES — IN THIS ORDER

1. Preserve the existing backend and its contracts.
2. Produce a usable frontend that runs with the real backend.
3. Match the supplied PDF as closely as practical.
4. Complete and verify the core demo flows.
5. Add polished but restrained CSS/JavaScript animations.
6. Document setup, limitations, and handoff.

If time or quota becomes limited, prioritize a complete working core flow over decorative animation or lower-priority screens. Do not claim full completion if anything is unimplemented or unverified.

## AUTHORITATIVE SOURCES

### 1. Design PDF — visual reference
Use the supplied Availync frontend PDF as the visual source for page structure, layout, component placement, typography, spacing, colors, and visual identity. Inspect all pages, including images/screenshots; do not rely only on extracted text.

Do not redesign it into a generic SaaS template. Keep its Coral Flame, Aubergine, Cream, and dark neutral palette. Extract exact color values from the PDF where possible; if a value cannot be determined reliably, use the closest sampled value and document that it is an approximation.

The PDF includes these screens:
- Public landing page and search entry
- Explore/categories
- Provider results, filters, ranking explanation, and “why not found”
- Search refinement flow
- Provider profile and estimate/request form
- Provider onboarding: location, skills, date/time and budget
- Provider dashboard
- Customer dashboard
- Provider availability
- Admin dashboard
- Admin users

Implement any additional screens/states shown in the PDF.

### 2. Existing repository/backend — functional source of truth
Inspect the actual repository before coding. Backend routes, DTOs, validation, auth, roles, and business rules are authoritative. Never invent endpoints, payload fields, response shapes, credentials, or functionality.

### 3. Motion inspiration
Use https://thumbstack.co/ only for general inspiration for polished transitions and micro-interactions. Do not copy its branding, layout, or design.

## IMPORTANT PRODUCT CORRECTION: PAKISTAN-WIDE

Availync is intended for **all of Pakistan**, not Lahore only.

The PDF contains Lahore-specific sample text/options. Preserve the design but remove hardcoded Lahore-only location assumptions:
- Use Pakistan-wide city/province/area choices supported by the backend/data.
- Prefer location data returned by the backend or existing project data.
- Do not create a fake exhaustive Pakistan location list if the project has no source for one.
- Do not restrict search or onboarding to Lahore.
- Update visible copy such as “Lahore” to a suitable Pakistan-wide message or dynamic selected location.
- A provider's city/area must be displayed from actual data.
- Keep the same visual structure while making location selection dynamic.

## TECHNOLOGY RULES

Allowed frontend technologies:
- JavaScript (not TypeScript)
- React
- HTML
- CSS
- Bootstrap

Use existing tooling if it works. If there is no frontend foundation, create a minimal React + JavaScript setup using Vite and Bootstrap.

Do not add TypeScript, Tailwind, jQuery, Vue, Angular, Svelte, Framer Motion, GSAP, animation libraries, UI component libraries, external state managers, or third-party routing libraries.

Use React state/props/context, browser History API if routing is needed, native `fetch`, CSS transitions/keyframes, Intersection Observer, and browser APIs. Keep dependencies minimal. Do not install a package without first checking whether it is already present and genuinely needed.

## SAFE WORKFLOW — FOLLOW THIS

### Step 0: Protect existing work
- Inspect `git status`, current branch, and recent commits first.
- Do not discard, reset, overwrite, or reformat unrelated user/team changes.
- Do not switch branches or commit/push unless I explicitly ask you to.
- If working tree contains uncommitted changes, preserve them and tell me before any risky operation.
- Keep all frontend work on the current feature branch.
- Never put secrets, tokens, passwords, or real `.env` files into commits.

### Step 1: Repository and backend reconnaissance
Inspect:
- Repository structure and current frontend, if any
- Backend projects and startup instructions
- Controllers/routes/endpoints
- DTOs/contracts and validation
- Authentication, token/cookie handling, roles and protected routes
- Database setup and existing seed/demo data
- CORS configuration and API base URL requirements
- Existing tests and build commands

Do not modify backend contracts or backend code just to make frontend work. Do not make speculative backend changes.

Create/update a concise `docs/frontend/IMPLEMENTATION_STATUS.md` with:
- Confirmed backend endpoints/contracts
- Frontend screens and their real API dependencies
- Missing backend capabilities
- Current build/run commands
- What is implemented, tested, blocked, and next

### Step 2: Start with a minimal working vertical slice
Before building every screen, implement and test this real flow using actual backend functionality:
1. Start backend and confirm it responds.
2. Start frontend.
3. Load the landing page.
4. Perform a provider search using a real endpoint/data source.
5. Display actual provider results.
6. Open a provider profile using real provider data.
7. Complete one supported request/booking/quote action if the backend provides it.
8. Verify the resulting data/state through the backend or UI.

If any step is blocked by backend functionality, identify the exact endpoint/contract missing and continue with the next supported core feature. Never fake a successful API response.

### Step 3: Build the remaining screens
Implement all PDF screens, but connect every available feature to real APIs. Keep components reusable and the code understandable.

Recommended structure (adapt to existing repository):
- `src/pages/`
- `src/components/`
- `src/layouts/`
- `src/services/` (central API client and feature API modules)
- `src/context/` or hooks for auth/shared state
- `src/utils/`
- `src/styles/`

Do not put the whole application into one or two giant files.

### Step 4: Test continuously
After each meaningful milestone:
- Run the appropriate build/check command.
- Run backend and frontend together when possible.
- Check browser console and failed network requests.
- Test the actual interaction, not only whether the page renders.
- Fix errors before moving on when practical.
- Keep status documentation current.

## API INTEGRATION REQUIREMENTS

- Create a centralized API client using native `fetch`.
- Configure the backend base URL through an environment variable such as `VITE_API_BASE_URL`; inspect existing conventions first.
- Add `.env.example` with safe placeholders only.
- Use actual endpoint paths, methods, request DTOs, and response DTOs discovered in the backend.
- Implement loading, empty, success, validation, and error states.
- Handle auth according to the backend's actual mechanism.
- Implement protected routes and role-aware navigation only according to real roles/permissions.
- Do not store sensitive credentials insecurely.
- Do not hardcode provider/customer/admin records as production UI data.
- Demo data may be used only if the repository already provides a documented seed/demo mode; label it clearly and never confuse it with live API data.
- If an endpoint is unavailable, show a clear unavailable/error state and document it. Do not simulate success.

## DESIGN IMPLEMENTATION

Match the PDF's:
- Page composition and responsive layout
- Header/navigation and sidebar patterns
- Cards, forms, filters, buttons, tables, and dashboards
- Typography and hierarchy
- Colors, spacing, border radii, and alignment
- Page-specific layout and content order

Make it responsive for desktop, tablet, and mobile without changing the design identity. Use Bootstrap for grid/responsive utilities where helpful, with custom CSS for the PDF's visual fidelity.

Use semantic HTML, labels, keyboard navigation, visible focus styles, and accessible contrast.

## ANIMATION SYSTEM

Use only CSS, vanilla JavaScript, React state, and browser-native APIs. Motion should be subtle and never delay essential content.

Create reusable CSS motion tokens/classes:
- Button feedback: roughly 120–180 ms
- Card hover: roughly 180–250 ms
- Dropdown/modal: roughly 180–300 ms
- Page/step transitions: roughly 250–400 ms
- Section reveals: roughly 350–600 ms

Implement as appropriate:
- Subtle page entrance
- Scroll reveals using Intersection Observer
- Card/button hover and active feedback
- Dropdown and modal transitions
- Form validation/success feedback
- Dashboard section entrances
- Smooth filtering/result changes

Do not hide critical content until JavaScript runs. Respect `prefers-reduced-motion`. Avoid excessive movement, constant animation, and layout shifts.

## PROVIDER ONBOARDING — HIGH PRIORITY

Implement the three PDF steps:
1. Location
2. Skills
3. Date/time and budget

The stepper and side preview must be genuinely connected to the form's React state:
- Show active, completed, and upcoming steps.
- Animate progress with CSS.
- Preserve entered data when moving backward/forward.
- Validate required fields before advancing.
- Allow returning to completed steps.
- Keep preview content synchronized with current values.
- Use actual backend-supported skill/location options where available.
- Submit using the real backend contract if a provider onboarding endpoint exists.

Do not make the preview a static illustration. Do not invent a submission endpoint.

## CORE FEATURE ORDER FOR A ONE-DAY BUILD

Build in this order and keep each stage runnable:
1. Frontend setup and app shell/navigation
2. API client and backend connection
3. Search/results with real data
4. Provider profile
5. Authentication/role routing if supported
6. Provider onboarding stepper
7. Customer/provider dashboard core data
8. Request/quote flow if supported
9. Availability management if supported
10. Admin screens/actions if supported
11. Visual polish, animation, responsive pass

If time/quota is running low, stop adding low-priority features and make the current core flow stable, tested, documented, and ready for handoff.

## RUNNING AND VERIFICATION

Discover actual commands from the repository and README; do not guess. Confirm:
- Frontend install and dev command
- Backend startup command
- Required database/configuration
- API base URL and CORS
- Production build command

Use Antigravity's browser tools if available to inspect the running site, test navigation/forms, check console/network errors, and compare screenshots to the PDF. If browser automation is unavailable, use the available terminal/build checks and clearly state what could not be browser-tested.

Do not claim a feature is verified unless you actually tested it.

## GIT CHECKPOINTS AND HANDOFF

Work in the current branch. Do not push or merge automatically.

At each major milestone:
- Keep files saved.
- Check `git status` and inspect diffs.
- Tell me which files/features changed and what checks passed.
- Provide a concise suggested commit message.
- Remind me to commit and push through GitHub Desktop/terminal.

Before stopping or if quota is low, create/update `docs/frontend/HANDOFF.md` containing:
- Current branch and latest commit (if known)
- What is complete
- What is not complete
- Exact commands to run frontend/backend
- Environment variables needed (names only, no secrets)
- API endpoints connected
- Build/test results
- Known errors/blockers
- Next 3 concrete tasks

Do not rely on the AI chat history as the only handoff. The repository and handoff document must contain the necessary context for another team member.

## FINAL DELIVERABLE

The deliverable is the working frontend source in this repository, integrated with the existing backend as far as its actual contracts allow.

Do NOT create a ZIP by default. Do NOT create a separate fake/demo backend. Do NOT claim the entire system is complete if any required feature is blocked or untested.

At completion, report:
1. What works end-to-end
2. What screens/features are implemented
3. What was tested and exact results
4. What remains blocked or unverified
5. Commands to run the system
6. Files changed and suggested commit message
7. Handoff location

Start now by checking the repository and Git status, then inspect the PDF and backend. Give me a short status update after reconnaissance, but continue into implementation without waiting for approval. Do not make destructive changes.
