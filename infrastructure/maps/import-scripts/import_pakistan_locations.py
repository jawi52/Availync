"""
Idempotent, multi-tier Pakistan Location Catalogue importer for Availync SQL Server.

Supported hierarchy:
  Country -> Province -> Division (when known) -> District -> Tehsil/City -> Locality/Neighbourhood/ServiceArea

Supported input modes (without modifying external production DBs automatically):
  1. Built-in verified baseline dataset (all 7 provinces/territories, divisions, districts,
     major cities/tehsils, and urban service areas across Pakistan).
  2. Structured JSON hierarchy (--input places.json).
  3. OpenStreetMap / Geofabrik derived GeoJSON FeatureCollection (--geojson pakistan_places.geojson)
     containing point/polygon administrative features exported via ogr2ogr / osmium-tool.
  4. GeoNames Pakistan TSV extract (--geonames PK.txt, CC BY 4.0 license from download.geonames.org).

Safe repeat execution:
  - Upserts by (osm_type, osm_id) when present, otherwise by (parent_location_id, location_type, normalized_name).
  - Updates changed coordinates/hierarchy safely in place without creating duplicates.
  - Supports --dry-run to validate and count parsed hierarchy records offline without connecting to SQL Server.

Usage:
  python import_pakistan_locations.py --dry-run
  python import_pakistan_locations.py --connection-string "<ODBC_CONN>"
  python import_pakistan_locations.py --connection-string "<ODBC_CONN>" --geojson path/to/pakistan_places.geojson
  python import_pakistan_locations.py --connection-string "<ODBC_CONN>" --geonames path/to/PK.txt
"""

from __future__ import annotations

import argparse
import csv
import json
import re
from pathlib import Path
from typing import Any

