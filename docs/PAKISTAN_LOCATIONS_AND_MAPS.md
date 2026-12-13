# Availync Pakistan-Wide Location Catalogue, MapLibre & OSRM Routing

## 1. Free / Open Mapping & Routing Architecture (No Google Maps)

Availync uses zero proprietary or credit-card-gated mapping APIs:
- **Interactive Maps (`frontend/src/components/AvailyncMap.jsx`):** MapLibre GL JS rendering OpenFreeMap Liberty vector tiles (`https://tiles.openfreemap.org/styles/liberty`) with automatic fallback to OpenStreetMap raster tiles (`https://tile.openstreetmap.org/{z}/{x}/{y}.png`).
- **Search Discovery Engine:** Distance eligibility (`UniformSpatialGrid`), exact great-circle distance calculation (`HaversineDistance`), and Top-K ranking execute inside the Availync backend DSA pipeline — never delegated to an external map API.
- **Road Directions (`OsrmRoutingService` + `RoutingController`):** Calls configurable `Routing:OsrmBaseUrl` (`/route/v1/driving/...`) when an assigned provider views job directions.

---

## 2. Routing Configuration (Development vs. Production)

`appsettings.json` sets `"Routing": { "OsrmBaseUrl": "https://router.project-osrm.org" }` solely as a **development default**.

> [!IMPORTANT]
> The public `router.project-osrm.org` demonstration server has no SLA and enforces strict rate limits. **Do not rely on the public demo server for production SLAs.**
> In production, set `Routing__OsrmBaseUrl` to your own self-hosted OSRM instance (`pakistan-latest.osrm`) or approved commercial OSRM endpoint, OR leave `Routing__OsrmBaseUrl` blank to operate strictly with labeled straight-line fallback (`RoutingSource: "HaversineFallback"`).

### Failure & Fallback Labeling
When `Routing:OsrmBaseUrl` is unconfigured, times out, returns HTTP 429/5xx, or finds no road route, `OsrmRoutingService` gracefully returns:
- `RoutingSource: "HaversineFallback"`
- Great-circle straight-line distance (`HaversineDistance.CalculateKm`) clearly distinguished in the API response and UI banner as an **estimated straight-line distance**, never misrepresented as turn-by-turn road distance.

---

## 3. Location Privacy Guarantees

1. Customers may pick an area, drop a map pin, or optionally tap "Use GPS" when creating a service request. Background GPS never overwrites a chosen destination automatically.
2. When an offer is accepted, the confirmed destination coordinates/address become the accepted-job destination (stored in `JobDestinationSnapshots` when script `008` is applied, with backward-compatible fallback to `ServiceRequests`).
3. Customers do **not** continuously track providers, and `GET /api/jobs/{jobId}/directions` is restricted strictly to the assigned active provider.

---

## 4. Reproducible Pakistan-Wide Location Importer

Location catalogue script: `infrastructure/maps/import-scripts/import_pakistan_locations.py`

### Hierarchy & Coverage
Supports full multi-tier administrative records (`Locations` schema from `008_location_catalogue_snapshots_and_announcements.sql`):
`Country` → `Province` → `Division` → `District` → `City` / `Tehsil` → `ServiceArea` / `Locality` / `Neighbourhood`

- **Built-in Verified Baseline:** Covers all 7 provinces/territories (Punjab, Sindh, KP, Balochistan, Islamabad Capital Territory, Gilgit-Baltistan, Azad Jammu and Kashmir), 31 Divisions, 45 Districts, 45 major Cities, and 37 key Urban Service Areas/Localities using verified OpenStreetMap / GeoNames reference coordinates.
- **External Open Datasets (for deep nationwide street/tehsil/village expansion):**
  - `--geonames PK.txt`: Imports official [GeoNames Pakistan dump](https://download.geonames.org/export/dump/) (`PK.txt`, licensed **CC BY 4.0**).
  - `--geojson places.geojson`: Imports OpenStreetMap / Geofabrik `pakistan-latest` extracts converted to GeoJSON FeatureCollection via `osmium` / `ogr2ogr` (licensed **ODbL**; preserve OpenStreetMap attribution).
  - *Note:* The importer does **not** directly read binary `.osm.pbf` files; convert Geofabrik `.osm.pbf` extracts to GeoJSON first before passing `--geojson`.

### Commands
```powershell
# Offline verification without touching SQL Server:
python infrastructure/maps/import-scripts/import_pakistan_locations.py --dry-run

# Repeatable idempotent upsert into an authorized SQL Server database (after 008 schema):
python infrastructure/maps/import-scripts/import_pakistan_locations.py --connection-string "<ODBC_CONN>"
python infrastructure/maps/import-scripts/import_pakistan_locations.py --connection-string "<ODBC_CONN>" --geonames path/to/PK.txt
```
Repeated runs update changed metadata in-place by `(osm_type, osm_id)` or `(parent_location_id, location_type, normalized_name)` without creating duplicate rows, and record audit batches in `LocationImportBatches`.
