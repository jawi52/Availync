# Availync Local Development, Google OAuth & Azure Readiness Guide

## 1. Local Development Setup

### Backend (`Availync.Api`)
Configure local secrets using `.NET User Secrets` (never commit secrets):
```powershell
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "<YOUR_SQL_CONNECTION_STRING>" --project backend/Availync.Api/Availync.Api.csproj
dotnet user-secrets set "Authentication:Google:ClientId" "<YOUR_GOOGLE_CLIENT_ID>" --project backend/Availync.Api/Availync.Api.csproj
dotnet user-secrets set "Authentication:Google:ClientSecret" "<YOUR_GOOGLE_CLIENT_SECRET>" --project backend/Availync.Api/Availync.Api.csproj
```

Google Cloud Console OAuth 2.0 Web Application settings:
- **Authorized JavaScript origin:** `http://localhost:5173`
- **Authorized redirect URI:** `http://localhost:5002/signin-google`

Run backend & frontend:
```powershell
dotnet restore Availync.slnx
dotnet run --project backend/Availync.Api/Availync.Api.csproj --launch-profile http
```
```powershell
cd frontend
npm install
npm run dev
```

## 2. Azure Hosting Architecture (Azure for Students ~$100 Credit)
Do **not** provision paid resources without explicit approval. Recommended cost-aware topology:
1. **Frontend (`frontend/dist`):** **Azure Static Web Apps (Free Tier)** — `$0/month` for student/hobby SPA hosting with built-in HTTPS and custom domain support.
2. **Backend (`Availync.Api`):** **Azure Container Apps (Consumption Plan)** or **App Service B1** — scales to zero when idle on Consumption (~`$0–$10/month` under light student traffic).
3. **Database:** Reuse existing **Azure SQL Database** (Serverless auto-pause enabled so compute pauses when idle).
4. **OSRM Routing (Optional):** **Azure Container Instances / B1s Linux VM** with persistent disk for `pakistan-latest.osrm` (~`$7–$15/month` when running; stop/deallocate VM when not demonstrating).
5. **Secrets:** Store `ConnectionStrings__DefaultConnection`, `Authentication__Google__ClientId`, `Authentication__Google__ClientSecret`, and `Frontend__AllowedOrigins__0` in Azure App Settings / Key Vault references.

To stop/minimize credit burn between demos: stop the OSRM VM/container and let Azure SQL Serverless auto-pause.
