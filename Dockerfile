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
COPY --from=backend-build /app/publish ./
EXPOSE 8080
ENTRYPOINT ["sh", "-c", "ASPNETCORE_URLS=http://+:${PORT:-8080} dotnet Availync.Api.dll"]
