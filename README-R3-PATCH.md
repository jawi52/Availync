# Availync R3 – Availability API patch

This patch implements the R3 scope from the Rayan/Uzair work guide against the supplied current `main` ZIP.
It is an API and persistence task—not a third-party maps/geocoding integration. The R3 prompt defines availability routes; location coordinates and spatial candidate retrieval remain in the existing R1 contracts/engine.

## Implemented

- Dapper `IAvailabilityRepository` and SQL Server implementation using the existing schema.
- `GET` and `PUT /api/provider/availability/rules`.
- `GET`, `POST`, and `DELETE /api/provider/availability/exceptions`.
- `GET /api/provider/availability/preview?from=&to=`.
- Provider identity derived from `ICurrentUser`; no caller-supplied provider ID.
- Both `VerifiedActiveUser` and `Provider` authorization policies.
- Rule validation and canonical merging of overlapping/touching same-day intervals.
- Atomic rule replacement transaction with `ProviderProfiles WITH (UPDLOCK, HOLDLOCK)` parent-row lock.
- Clean HTTP 409 mapping for SQL Server duplicate-key errors (2601/2627).
- Ownership-scoped exception deletion.
- `IProviderIndexRefresher.RefreshProviderAsync(providerId)` after successful writes.
- Preview uses the R2 availability engine's existing union/subtraction algorithm. Booked jobs are not subtracted from schedule preview; R2's appointment check still checks busy intervals.
- API contract documentation and deterministic/unit plus LocalDB integration tests.

## Files

New:
- `backend/Availync.Data/Availability/AvailabilityDtos.cs`
- `backend/Availync.Data/Availability/IAvailabilityRepository.cs`
- `backend/Availync.Data/Availability/AvailabilityRepository.cs`
- `backend/Availync.Api/Controllers/AvailabilityController.cs`
- `backend/Availync.Api/Controllers/AvailabilityRuleMerger.cs`
- `backend/Availync.Api/Controllers/AvailabilityTime.cs`
- `backend/Availync.Api/Extensions/AvailabilityExtensions.cs`
- `backend/Availync.Tests/AvailabilityApi/AvailabilityRuleMergerTests.cs`
- `backend/Availync.Tests/AvailabilityApi/AvailabilityTimeTests.cs`
- `backend/Availync.Tests/AvailabilityApi/AvailabilityPreviewEngineTests.cs`
- `backend/Availync.Tests/AvailabilityApi/AvailabilityRepositoryIntegrationTests.cs`
- `docs/availability-api.md`

Minimal existing-file changes:
- `backend/Availync.Api/Program.cs`: one service-registration line.
- `backend/Availync.Tests/Availync.Tests.csproj`: reference the API project so the controller helpers can be tested.
- `backend/Availync.Engine/Availability/AvailabilityChecker.cs`: exposes the existing rule-union/blocked-subtraction calculation as `GetEffectiveAvailabilityIntervals` so the API preview does not reimplement R2 logic.

No shared Core contracts, SQL scripts, Identity code, marketplace controllers, frontend files, or secrets are changed.

## Run

From the repository root, on your own branch:

```powershell
dotnet build .\Availync.slnx
dotnet test .\backend\Availync.Tests\Availync.Tests.csproj --filter "FullyQualifiedName~AvailabilityApi|FullyQualifiedName~AvailabilityCheckerTests"
```

The preview repository read uses a serializable transaction so rules and exceptions come from one coherent view. The repository integration tests use only `ConnectionStrings:TestDatabase` from `Availync.Tests` user-secrets, with the guide's local `(localdb)\\MSSQLLocalDB` database. They never target Azure. Make sure the local test schema is installed before running those integration tests.

## Honest verification status

The archive was inspected and the patch passed static source/project-file checks in this environment. This execution environment does not have the .NET SDK, C# compiler, or SQL Server LocalDB, so `dotnet build` and xUnit execution could not be run here. Do not treat the patch as build-verified until the two commands above pass on the Windows development machine. No live Azure database was contacted.

## Assumptions and limitations

- The supplied schema's `DATETIME2(0)` exception columns require whole-second UTC timestamps; the API rejects fractional seconds to avoid silent SQL rounding.
- Weekly rules are integer minutes already in Pakistan local time, so there is no wall-clock conversion at the API boundary. R2 applies the fixed UTC+05:00 conversion when expanding rules into UTC intervals.
- The preview range is capped at 93 days.
- The existing `IProviderIndexRefresher` may currently resolve to `NoOpProviderIndexRefresher`; this patch invokes the contract but does not implement another teammate's index-refresh ownership.
- The R3 task specifies no separate location CRUD/geocoding endpoints. Those were not invented or added.