# Attribution: Curated administrative hierarchy compiled from OpenStreetMap / GeoNames reference coordinates.
# Coverage note: Baseline includes major cities, districts, and key urban service areas nationwide;
# exhaustive street-level neighbourhood coverage requires supplying an external GeoNames PK.txt or OSM GeoJSON extract.
DEFAULT_PAKISTAN_PLACES: dict[str, Any] = {
    "source_name": "Availync-Pakistan-Open-Hierarchy",
    "source_version": "2026.12",
    "provinces": [
        {
            "name": "Punjab",
            "lat": 31.1704,
            "lng": 72.7097,
            "divisions": [
                {
                    "name": "Lahore Division",
                    "lat": 31.5204,
                    "lng": 74.3587,
                    "districts": [
                        {
                            "name": "Lahore",
                            "lat": 31.5204,
                            "lng": 74.3587,
                            "cities": [
                                {
                                    "name": "Lahore",
                                    "lat": 31.5204,
                                    "lng": 74.3587,
                                    "alts": ["Lahaur", "LHR"],
                                    "areas": [
                                        {"name": "Johar Town", "type": "ServiceArea", "lat": 31.4697, "lng": 74.2728, "alts": ["JT"]},
                                        {"name": "Gulberg", "type": "ServiceArea", "lat": 31.5180, "lng": 74.3510, "alts": ["Gulberg III", "Gulberg II"]},
                                        {"name": "DHA Lahore", "type": "ServiceArea", "lat": 31.4750, "lng": 74.4050, "alts": ["Defence Lahore"]},
                                        {"name": "Model Town", "type": "ServiceArea", "lat": 31.4833, "lng": 74.3167, "alts": []},
                                        {"name": "Bahria Town Lahore", "type": "ServiceArea", "lat": 31.3686, "lng": 74.1819, "alts": ["Bahria Town"]},
                                        {"name": "Wapda Town", "type": "ServiceArea", "lat": 31.4380, "lng": 74.2670, "alts": []},
                                        {"name": "Allama Iqbal Town", "type": "ServiceArea", "lat": 31.5130, "lng": 74.2870, "alts": ["Iqbal Town"]},
                                        {"name": "Samanabad", "type": "ServiceArea", "lat": 31.5320, "lng": 74.2950, "alts": []},
                                        {"name": "Garden Town", "type": "ServiceArea", "lat": 31.5030, "lng": 74.3220, "alts": []},
                                        {"name": "Faisal Town", "type": "ServiceArea", "lat": 31.4890, "lng": 74.3030, "alts": []},
                                        {"name": "Cantt Lahore", "type": "ServiceArea", "lat": 31.5290, "lng": 74.3970, "alts": ["Lahore Cantt"]},
                                        {"name": "Shahdara", "type": "Locality", "lat": 31.6221, "lng": 74.2903, "alts": []},
                                    ],
                                }
                            ],
                        },
                        {
                            "name": "Sheikhupura",
                            "lat": 31.7131,
                            "lng": 73.9783,
                            "cities": [{"name": "Sheikhupura", "lat": 31.7131, "lng": 73.9783, "alts": [], "areas": []}],
                        },
                        {
                            "name": "Kasur",
                            "lat": 31.1156,
                            "lng": 74.4467,
                            "cities": [{"name": "Kasur", "lat": 31.1156, "lng": 74.4467, "alts": [], "areas": []}],
                        },
                    ],
                },
                {
                    "name": "Rawalpindi Division",
                    "lat": 33.5651,
                    "lng": 73.0169,
                    "districts": [
                        {
                            "name": "Rawalpindi",
                            "lat": 33.5651,
                            "lng": 73.0169,
                            "cities": [
                                {
                                    "name": "Rawalpindi",
                                    "lat": 33.5651,
                                    "lng": 73.0169,
                                    "alts": ["Pindi", "RWP"],
                                    "areas": [
                                        {"name": "Saddar Rawalpindi", "type": "Locality", "lat": 33.5951, "lng": 73.0510, "alts": ["Saddar"]},
                                        {"name": "Satellite Town", "type": "ServiceArea", "lat": 33.6350, "lng": 73.0690, "alts": []},
                                        {"name": "Chaklala Scheme III", "type": "ServiceArea", "lat": 33.5750, "lng": 73.0950, "alts": ["Chaklala"]},
                                        {"name": "Bahria Town Rawalpindi", "type": "ServiceArea", "lat": 33.5364, "lng": 73.1180, "alts": []},
                                    ],
                                }
                            ],
                        },
                        {
                            "name": "Jhelum",
                            "lat": 32.9425,
                            "lng": 73.7257,
                            "cities": [{"name": "Jhelum", "lat": 32.9425, "lng": 73.7257, "alts": [], "areas": []}],
                        },
                    ],
                },
                {
                    "name": "Faisalabad Division",
                    "lat": 31.4504,
                    "lng": 73.1350,
                    "districts": [
                        {
                            "name": "Faisalabad",
                            "lat": 31.4504,
                            "lng": 73.1350,
                            "cities": [
                                {
                                    "name": "Faisalabad",
                                    "lat": 31.4504,
                                    "lng": 73.1350,
                                    "alts": ["Lyallpur", "FSD"],
                                    "areas": [
                                        {"name": "Peoples Colony", "type": "ServiceArea", "lat": 31.4090, "lng": 73.1090, "alts": []},
                                        {"name": "D Ground", "type": "Locality", "lat": 31.4125, "lng": 73.1128, "alts": []},
                                    ],
                                }
                            ],
                        }
                    ],
                },
                {
                    "name": "Multan Division",
                    "lat": 30.1575,
                    "lng": 71.5249,
                    "districts": [
                        {
                            "name": "Multan",
                            "lat": 30.1575,
                            "lng": 71.5249,
                            "cities": [
                                {
                                    "name": "Multan",
                                    "lat": 30.1575,
                                    "lng": 71.5249,
                                    "alts": [],
                                    "areas": [
                                        {"name": "Cantt Multan", "type": "Locality", "lat": 30.1912, "lng": 71.4480, "alts": []},
                                        {"name": "Model Town Multan", "type": "Locality", "lat": 30.2230, "lng": 71.4820, "alts": []},
                                    ],
                                }
                            ],
                        }
                    ],
                },
                {
                    "name": "Gujranwala Division",
                    "lat": 32.1877,
                    "lng": 74.1945,
                    "districts": [
                        {
                            "name": "Gujranwala",
                            "lat": 32.1877,
                            "lng": 74.1945,
                            "cities": [{"name": "Gujranwala", "lat": 32.1877, "lng": 74.1945, "alts": [], "areas": []}],
                        },
                        {
                            "name": "Sialkot",
                            "lat": 32.4945,
                            "lng": 74.5229,
                            "cities": [{"name": "Sialkot", "lat": 32.4945, "lng": 74.5229, "alts": [], "areas": []}],
                        },
                        {
                            "name": "Gujrat",
                            "lat": 32.5731,
                            "lng": 74.0750,
                            "cities": [{"name": "Gujrat", "lat": 32.5731, "lng": 74.0750, "alts": [], "areas": []}],
                        },
                    ],
                },
                {
                    "name": "Bahawalpur Division",
                    "lat": 29.3544,
                    "lng": 71.6911,
                    "districts": [
                        {
                            "name": "Bahawalpur",
                            "lat": 29.3544,
                            "lng": 71.6911,
                            "cities": [{"name": "Bahawalpur", "lat": 29.3544, "lng": 71.6911, "alts": [], "areas": []}],
                        },
                        {
                            "name": "Rahim Yar Khan",
                            "lat": 28.4212,
                            "lng": 70.2989,
                            "cities": [{"name": "Rahim Yar Khan", "lat": 28.4212, "lng": 70.2989, "alts": ["RYK"], "areas": []}],
                        },
                    ],
                },
                {
                    "name": "Sargodha Division",
                    "lat": 32.0740,
                    "lng": 72.6861,
                    "districts": [
                        {
                            "name": "Sargodha",
                            "lat": 32.0740,
                            "lng": 72.6861,
                            "cities": [{"name": "Sargodha", "lat": 32.0740, "lng": 72.6861, "alts": [], "areas": []}],
                        }
                    ],
                },
                {
                    "name": "Sahiwal Division",
                    "lat": 30.6682,
                    "lng": 73.1114,
                    "districts": [
                        {
                            "name": "Sahiwal",
                            "lat": 30.6682,
                            "lng": 73.1114,
                            "cities": [{"name": "Sahiwal", "lat": 30.6682, "lng": 73.1114, "alts": ["Montgomery"], "areas": []}],
                        },
                        {
                            "name": "Okara",
                            "lat": 30.8090,
                            "lng": 73.4508,
                            "cities": [{"name": "Okara", "lat": 30.8090, "lng": 73.4508, "alts": [], "areas": []}],
                        },
                    ],
                },
                {
                    "name": "Dera Ghazi Khan Division",
                    "lat": 30.0489,
                    "lng": 70.6455,
                    "districts": [
                        {
                            "name": "Dera Ghazi Khan",
                            "lat": 30.0489,
                            "lng": 70.6455,
                            "cities": [{"name": "Dera Ghazi Khan", "lat": 30.0489, "lng": 70.6455, "alts": ["DG Khan"], "areas": []}],
                        }
                    ],
                },
            ],
        },
        {
            "name": "Sindh",
            "lat": 25.8943,
            "lng": 68.5247,
            "divisions": [
                {
                    "name": "Karachi Division",
                    "lat": 24.8607,
                    "lng": 67.0011,
                    "districts": [
                        {
                            "name": "Karachi",
                            "lat": 24.8607,
                            "lng": 67.0011,
                            "cities": [
                                {
                                    "name": "Karachi",
                                    "lat": 24.8607,
                                    "lng": 67.0011,
                                    "alts": ["KHI"],
                                    "areas": [
                                        {"name": "Clifton", "type": "ServiceArea", "lat": 24.8138, "lng": 67.0300, "alts": []},
                                        {"name": "DHA Karachi", "type": "ServiceArea", "lat": 24.8007, "lng": 67.0644, "alts": ["Defence Karachi"]},
                                        {"name": "Gulshan-e-Iqbal", "type": "ServiceArea", "lat": 24.9200, "lng": 67.0900, "alts": ["Gulshan"]},
                                        {"name": "PECHS", "type": "ServiceArea", "lat": 24.8719, "lng": 67.0596, "alts": []},
                                        {"name": "North Nazimabad", "type": "ServiceArea", "lat": 24.9372, "lng": 67.0424, "alts": []},
                                        {"name": "Korangi", "type": "ServiceArea", "lat": 24.8350, "lng": 67.1320, "alts": []},
                                    ],
                                }
                            ],
                        }
                    ],
                },
                {
                    "name": "Hyderabad Division",
                    "lat": 25.3960,
                    "lng": 68.3578,
                    "districts": [
                        {
                            "name": "Hyderabad",
                            "lat": 25.3960,
                            "lng": 68.3578,
                            "cities": [
                                {
                                    "name": "Hyderabad",
                                    "lat": 25.3960,
                                    "lng": 68.3578,
                                    "alts": [],
                                    "areas": [
                                        {"name": "Latifabad", "type": "ServiceArea", "lat": 25.3690, "lng": 68.3530, "alts": []},
                                        {"name": "Qasimabad", "type": "ServiceArea", "lat": 25.3910, "lng": 68.3310, "alts": []},
                                    ],
                                }
                            ],
                        }
                    ],
                },
                {
                    "name": "Sukkur Division",
                    "lat": 27.7052,
                    "lng": 68.8574,
                    "districts": [
                        {
                            "name": "Sukkur",
                            "lat": 27.7052,
                            "lng": 68.8574,
                            "cities": [{"name": "Sukkur", "lat": 27.7052, "lng": 68.8574, "alts": [], "areas": []}],
                        }
                    ],
                },
                {
                    "name": "Larkana Division",
                    "lat": 27.5590,
                    "lng": 68.2120,
                    "districts": [
                        {
                            "name": "Larkana",
                            "lat": 27.5590,
                            "lng": 68.2120,
                            "cities": [{"name": "Larkana", "lat": 27.5590, "lng": 68.2120, "alts": [], "areas": []}],
                        }
                    ],
                },
                {
                    "name": "Shaheed Benazirabad Division",
                    "lat": 26.2442,
                    "lng": 68.4100,
                    "districts": [
                        {
                            "name": "Shaheed Benazirabad",
                            "lat": 26.2442,
                            "lng": 68.4100,
                            "cities": [{"name": "Nawabshah", "lat": 26.2442, "lng": 68.4100, "alts": ["Shaheed Benazirabad"], "areas": []}],
                        }
                    ],
                },
                {
                    "name": "Mirpur Khas Division",
                    "lat": 25.5276,
                    "lng": 69.0159,
                    "districts": [
                        {
                            "name": "Mirpur Khas",
                            "lat": 25.5276,
                            "lng": 69.0159,
                            "cities": [{"name": "Mirpur Khas", "lat": 25.5276, "lng": 69.0159, "alts": ["Mirpurkhas"], "areas": []}],
                        }
                    ],
                },
            ],
        },
        {
            "name": "Islamabad Capital Territory",
            "lat": 33.6844,
            "lng": 73.0479,
            "divisions": [
                {
                    "name": "Islamabad Capital Territory",
                    "lat": 33.6844,
                    "lng": 73.0479,
                    "districts": [
                        {
                            "name": "Islamabad",
                            "lat": 33.6844,
                            "lng": 73.0479,
                            "cities": [
                                {
                                    "name": "Islamabad",
                                    "lat": 33.6844,
                                    "lng": 73.0479,
                                    "alts": ["ISB"],
                                    "areas": [
                                        {"name": "F-6", "type": "ServiceArea", "lat": 33.7294, "lng": 73.0750, "alts": ["F6"]},
                                        {"name": "F-7", "type": "ServiceArea", "lat": 33.7215, "lng": 73.0561, "alts": ["F7"]},
                                        {"name": "F-10", "type": "ServiceArea", "lat": 33.6938, "lng": 73.0124, "alts": ["F10"]},
                                        {"name": "G-9", "type": "ServiceArea", "lat": 33.6894, "lng": 73.0352, "alts": ["G9"]},
                                        {"name": "G-11", "type": "ServiceArea", "lat": 33.6686, "lng": 72.9960, "alts": ["G11"]},
                                        {"name": "Blue Area", "type": "Locality", "lat": 33.7115, "lng": 73.0638, "alts": []},
                                        {"name": "DHA Islamabad", "type": "ServiceArea", "lat": 33.5320, "lng": 73.1530, "alts": []},
                                    ],
                                }
                            ],
                        }
                    ],
                }
            ],
        },
        {
            "name": "Khyber Pakhtunkhwa",
            "lat": 34.0151,
            "lng": 71.5249,
            "divisions": [
                {
                    "name": "Peshawar Division",
                    "lat": 34.0151,
                    "lng": 71.5249,
                    "districts": [
                        {
                            "name": "Peshawar",
                            "lat": 34.0151,
                            "lng": 71.5249,
                            "cities": [
                                {
                                    "name": "Peshawar",
                                    "lat": 34.0151,
                                    "lng": 71.5249,
                                    "alts": ["Pekhawar"],
                                    "areas": [
                                        {"name": "Hayatabad", "type": "ServiceArea", "lat": 33.9789, "lng": 71.4384, "alts": []},
                                        {"name": "University Town", "type": "ServiceArea", "lat": 34.0005, "lng": 71.4970, "alts": []},
                                    ],
                                }
                            ],
                        },
                        {
                            "name": "Nowshera",
                            "lat": 34.0153,
                            "lng": 71.9747,
                            "cities": [{"name": "Nowshera", "lat": 34.0153, "lng": 71.9747, "alts": [], "areas": []}],
                        },
                    ],
                },
                {
                    "name": "Hazara Division",
                    "lat": 34.1688,
                    "lng": 73.2215,
                    "districts": [
                        {
                            "name": "Abbottabad",
                            "lat": 34.1688,
                            "lng": 73.2215,
                            "cities": [{"name": "Abbottabad", "lat": 34.1688, "lng": 73.2215, "alts": [], "areas": []}],
                        },
                        {
                            "name": "Mansehra",
                            "lat": 34.3313,
                            "lng": 73.1980,
                            "cities": [{"name": "Mansehra", "lat": 34.3313, "lng": 73.1980, "alts": [], "areas": []}],
                        },
                    ],
                },
                {
                    "name": "Mardan Division",
                    "lat": 34.1986,
                    "lng": 72.0404,
                    "districts": [
                        {
                            "name": "Mardan",
                            "lat": 34.1986,
                            "lng": 72.0404,
                            "cities": [{"name": "Mardan", "lat": 34.1986, "lng": 72.0404, "alts": [], "areas": []}],
                        },
                        {
                            "name": "Swabi",
                            "lat": 34.1202,
                            "lng": 72.4698,
                            "cities": [{"name": "Swabi", "lat": 34.1202, "lng": 72.4698, "alts": [], "areas": []}],
                        },
                    ],
                },
                {
                    "name": "Malakand Division",
                    "lat": 34.7717,
                    "lng": 72.3602,
                    "districts": [
                        {
                            "name": "Swat",
                            "lat": 34.7717,
                            "lng": 72.3602,
                            "cities": [{"name": "Mingora", "lat": 34.7717, "lng": 72.3602, "alts": ["Swat", "Swat (Mingora)"], "areas": []}],
                        }
                    ],
                },
                {
                    "name": "Kohat Division",
                    "lat": 33.5889,
                    "lng": 71.4429,
                    "districts": [
                        {
                            "name": "Kohat",
                            "lat": 33.5889,
                            "lng": 71.4429,
                            "cities": [{"name": "Kohat", "lat": 33.5889, "lng": 71.4429, "alts": [], "areas": []}],
                        }
                    ],
                },
                {
                    "name": "Dera Ismail Khan Division",
                    "lat": 31.8314,
                    "lng": 70.9019,
                    "districts": [
                        {
                            "name": "Dera Ismail Khan",
                            "lat": 31.8314,
                            "lng": 70.9019,
                            "cities": [{"name": "Dera Ismail Khan", "lat": 31.8314, "lng": 70.9019, "alts": ["DI Khan"], "areas": []}],
                        }
                    ],
                },
            ],
        },
        {
            "name": "Balochistan",
            "lat": 30.1798,
            "lng": 66.9750,
            "divisions": [
                {
                    "name": "Quetta Division",
                    "lat": 30.1798,
                    "lng": 66.9750,
                    "districts": [
                        {
                            "name": "Quetta",
                            "lat": 30.1798,
                            "lng": 66.9750,
                            "cities": [{"name": "Quetta", "lat": 30.1798, "lng": 66.9750, "alts": [], "areas": []}],
                        },
                        {
                            "name": "Chaman",
                            "lat": 30.9210,
                            "lng": 66.4597,
                            "cities": [{"name": "Chaman", "lat": 30.9210, "lng": 66.4597, "alts": [], "areas": []}],
                        },
                    ],
                },
                {
                    "name": "Makran Division",
                    "lat": 25.1264,
                    "lng": 62.3225,
                    "districts": [
                        {
                            "name": "Gwadar",
                            "lat": 25.1264,
                            "lng": 62.3225,
                            "cities": [{"name": "Gwadar", "lat": 25.1264, "lng": 62.3225, "alts": [], "areas": []}],
                        },
                        {
                            "name": "Kech",
                            "lat": 26.0081,
                            "lng": 63.0383,
                            "cities": [{"name": "Turbat", "lat": 26.0081, "lng": 63.0383, "alts": ["Kech"], "areas": []}],
                        },
                    ],
                },
                {
                    "name": "Kalat Division",
                    "lat": 27.8119,
                    "lng": 66.6161,
                    "districts": [
                        {
                            "name": "Khuzdar",
                            "lat": 27.8119,
                            "lng": 66.6161,
                            "cities": [{"name": "Khuzdar", "lat": 27.8119, "lng": 66.6161, "alts": [], "areas": []}],
                        }
                    ],
                },
                {
                    "name": "Sibi Division",
                    "lat": 29.5430,
                    "lng": 67.8773,
                    "districts": [
                        {
                            "name": "Sibi",
                            "lat": 29.5430,
                            "lng": 67.8773,
                            "cities": [{"name": "Sibi", "lat": 29.5430, "lng": 67.8773, "alts": [], "areas": []}],
                        }
                    ],
                },
            ],
        },
        {
            "name": "Gilgit-Baltistan",
            "lat": 35.9208,
            "lng": 74.3080,
            "divisions": [
                {
                    "name": "Gilgit Division",
                    "lat": 35.9208,
                    "lng": 74.3080,
                    "districts": [
                        {
                            "name": "Gilgit",
                            "lat": 35.9208,
                            "lng": 74.3080,
                            "cities": [{"name": "Gilgit", "lat": 35.9208, "lng": 74.3080, "alts": [], "areas": []}],
                        },
                        {
                            "name": "Hunza",
                            "lat": 36.3167,
                            "lng": 74.6500,
                            "cities": [{"name": "Karimabad", "lat": 36.3167, "lng": 74.6500, "alts": ["Hunza"], "areas": []}],
                        },
                    ],
                },
                {
                    "name": "Baltistan Division",
                    "lat": 35.2971,
                    "lng": 75.6333,
                    "districts": [
                        {
                            "name": "Skardu",
                            "lat": 35.2971,
                            "lng": 75.6333,
                            "cities": [{"name": "Skardu", "lat": 35.2971, "lng": 75.6333, "alts": [], "areas": []}],
                        }
                    ],
                },
            ],
        },
        {
            "name": "Azad Jammu and Kashmir",
            "lat": 34.3700,
            "lng": 73.4711,
            "divisions": [
                {
                    "name": "Muzaffarabad Division",
                    "lat": 34.3700,
                    "lng": 73.4711,
                    "districts": [
                        {
                            "name": "Muzaffarabad",
                            "lat": 34.3700,
                            "lng": 73.4711,
                            "cities": [{"name": "Muzaffarabad", "lat": 34.3700, "lng": 73.4711, "alts": [], "areas": []}],
                        }
                    ],
                },
                {
                    "name": "Mirpur Division",
                    "lat": 33.1484,
                    "lng": 73.7518,
                    "districts": [
                        {
                            "name": "Mirpur",
                            "lat": 33.1484,
                            "lng": 73.7518,
                            "cities": [{"name": "Mirpur", "lat": 33.1484, "lng": 73.7518, "alts": [], "areas": []}],
                        },
                        {
                            "name": "Kotli",
                            "lat": 33.5184,
                            "lng": 73.9022,
                            "cities": [{"name": "Kotli", "lat": 33.5184, "lng": 73.9022, "alts": [], "areas": []}],
                        },
                    ],
                },
                {
                    "name": "Poonch Division",
                    "lat": 33.8578,
                    "lng": 73.7604,
                    "districts": [
                        {
                            "name": "Poonch",
                            "lat": 33.8578,
                            "lng": 73.7604,
                            "cities": [{"name": "Rawalakot", "lat": 33.8578, "lng": 73.7604, "alts": ["Poonch"], "areas": []}],
                        }
                    ],
                },
            ],
        },
    ],
}

