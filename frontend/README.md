# Availync frontend

React 19 + Vite client for the existing Availync ASP.NET Core API. Customer and provider workspaces share the user build; the admin build is intended for a separate hostname/deployment.

## Requirements

- Node.js 22 LTS recommended
- npm 10+
- The Availync API running and reachable

## Local development

```bash
npm ci
npm run dev
```

The Vite development server proxies `/api` to `http://localhost:5002`. Configure the API's `Frontend:AllowedOrigins` to include `http://localhost:5173`.

## Production builds

```bash
npm run build:user
npm run build:admin
```

The user build uses `.env.user`; the admin build uses `.env.admin`. Both builds use the same API. Deploy the user build to the customer/provider hostname and the admin build to the separate admin hostname. Set `VITE_API_BASE_URL` at build time when the API is on a different origin.

For separate subdomains under `availync.com`, configure the backend with:

- `Frontend__AllowedOrigins__0=https://app.availync.com`
- `Frontend__AllowedOrigins__1=https://admin.availync.com`
- `Authentication__CookieDomain=.availync.com`
- `Authentication__Google__ClientId` and `Authentication__Google__ClientSecret`
- `ConnectionStrings__DefaultConnection`

The Google OAuth callback URI registered in Google Cloud must point to the API callback: `https://api.availync.com/api/auth/google-callback`.

The API must be served over HTTPS in production. Keep the cookie domain limited to the shared parent domain you control. Do not use wildcard CORS origins. The frontend uses credentialed requests and the API's antiforgery token/header contract.

## Tests

```bash
npm test
npm run lint
npm run build:user
npm run build:admin
```

The frontend test suite exercises response normalization, PKR formatting, Pakistan-time display and UTC conversion used by scheduling forms.

## Current integration boundaries

- Google OAuth is the only sign-in method.
- Messaging and notifications are intentionally not included in this release.
- Payment negotiation and job lifecycle are supported; cash settlement is not recorded by the current database.
- Portfolio entries use the existing HTTP(S) media URL contract. A secure file-upload service requires Azure Blob Storage configuration and a backend upload endpoint; the UI does not fake an upload.
