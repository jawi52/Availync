# Availability API (R3)

All routes in this document are provider-self-service routes. The authenticated provider's user ID is taken from the server-side `ICurrentUser` principal. No route accepts a provider ID, so a caller cannot select another provider's schedule by changing a request parameter.

Every route requires `VerifiedActiveUser`. Availability is intentionally available to a verified account that has created its provider profile even while the profile is still Draft. Requiring an already-active Provider policy here would create an onboarding deadlock because provider activation itself requires weekly availability. Repository operations remain scoped to the authenticated provider ID and return 404 when no provider profile exists.

Base path: `/api/provider/availability`

## Time contract

- Weekly rules are already expressed in Pakistan local wall-clock time as integer minutes since midnight. Day `0` is Sunday and day `6` is Saturday. `1440` means the end of that local day. No `DateTime` conversion is applied to these values.
- Exceptions and preview bounds must be UTC timestamps with `Z` or `+00:00`. The database stores exception values in `DATETIME2(0)`, so the API requires whole-second precision and rejects fractional seconds rather than allowing SQL Server to round them.
- Ranges use half-open interval semantics: `[start, end)`. An end exactly equal to the next interval's start does not overlap.

## GET `/rules`

Returns the authenticated provider's weekly rules, ordered by day and start minute.

Example response:

```json
[
  { "dayOfWeek": 1, "startMinute": 540, "endMinute": 1020 },
  { "dayOfWeek": 3, "startMinute": 600, "endMinute": 900 }
]
```

## PUT `/rules`

Replaces the complete weekly rule set atomically. An empty array clears all weekly rules.

Request:

```json
{
  "rules": [
    { "dayOfWeek": 1, "startMinute": 540, "endMinute": 720 },
    { "dayOfWeek": 1, "startMinute": 700, "endMinute": 1020 }
  ]
}
```

The API validates `0 <= dayOfWeek <= 6` and `0 <= startMinute < endMinute <= 1440`. It sorts and merges overlapping or touching rules for the same day before saving. The example becomes one Monday interval from minute 540 to 1020.

The repository opens one SQL transaction, locks the matching `ProviderProfiles` row using `WITH (UPDLOCK, HOLDLOCK)`, deletes the previous rules, inserts the normalized set, and commits. This serializes concurrent replacements for the same provider even when the provider currently has no rule rows. The database unique index remains the final duplicate guard; SQL Server unique-key errors are mapped to HTTP 409.

Success: `200 OK` with the normalized saved rules. The provider index refresher is invoked after the commit.

## GET `/exceptions`

Returns exceptions for the authenticated provider. Optional `from` and `to` query parameters must be supplied together and must be UTC. The query returns intervals intersecting `[from, to)`.

Example:

`GET /api/provider/availability/exceptions?from=2026-12-01T00:00:00Z&to=2026-12-08T00:00:00Z`

Response:

```json
[
  {
    "exceptionId": 42,
    "startsAtUtc": "2026-12-03T04:00:00Z",
    "endsAtUtc": "2026-12-03T10:00:00Z",
    "isAvailable": false,
    "reason": "Personal commitment"
  }
]
```

## POST `/exceptions`

Creates a one-off exception. `isAvailable: true` adds availability; `false` blocks it. Blocks win if positive and blocked exceptions overlap. Overlapping exceptions are permitted; an exact duplicate is rejected by the database unique index.

Request:

```json
{
  "startsAtUtc": "2026-12-03T04:00:00Z",
  "endsAtUtc": "2026-12-03T10:00:00Z",
  "isAvailable": false,
  "reason": "Personal commitment"
}
```

Success: `201 Created` with `{ "exceptionId": 42 }`. The provider index refresher is invoked after the insert. Duplicate exact exception: `409 Conflict`.

## DELETE `/exceptions/{exceptionId}`

Deletes only an exception whose `exception_id` and `provider_user_id` both match. This is the ownership check at the data boundary as well as at the API identity boundary.

Success: `204 No Content`. Unknown IDs and IDs belonging to another provider both return `404 Not Found`. The provider index refresher is invoked after a successful delete.

## GET `/preview?from={utc}&to={utc}`

Returns the effective rule-based availability intervals intersecting the requested UTC range. The range must be non-empty and at most 93 days. The API reads the provider's weekly rules and relevant exceptions in one serializable read transaction, then calls the existing R2 `AvailabilityChecker.GetEffectiveAvailabilityIntervals` implementation. It does not duplicate interval union/subtraction logic in the API.

The preview calculation is `(weekly rules UNION extra-availability exceptions) MINUS blocked exceptions`; blocks win. It is a schedule preview, so it deliberately does not subtract accepted/in-progress jobs. The R2 `CheckAvailability` method still performs the separate booked-job overlap check when deciding whether a requested appointment can actually be accepted.

Example:

`GET /api/provider/availability/preview?from=2026-11-27T00:00:00Z&to=2026-11-28T00:00:00Z`

Response:

```json
[
  { "startsAtUtc": "2026-11-27T04:00:00Z", "endsAtUtc": "2026-11-27T07:00:00Z" },
  { "startsAtUtc": "2026-11-27T08:00:00Z", "endsAtUtc": "2026-11-27T12:00:00Z" }
]
```

An empty array means no effective schedule availability in that range.

## Error responses

Errors use ASP.NET Core `ProblemDetails` with `title`, `status`, and `detail`.

| Status | Meaning |
|---|---|
| 400 | Invalid day/minute values, invalid or non-UTC interval, missing query-bound pair, fractional-second timestamp, invalid range, or preview range over 93 days |
| 401 | No authenticated session |
| 403 | User is not verified/active or does not satisfy the provider policy |
| 404 | No provider profile for the authenticated account, or exception not found/not owned |
| 409 | Exact duplicate rule/exception rejected by SQL Server unique index |

## Data structures and complexity

- Rule normalization sorts by day/start/end and performs one linear merge: `O(n log n)` time and `O(n)` temporary/output space. Sorting is appropriate because a provider's weekly rule set is small and replacement is infrequent; the read/preview path then receives tidy ordered data.
- Repository reads are bounded to one provider and use the existing provider/day and provider/time indexes. All SQL values are Dapper parameters.
- Replacement serializes writers by locking one provider-profile primary-key row; child delete and insert execute in the same transaction.

## Known limitations

- Provider profile activation is synchronized by profile, listing, and weekly-rule writes: an active listing plus at least one weekly rule is required, while Suspended remains sticky. The API does not manage provider profile creation or provider indexing implementation. It calls the existing `IProviderIndexRefresher` contract after successful commits; the current application may still have the documented no-op implementation until the search/index owner supplies the real refresher.
- Preview is capped at 93 days to bound recurring-rule expansion and response size.
- Preview reports schedule availability, not live booking availability. Booking checks remain in R2 and include accepted/in-progress busy intervals.