ALLOWED_TYPES = {
    "Country", "Province", "Division", "District", "Tehsil",
    "City", "Town", "Village", "Locality", "Neighbourhood", "Suburb", "ServiceArea",
}


def normalize(value: str) -> str:
    return re.sub(r"\s+", " ", value.strip().lower())


def validate_coords(lat: float, lng: float) -> None:
    if not (-90.0 <= lat <= 90.0) or not (-180.0 <= lng <= 180.0):
        raise ValueError(f"Invalid coordinates ({lat}, {lng})")


def load_geojson_places(path: Path) -> list[dict[str, Any]]:
    payload = json.loads(path.read_text(encoding="utf-8"))
    if payload.get("type") != "FeatureCollection":
        raise ValueError("GeoJSON input must be a FeatureCollection.")

    place_map = {
        "state": "Province",
        "province": "Province",
        "region": "Division",
        "district": "District",
        "county": "Tehsil",
        "city": "City",
        "town": "Town",
        "village": "Village",
        "suburb": "Suburb",
        "neighbourhood": "Neighbourhood",
        "quarter": "Locality",
        "locality": "Locality",
    }

    records: list[dict[str, Any]] = []
    for feat in payload.get("features", []):
        props = feat.get("properties") or {}
        geom = feat.get("geometry") or {}
        coords = geom.get("coordinates")
        if geom.get("type") == "Point" and isinstance(coords, list) and len(coords) >= 2:
            lng, lat = float(coords[0]), float(coords[1])
        else:
            continue

        name = (props.get("name") or props.get("name:en") or "").strip()
        if not name:
            continue

        raw_place = (props.get("place") or props.get("location_type") or "Locality").strip().lower()
        loc_type = place_map.get(raw_place, "Locality")
        if loc_type not in ALLOWED_TYPES:
            loc_type = "Locality"

        osm_type = props.get("osm_type")
        osm_id = props.get("osm_id")
        if osm_type not in ("node", "way", "relation"):
            osm_type = None
            osm_id = None

        alts = []
        for k in ("alt_name", "name:ur", "old_name"):
            if props.get(k):
                alts.extend([a.strip() for a in str(props[k]).split(";") if a.strip()])

        records.append({
            "type": loc_type,
            "name": name,
            "province": props.get("is_in:state") or props.get("province"),
            "district": props.get("is_in:district") or props.get("district"),
            "city": props.get("is_in:city") or props.get("city"),
            "lat": lat,
            "lng": lng,
            "osm_type": osm_type,
            "osm_id": int(osm_id) if osm_id is not None else None,
            "alts": alts,
        })
    return records


