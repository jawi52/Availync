# R2 – Availability Engine (Uzair)

## Purpose

The availability engine decides whether a provider can accept one complete requested time interval. It combines:

1. Weekly recurring working hours, expressed in Pakistan local time (UTC+05:00).
2. One-off availability exceptions, expressed in UTC.
3. One-off blocked exceptions, expressed in UTC.
4. Existing booked jobs, expressed as UTC intervals.

A request is accepted only when its entire interval is available and it does not overlap a booked job.

The implementation is in `backend/Availync.Engine/Availability/AvailabilityChecker.cs`. It implements the existing `IAvailabilityChecker` contract without modifying `Models.cs`, `Contracts.cs`, project files, or API code.

## Exact time semantics

All intervals use half-open semantics: `[start, end)`.

- The start instant is included.
- The end instant is excluded.
- Two intervals that only touch at an endpoint do not overlap.
- The overlap test is `start1 < end2 && start2 < end1`.

Weekly rules use `DayOfWeek` values matching .NET: Sunday = 0 through Saturday = 6. Start and end values are minutes since midnight in Pakistan time. A valid rule has `0 <= StartMinute < EndMinute <= 1440`. An end minute of 1440 means midnight at the end of that day. Overnight rules are not supported; a cross-midnight working period is represented by a rule ending at 1440 and another rule beginning at 0 on the following day.

Pakistan Standard Time is treated as a fixed UTC+05:00 offset. The engine does not consult the host machine's local time zone and does not apply daylight-saving transitions.

`DateTimeKind.Utc` is accepted. `DateTimeKind.Unspecified` is interpreted as UTC because the model contract says these values are UTC and database providers commonly materialize UTC columns without a Kind. `DateTimeKind.Local` is rejected so behaviour cannot silently change with the server's configured time zone.

## Effective availability formula

Let:

- `W` = the union of weekly rule intervals expanded across the requested local dates and converted to UTC.
- `E` = the union of one-off exceptions where `IsAvailable == true`.
- `B` = the union of one-off exceptions where `IsAvailable == false`.
- `J` = the union of booked-job intervals.
- `R` = the requested interval.

Then:

`EffectiveAvailability = (W UNION E) MINUS B`

The request is available exactly when:

1. `R` is fully contained in one continuous interval of `EffectiveAvailability`, and
2. `R` does not overlap any interval in `J`.

Blocked exceptions are subtracted after weekly rules and extra-availability exceptions are combined. Therefore, a blocked exception always wins, even when it overlaps an extra-availability exception.

Overlapping weekly rules and overlapping exceptions are legal. They are merged rather than treated as invalid data.

## Algorithm and representation

The engine uses sorted, merged intervals rather than a 1,440-bit daily bitset or an interval tree.

1. Validate the request and schedule interval shapes.
2. Convert the requested UTC bounds to Pakistan wall-clock values by adding five hours.
3. For each Pakistan-local calendar day touched by the request, expand matching weekly rules into UTC intervals and clip them to the request.
4. Add clipped extra-availability exception intervals.
5. Sort and merge positive intervals. Adjacent intervals are merged because there is no uncovered instant between half-open intervals that touch.
6. Sort and merge blocked intervals.
7. Subtract the blocked intervals from positive availability using a linear sweep.
8. Verify that one resulting continuous interval fully contains the request.
9. If the request is covered, check for overlap with the provider's `BookedJobs`.
10. Return the boolean contract result or the detailed rejection reason.

### Why sorted intervals?

Availability is naturally represented as ranges, and a provider usually has relatively few weekly rules, exceptions, and bookings. The interval representation preserves exact DateTime boundaries, naturally supports requests spanning midnight or multiple days, and avoids expanding every day into 1,440 minute slots.

A bitset would make minute-granularity membership checks fast, but it would add conversion and boundary complexity and would either lose sub-minute precision or require a separate policy. An interval tree is unnecessary for the expected per-provider schedule sizes; building and maintaining one would add complexity without a demonstrated workload requiring it.

## Complexity

Let:

- `D` be the number of Pakistan-local calendar days touched by the request.
- `R` be the provider's weekly rule count.
- `E` be the number of exceptions.
- `B` be the number of blocked exceptions.
- `J` be the number of booked jobs.
- `A` be the number of positive intervals generated before merging.

Expansion costs `O(D * R + E)`. Sorting and merging costs `O(A log A + B log B)`. Subtraction is a sweep over the sorted positive and blocked intervals, `O(A + B)` after sorting. The busy-job check is `O(J log J)` for sorting and `O(J)` for the final overlap scan. Memory use is `O(A + B + J)`.

The engine is intentionally stateless and has no database, network, cache, or mutable shared state. It can be safely registered as a singleton when used with immutable/read-only provider snapshots. The `Provider` model itself is mutable, so callers must not mutate its lists while a check is running.

## Rejection reasons

The detailed `AvailabilityChecker.CheckAvailability` method returns:

- `outside weekly hours` – the request is not fully covered by weekly rules or extra-availability exceptions.
- `blocked by exception` – a blocked exception removes part of otherwise positive availability needed by the request.
- `already booked` – the request is otherwise available but overlaps a booked job.

The existing `IAvailabilityChecker.IsAvailable` method remains unchanged and returns only `bool`; it delegates to the detailed method.

## Validation and limitations

- A request must have `start < end`.
- Weekly rules must use day values 0–6 and valid same-day minute ranges. Invalid/overnight rules throw an argument exception rather than being silently reinterpreted.
- Exception and booked-job intervals must have `start < end`.
- UTC and Unspecified DateTime values are accepted; Local DateTime values are rejected.
- The engine uses the provider's existing `BookedJobs` collection. No new model field or shared contract change is needed.
- This engine evaluates straight time intervals; it does not calculate travel time between jobs, preparation buffers, or job durations automatically.
- The fixed UTC+05:00 rule matches the project requirement for Pakistan local time. If Pakistan's time-zone policy changes, the policy and tests must be revisited.
- It does not persist schedules, reserve slots, prevent concurrent booking races, or replace a database transaction/locking strategy. The API/data layer must re-check and atomically reserve a slot when a booking is accepted.
- It does not infer availability when a provider has no weekly rules. A provider with no matching weekly rule is unavailable unless an extra-availability exception covers the request.

## Test coverage

`backend/Availync.Tests/Availability/AvailabilityCheckerTests.cs` covers:

- A single weekly rule.
- Overlapping and adjacent weekly rules.
- Extra availability.
- A blocked exception inside weekly hours.
- A blocked exception overriding extra availability.
- Requests crossing midnight.
- Exact start/end boundaries and a one-minute overrun.
- Busy-job overlap and endpoint-touching behaviour.
- A day with no rules and Sunday = day zero.
- Invalid intervals and overnight weekly rules.
- Unspecified DateTime handling.
- 500 deterministic randomized cases cross-checked against a minute-by-minute reference simulation (seed `20261127`).

## Viva explanation (short)

The availability engine checks whether a provider can serve a complete requested time interval. Weekly hours are stored as Pakistan-local minutes, while dated exceptions and bookings are UTC intervals. The engine expands weekly rules for each local day touched by the request, converts them to UTC, merges overlapping ranges, adds extra availability, and subtracts blocked exceptions so blocks always win. It then checks whether one continuous effective interval fully contains the request and finally checks for booked-job overlap. All intervals are half-open, so a job ending at 10:00 does not conflict with another starting at 10:00. Sorted intervals were chosen because provider schedules are small and range-based; this avoids the complexity of a bitset or interval tree. The existing interface and Core models remain unchanged.
