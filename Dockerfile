# Stage 1: Build React + Vite frontend
FROM node:22-alpine AS frontend-build
WORKDIR /app/frontend
COPY frontend/package*.json ./
RUN npm ci
COPY frontend/ ./
RUN npm run build

# Stage 2: Build and publish ASP.NET Core (.NET 10) backend + embedded SPA
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS backend-build
WORKDIR /src
COPY Availync.slnx ./
COPY backend/ ./backend/
RUN dotnet restore backend/Availync.Api/Availync.Api.csproj
COPY --from=frontend-build /app/frontend/dist ./backend/Availync.Api/wwwroot
RUN dotnet publish backend/Availync.Api/Availync.Api.csproj -c Release -o /app/publish --no-restore

# Stage 3: Production runtime
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_ENVIRONMENT=Production
ENV ASPNETCORE_URLS=http://+:8080
ENV DOTNET_EnableDiagnostics=0
COPY --from=backend-build --chown=app:app /app/publish ./
USER root
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
USER app
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 CMD curl --fail --silent --show-error http://127.0.0.1:8080/api/health/live || exit 1
ENTRYPOINT ["dotnet", "Availync.Api.dll"]