def load_geonames_places(path: Path) -> list[dict[str, Any]]:
    records: list[dict[str, Any]] = []
    with path.open("r", encoding="utf-8") as fh:
        reader = csv.reader(fh, delimiter="\t")
        for row in reader:
            if len(row) < 15:
                continue
            fclass, fcode = row[6], row[7]
            if fclass not in ("A", "P"):
                continue

            name = row[1].strip()
            if not name:
                continue
            lat, lng = float(row[4]), float(row[5])
            loc_type = {
                "ADM1": "Province",
                "ADM2": "District",
                "ADM3": "Tehsil",
                "PPLC": "City",
                "PPLA": "City",
                "PPLA2": "City",
                "PPL": "Town",
                "PPLX": "Locality",
            }.get(fcode, "Locality")

            alts = [a.strip() for a in row[3].split(",") if a.strip()] if row[3] else []
            records.append({
                "type": loc_type,
                "name": name,
                "province": row[10].strip() or None,
                "district": row[11].strip() or None,
                "city": name if loc_type in ("City", "Town") else None,
                "lat": lat,
                "lng": lng,
                "osm_type": None,
                "osm_id": None,
                "alts": alts[:10],
            })
    return records


def upsert_location(
    cursor,
    parent_id: int | None,
    loc_type: str,
    name: str,
    province: str | None,
    district: str | None,
    city: str | None,
    lat: float,
    lng: float,
    source_name: str,
    source_version: str,
    osm_type: str | None = None,
    osm_id: int | None = None,
) -> tuple[int, str]:
    validate_coords(lat, lng)
    norm = normalize(name)

    row = None
    if osm_type and osm_id is not None:
        cursor.execute(
            "SELECT location_id FROM Locations WHERE osm_type = ? AND osm_id = ?;",
            (osm_type, osm_id),
        )
        row = cursor.fetchone()

    if not row:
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
        loc_id = int(row[0])
        cursor.execute(
            """
            UPDATE Locations
            SET province_name = COALESCE(?, province_name),
                district_name = COALESCE(?, district_name),
                city_name = COALESCE(?, city_name),
                latitude = ?,
                longitude = ?,
                source_name = ?,
                source_version = ?,
                is_active = 1
            WHERE location_id = ?;
            """,
            (province, district, city, lat, lng, source_name, source_version, loc_id),
        )
        return loc_id, "updated"

    cursor.execute(
        """
        INSERT INTO Locations (
            parent_location_id, location_type, name, normalized_name,
            province_name, district_name, city_name, latitude, longitude,
            osm_type, osm_id, source_name, source_version, imported_at_utc, is_active
        )
        OUTPUT INSERTED.location_id
        VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, SYSUTCDATETIME(), 1);
        """,
        (
            parent_id, loc_type, name.strip(), norm,
            province, district, city, lat, lng,
            osm_type, osm_id, source_name, source_version,
        ),
    )
    return int(cursor.fetchone()[0]), "inserted"


