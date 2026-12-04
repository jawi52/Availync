"""
Idempotent Pakistan Location Catalogue importer for Availync SQL Server.
Supports importing from a Geofabrik Pakistan GeoJSON/OSM-derived JSON extract
or seeding the baseline Pakistan administrative hierarchy (Country -> Provinces -> Cities -> Areas).

Usage:
  python import_pakistan_locations.py --connection-string "<ODBC_CONN>" [--input path/to/pakistan_places.json]
"""
import argparse
import json
import re
from pathlib import Path

DEFAULT_PAKISTAN_PLACES = {
    "source_name": "Availync-OSM-Pakistan-Baseline",
    "source_version": "2026.12",
    "provinces": [
        {
            "name": "Punjab",
            "lat": 31.1704,
            "lng": 72.7097,
            "cities": [
                {"name": "Lahore", "district": "Lahore", "lat": 31.5204, "lng": 74.3587, "alts": ["Lahaur"]},
                {"name": "Rawalpindi", "district": "Rawalpindi", "lat": 33.5651, "lng": 73.0169, "alts": ["Pindi"]},
                {"name": "Faisalabad", "district": "Faisalabad", "lat": 31.4504, "lng": 73.1350, "alts": ["Lyallpur"]},
                {"name": "Multan", "district": "Multan", "lat": 30.1575, "lng": 71.5249, "alts": []},
                {"name": "Gujranwala", "district": "Gujranwala", "lat": 32.1877, "lng": 74.1945, "alts": []},
                {"name": "Sialkot", "district": "Sialkot", "lat": 32.4945, "lng": 74.5229, "alts": []},
                {"name": "Bahawalpur", "district": "Bahawalpur", "lat": 29.3544, "lng": 71.6911, "alts": []},
                {"name": "Sargodha", "district": "Sargodha", "lat": 32.0740, "lng": 72.6861, "alts": []},
            ],
        },
        {
            "name": "Sindh",
            "lat": 25.8943,
            "lng": 68.5247,
            "cities": [
                {"name": "Karachi", "district": "Karachi", "lat": 24.8607, "lng": 67.0011, "alts": ["KHI"]},
                {"name": "Hyderabad", "district": "Hyderabad", "lat": 25.3960, "lng": 68.3578, "alts": []},
                {"name": "Sukkur", "district": "Sukkur", "lat": 27.7052, "lng": 68.8574, "alts": []},
                {"name": "Larkana", "district": "Larkana", "lat": 27.5590, "lng": 68.2120, "alts": []},
            ],
        },
        {
            "name": "Islamabad Capital Territory",
            "lat": 33.6844,
            "lng": 73.0479,
            "cities": [
                {"name": "Islamabad", "district": "Islamabad", "lat": 33.6844, "lng": 73.0479, "alts": ["ISB"]},
            ],
        },
        {
            "name": "Khyber Pakhtunkhwa",
            "lat": 34.0151,
            "lng": 71.5249,
            "cities": [
                {"name": "Peshawar", "district": "Peshawar", "lat": 34.0151, "lng": 71.5249, "alts": ["Pekhawar"]},
                {"name": "Abbottabad", "district": "Abbottabad", "lat": 34.1688, "lng": 73.2215, "alts": []},
                {"name": "Mardan", "district": "Mardan", "lat": 34.1986, "lng": 72.0404, "alts": []},
                {"name": "Swat (Mingora)", "district": "Swat", "lat": 34.7717, "lng": 72.3602, "alts": ["Mingora"]},
            ],
        },
        {
            "name": "Balochistan",
            "lat": 30.1798,
            "lng": 66.9750,
            "cities": [
                {"name": "Quetta", "district": "Quetta", "lat": 30.1798, "lng": 66.9750, "alts": []},
                {"name": "Gwadar", "district": "Gwadar", "lat": 25.1264, "lng": 62.3225, "alts": []},
                {"name": "Turbat", "district": "Kech", "lat": 26.0081, "lng": 63.0383, "alts": []},
            ],
        },
        {
            "name": "Gilgit-Baltistan",
            "lat": 35.9208,
            "lng": 74.3080,
            "cities": [
                {"name": "Gilgit", "district": "Gilgit", "lat": 35.9208, "lng": 74.3080, "alts": []},
                {"name": "Skardu", "district": "Skardu", "lat": 35.2971, "lng": 75.6333, "alts": []},
            ],
        },
        {
            "name": "Azad Jammu and Kashmir",
            "lat": 34.3700,
            "lng": 73.4711,
            "cities": [
                {"name": "Muzaffarabad", "district": "Muzaffarabad", "lat": 34.3700, "lng": 73.4711, "alts": []},
                {"name": "Mirpur", "district": "Mirpur", "lat": 33.1484, "lng": 73.7518, "alts": []},
            ],
        },
    ],
}


