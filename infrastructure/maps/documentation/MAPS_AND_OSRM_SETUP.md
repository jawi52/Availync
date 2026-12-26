# Availync Maps, Pakistan Location Catalogue & OSRM Setup

## 1. Geographic Source Data (Geofabrik Pakistan Extract)
Download the Pakistan OpenStreetMap extract outside Git into `infrastructure/maps/downloads/`:
- Source: https://download.geofabrik.de/asia/pakistan.html
- File: `pakistan-latest.osm.pbf`

> Keep `.osm.pbf` and `.osrm*` files out of Git (add to `.gitignore` if placing locally).

## 2. Local OSRM Setup (Optional, requires Docker Desktop)
Pre-process `pakistan-latest.osm.pbf` into `infrastructure/maps/osrm-data/`:
```powershell
docker run -t -v "${PWD}/infrastructure/maps/downloads:/downloads" -v "${PWD}/infrastructure/maps/osrm-data:/data" ghcr.io/project-osrm/osrm-backend osrm-extract -p /opt/car.lua /downloads/pakistan-latest.osm.pbf
docker run -t -v "${PWD}/infrastructure/maps/osrm-data:/data" ghcr.io/project-osrm/osrm-backend osrm-partition /data/pakistan-latest.osrm
docker run -t -v "${PWD}/infrastructure/maps/osrm-data:/data" ghcr.io/project-osrm/osrm-backend osrm-customize /data/pakistan-latest.osrm
docker compose -f infrastructure/maps/docker-compose.osrm.yml up -d
```

Then configure `Routing:OsrmBaseUrl` in `Availync.Api` (`appsettings.Development.json` or User Secrets):
```json
{
  "Routing": {
    "OsrmBaseUrl": "http://localhost:5050"
  }
}
```
If no OSRM instance is configured, `RoutingController` falls back gracefully to a clearly labelled Haversine estimate (`source: "HaversineFallback"`), never pretending a straight-line estimate is a road route.

## 3. SQL Location Catalogue Import
Run the idempotent importer:
```powershell
python infrastructure/maps/import-scripts/import_pakistan_locations.py --connection-string "Driver={ODBC Driver 17 for SQL Server};Server=(localdb)\MSSQLLocalDB;Database=availync_test;Trusted_Connection=yes;"
```
> **Important (Production vs. Local):** Production sets `Database__EnableStartupInitialization=false` and does **NOT** auto-seed `Locations` on startup. Auto-seeding only runs in local development when startup initialization is enabled. For production or any database initialized with startup initialization disabled, run the SQL schema script (`db/schema/008_location_catalogue_snapshots_and_announcements.sql`) and the idempotent importer above explicitly.