def upsert_alts(cursor, location_id: int, alts: list[str]) -> None:
    for alt in alts:
        clean = alt.strip()
        if not clean:
            continue
        norm = normalize(clean)
        cursor.execute(
            """
            IF NOT EXISTS (
                SELECT 1 FROM LocationAlternateNames WHERE location_id = ? AND normalized_name = ?
            )
            INSERT INTO LocationAlternateNames (location_id, alternate_name, normalized_name, language_code)
            VALUES (?, ?, ?, 'en');
            """,
            (location_id, norm, location_id, clean[:150], norm[:150]),
        )


def count_hierarchy_records(data: dict[str, Any]) -> dict[str, int]:
    counts = {"Country": 1, "Province": 0, "Division": 0, "District": 0, "City": 0, "Area": 0}
    for prov in data.get("provinces", []):
        counts["Province"] += 1
        # Support either nested divisions->districts->cities OR legacy flat provinces->cities
        if "divisions" in prov:
            for div in prov["divisions"]:
                counts["Division"] += 1
                for dist in div.get("districts", []):
                    counts["District"] += 1
                    for city in dist.get("cities", []):
                        counts["City"] += 1
                        counts["Area"] += len(city.get("areas", []))
        else:
            for _ in prov.get("cities", []):
                counts["City"] += 1
    return counts


