# Availync Search API (U3)

Base route: `/api/search`. JSON uses camelCase. Search requires the engine to finish loading at startup; while it is unavailable, endpoints return `503`.

## Autocomplete

`GET /api/search/autocomplete?q=pl&type=category&limit=8`

Response `200`:

```json
{
  "query": "pl",
  "type": "category",
  "categoryId": null,
  "suggestions": ["Plumbing"]
}
```

For skills, pass the category:

`GET /api/search/autocomplete?q=pipe&type=skill&categoryId=3`

`type` must be `category` or `skill`; `categoryId` is required for skill autocomplete; `limit` is 1–20. Invalid values return `400` with an `errors` array.

## Exact search

`POST /api/search`

Request:

```json
{
  "categoryId": 3,
  "requiredSkillIds": [12, 14],
  "customerLatitude": 31.5204,
  "customerLongitude": 74.3587,
  "searchRadiusKm": 10,
  "requestedStartUtc": "2026-12-01T10:00:00Z",
  "requestedEndUtc": "2026-12-01T12:00:00Z",
  "budget": 5000,
  "minRating": 4,
  "minExperienceYears": 2,
  "topK": 10
}
```

`requestedStartUtc` and `requestedEndUtc` are optional but must be supplied together as UTC. Other optional filters may be `null` or omitted. `requiredSkillIds` may be empty.

Response `200` includes ranked `results` (provider summary, score, distance, budget status, quote, reasons and relaxation labels), cumulative `stageFunnel`, `independentCounts`, `diagnosis`, `relaxationSuggestions` and `appliedRelaxations`.

## Accepted relaxations

`POST /api/search/relaxed`

Request:

```json
{
  "query": {
    "categoryId": 3,
    "requiredSkillIds": [],
    "customerLatitude": 31.5204,
    "customerLongitude": 74.3587,
    "searchRadiusKm": 5,
    "topK": 10
  },
  "acceptedRelaxations": {
    "searchRadiusKm": 10,
    "minRating": null,
    "budget": null
  }
}
```

Only provide relaxations the customer accepted. A result that did not match the original query includes `relaxedRequirements` and `isRelaxed: true`.

## Engine administration and health

- `GET /api/search/engine/health` — anonymous readiness and index counts.
- `POST /api/search/engine/rebuild` — Admin policy required; reloads provider/catalogue data and atomically publishes a fresh snapshot.

Provider changes should call `IProviderIndexRefresher.RefreshProviderAsync(providerId)`. A provider that is no longer Active is removed from the next published snapshot.

## Status codes

- `200`: request completed.
- `400`: invalid request or field validation errors (`{ "errors": [ ... ] }`).
- `401`: not authenticated for a protected operation.
- `403`: authenticated but not authorized (admin rebuild).
- `503`: search engine has not initialized.
- `500`: unexpected server/database failure.