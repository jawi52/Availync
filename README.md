# Availync

Availync is a Pakistan-focused local services marketplace built with .NET 10, ASP.NET Core, Dapper, ASP.NET Core Identity, SQL Server/Azure SQL, React/Vite/Bootstrap, MapLibre/OpenStreetMap, Gemini primary AI, Groq fallback AI, and MailKit/Brevo SMTP.

## Features

- DSA-powered provider search, spatial filtering, availability, and ranking.
- Customer and provider marketplace workflows.
- Identity authentication, Google OAuth, email OTP, TOTP MFA, and recovery codes.
- Notifications, messaging, reviews, and real-time SignalR.
- Separate NLP search interpretation and support chatbot services.
- Open map rendering and optional OSRM routing with Haversine fallback.
- Azure Container Apps deployment preparation.

## Local Setup

1. Install .NET 10 SDK and Node.js 22+.
2. Configure an isolated local SQL Server/LocalDB connection.
3. Use `.NET User Secrets` or local environment variables. Never point local development at production or teammate databases.

```powershell
dotnet run --project backend/Availync.Api/Availync.Api.csproj
npm --prefix frontend ci
npm --prefix frontend run dev
```

## Verification

```powershell
dotnet restore Availync.slnx
dotnet build Availync.slnx -c Release --no-restore
dotnet test backend/Availync.Tests/Availync.Tests.csproj -c Release --no-build
npm --prefix frontend ci
npm --prefix frontend run lint
npm --prefix frontend test -- --run
npm --prefix frontend run build
```

## Documentation

See [AVAILYNC_COMPLETE_DOCUMENTATION.md](AVAILYNC_COMPLETE_DOCUMENTATION.md) for architecture, database migrations, authentication, AI, security, Azure deployment, testing, and manual prerequisites.