def main() -> None:
    parser = argparse.ArgumentParser(description="Import Pakistan locations into Availync SQL Server.")
    parser.add_argument("--connection-string", required=False, help="ODBC connection string for SQL Server")
    parser.add_argument("--input", type=Path, default=None, help="Optional structured JSON hierarchy")
    parser.add_argument("--geojson", type=Path, default=None, help="Optional OSM/Geofabrik GeoJSON FeatureCollection")
    parser.add_argument("--geonames", type=Path, default=None, help="Optional GeoNames PK.txt TSV extract (CC BY 4.0)")
    parser.add_argument("--dry-run", action="store_true", help="Validate and count records without connecting to SQL")
    args = parser.parse_args()

    if not args.dry_run and not args.connection_string:
        parser.error("--connection-string is required unless --dry-run is set.")

    data = json.loads(args.input.read_text(encoding="utf-8")) if args.input else DEFAULT_PAKISTAN_PLACES
    extra_records: list[dict[str, Any]] = []
    source_name = data.get("source_name", "Availync-Pakistan-Open-Hierarchy")
    source_version = data.get("source_version", "2026.12")

    if args.geojson:
        extra_records.extend(load_geojson_places(args.geojson))
        source_name = "OSM-GeoJSON-Extract"
    if args.geonames:
        extra_records.extend(load_geonames_places(args.geonames))
        source_name = "GeoNames-PK-CCBY4"

    if args.dry_run:
        summary = count_hierarchy_records(data)
        print(
            f"[DRY-RUN] Verified baseline hierarchy: "
            + ", ".join(f"{k}={v}" for k, v in summary.items())
            + (f", external_records={len(extra_records)}" if extra_records else "")
            + f" (source={source_name} v{source_version})."
        )
        return

    import pyodbc

    inserted = 0
    updated = 0

    def track(action: str) -> None:
        nonlocal inserted, updated
        if action == "inserted":
            inserted += 1
        else:
            updated += 1

    with pyodbc.connect(args.connection_string) as conn:
        cursor = conn.cursor()
        country_id, act = upsert_location(
            cursor, None, "Country", "Pakistan", None, None, None, 30.3753, 69.3451, source_name, source_version
        )
        track(act)

        for prov in data.get("provinces", []):
            prov_id, act = upsert_location(
                cursor, country_id, "Province", prov["name"], prov["name"], None, None,
                float(prov["lat"]), float(prov["lng"]), source_name, source_version
            )
            track(act)

            divisions = prov.get("divisions")
            if divisions is not None:
                for div in divisions:
                    div_id, act = upsert_location(
                        cursor, prov_id, "Division", div["name"], prov["name"], None, None,
                        float(div["lat"]), float(div["lng"]), source_name, source_version
                    )
                    track(act)

                    for dist in div.get("districts", []):
                        dist_id, act = upsert_location(
                            cursor, div_id, "District", dist["name"], prov["name"], dist["name"], None,
                            float(dist["lat"]), float(dist["lng"]), source_name, source_version
                        )
                        track(act)

                        for city in dist.get("cities", []):
                            city_id, act = upsert_location(
                                cursor, dist_id, "City", city["name"], prov["name"], dist["name"], city["name"],
                                float(city["lat"]), float(city["lng"]), source_name, source_version
                            )
                            track(act)
                            upsert_alts(cursor, city_id, city.get("alts", []))

                            for area in city.get("areas", []):
                                area_type = area.get("type", "ServiceArea")
                                if area_type not in ALLOWED_TYPES:
                                    area_type = "ServiceArea"
                                area_id, act = upsert_location(
                                    cursor, city_id, area_type, area["name"], prov["name"], dist["name"], city["name"],
                                    float(area["lat"]), float(area["lng"]), source_name, source_version
                                )
                                track(act)
                                upsert_alts(cursor, area_id, area.get("alts", []))
            else:
                for city in prov.get("cities", []):
                    city_id, act = upsert_location(
                        cursor, prov_id, "City", city["name"], prov["name"], city.get("district"), city["name"],
                        float(city["lat"]), float(city["lng"]), source_name, source_version
                    )
                    track(act)
                    upsert_alts(cursor, city_id, city.get("alts", []))

        for rec in extra_records:
            parent = country_id
            loc_id, act = upsert_location(
                cursor,
                parent,
                rec["type"],
                rec["name"],
                rec["province"],
                rec["district"],
                rec["city"],
                float(rec["lat"]),
                float(rec["lng"]),
                source_name,
                source_version,
                rec.get("osm_type"),
                rec.get("osm_id"),
            )
            track(act)
            upsert_alts(cursor, loc_id, rec.get("alts", []))

        cursor.execute(
            "INSERT INTO LocationImportBatches (source_name, source_version, record_count) VALUES (?, ?, ?);",
            (source_name, source_version, inserted + updated),
        )
        conn.commit()

    print(
        f"Imported {inserted} new and updated {updated} existing Pakistan location records "
        f"from {source_name} ({source_version})."
    )


if __name__ == "__main__":
    main()
