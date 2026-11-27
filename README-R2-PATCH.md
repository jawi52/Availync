# Availync R2 – Availability Engine (Uzair)

This patch adds a complete availability engine, deterministic xUnit coverage, and viva documentation. It is designed for the repository layout in the supplied `Availync-main.zip` and preserves R1.

## Files added

- `backend/Availync.Engine/Availability/AvailabilityChecker.cs`
- `backend/Availync.Engine/Availability/AvailabilityCheckResult.cs`
- `backend/Availync.Tests/Availability/AvailabilityCheckerTests.cs`
- `docs/viva/availability.md`
- `README-R2-PATCH.md`

## Contract and model compatibility

The implementation uses the existing:

- `Availync.Core.Contracts.IAvailabilityChecker`
- `Provider.WeeklyRules`
- `Provider.Exceptions`
- `Provider.BookedJobs`
- `WeeklyAvailabilityRule`
- `AvailabilityException`
- `TimeInterval`

No changes are made to shared Core models/contracts, project files, API code, database code, frontend code, or R1 files.

The shared interface returns `bool`, so `IsAvailable(...)` keeps that exact signature. The concrete `AvailabilityChecker` also exposes `CheckAvailability(...)`, which returns `AvailabilityCheckResult` with the exact rejection reasons required by the R2 brief.

## Apply the patch

1. Make sure your local working copy is on your own branch (for example `uzair`), not `main`.
2. Update your branch from the latest `main` before applying the patch.
3. Extract this ZIP into the repository root, preserving the folder structure.
4. Review the changed-file list. It should contain only the five files listed above.
5. Build and test before committing.

## PowerShell verification commands

Run from the repository root:

```powershell
dotnet build backend/Availync.Engine/Availync.Engine.csproj
dotnet test backend/Availync.Tests/Availync.Tests.csproj --filter FullyQualifiedName~Availync.Tests.Availability --logger "console;verbosity=normal"
dotnet test backend/Availync.Tests/Availync.Tests.csproj
dotnet build
dotnet test
```

The randomized availability test uses a fixed seed (`20261127`) and compares 500 generated requests against an independent minute-by-minute reference simulation.

## Verification status

The patch-generation environment used for this archive did not contain the .NET SDK, C# compiler, MSBuild, or Mono. Therefore, compilation and xUnit execution could not be performed here. The files were reviewed against the exact Core model/interface definitions in the uploaded repository, and archive/path/content checks were performed. The commands above must be run on a machine with the .NET 10 SDK before committing. Do not treat static review as a passing build/test result.

## Behaviour notes

- Weekly rules are Pakistan local time (fixed UTC+05:00), Sunday = 0, minutes since midnight.
- Weekly windows are same-day only; represent an overnight span with two daily rules.
- Exceptions and requested intervals are UTC.
- Intervals are half-open `[start, end)`.
- Effective availability is `(weekly rules UNION extra exceptions) MINUS blocked exceptions`.
- Blocked exceptions always win.
- A request must be fully covered by one continuous effective interval.
- Booked jobs are read from the existing `Provider.BookedJobs`.
- `DateTimeKind.Unspecified` is treated as UTC; `DateTimeKind.Local` is rejected to avoid server-time-zone-dependent results.
- No database persistence, booking transaction, travel-time calculation, or API endpoint is added; those are outside R2.

## Scope

Included: production-oriented interval evaluation, validation, detailed rejection reasons, busy-job checking, deterministic scenario tests, randomized oracle cross-check, and viva documentation.

Not included: R3 API/database integration, map provider integration, UI, booking concurrency/locking, payments, or changes to teammates' modules.