def normalize(value: str) -> str:
    return re.sub(r"\s+", " ", value.strip().lower())


def validate_coords(lat: float, lng: float) -> None:
    if not (-90.0 <= lat <= 90.0) or not (-180.0 <= lng <= 180.0):
        raise ValueError(f"Invalid coordinates ({lat}, {lng})")


def upsert_location(cursor, parent_id, loc_type, name, province, district, city, lat, lng, source_name, source_version):
    validate_coords(lat, lng)
    norm = normalize(name)
    cursor.execute(
        """
        SELECT location_id FROM Locations
        WHERE ((parent_location_id IS NULL AND ? IS NULL) OR parent_location_id = ?)
          AND location_type = ?
          AND normalized_name = ?;
        """,
        (parent_id, parent_id, loc_type, norm),
    )
    row = cursor.fetchone()
    if row:
        return int(row[0])

    cursor.execute(
        """
        INSERT INTO Locations (
            parent_location_id, location_type, name, normalized_name,
            province_name, district_name, city_name, latitude, longitude,
            source_name, source_version, imported_at_utc, is_active
        )
        OUTPUT INSERTED.location_id
        VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, SYSUTCDATETIME(), 1);
        """,
        (parent_id, loc_type, name.strip(), norm, province, district, city, lat, lng, source_name, source_version),
    )
    return int(cursor.fetchone()[0])


def main():
    parser = argparse.ArgumentParser(description="Import Pakistan locations into Availync SQL Server.")
    parser.add_argument("--connection-string", required=True, help="ODBC connection string for SQL Server")
    parser.add_argument("--input", type=Path, default=None, help="Optional JSON file of Pakistan places")
    args = parser.parse_args()

    import pyodbc

    data = json.loads(args.input.read_text(encoding="utf-8")) if args.input else DEFAULT_PAKISTAN_PLACES
    source_name = data.get("source_name", "Availync-OSM-Pakistan")
    source_version = data.get("source_version", "1.0")
    inserted_count = 0

    with pyodbc.connect(args.connection_string) as conn:
        cursor = conn.cursor()
        country_id = upsert_location(
            cursor, None, "Country", "Pakistan", None, None, None, 30.3753, 69.3451, source_name, source_version
        )
        inserted_count += 1

        for prov in data.get("provinces", []):
            prov_id = upsert_location(
                cursor, country_id, "Province", prov["name"], prov["name"], None, None,
                float(prov["lat"]), float(prov["lng"]), source_name, source_version
            )
            inserted_count += 1

            for city in prov.get("cities", []):
                city_id = upsert_location(
                    cursor, prov_id, "City", city["name"], prov["name"], city.get("district"), city["name"],
                    float(city["lat"]), float(city["lng"]), source_name, source_version
                )
                inserted_count += 1

                for alt in city.get("alts", []):
                    cursor.execute(
                        """
                        IF NOT EXISTS (
                            SELECT 1 FROM LocationAlternateNames WHERE location_id = ? AND normalized_name = ?
                        )
                        INSERT INTO LocationAlternateNames (location_id, alternate_name, normalized_name, language_code)
                        VALUES (?, ?, ?, 'en');
                        """,
                        (city_id, normalize(alt), city_id, alt.strip(), normalize(alt)),
                    )

        cursor.execute(
            "INSERT INTO LocationImportBatches (source_name, source_version, record_count) VALUES (?, ?, ?);",
            (source_name, source_version, inserted_count),
        )
        conn.commit()

    print(f"Imported/verified {inserted_count} Pakistan location records from {source_name} ({source_version}).")


if __name__ == "__main__":
    main()
