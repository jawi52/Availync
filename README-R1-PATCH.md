# Availync R1 – Spatial Grid and Haversine (Uzair)

This patch contains only R1 files. It implements the existing `Availync.Core.Contracts.ISpatialIndex` contract without changing shared contracts, project files, database code, API code, frontend code, or another teammate's files.

## Apply to your existing `uzair` branch

1. Open your existing Availync working copy in GitHub Desktop.
2. Confirm **Current Branch** is `uzair` (not `main`).
3. Use **Branch → Update from main** before applying the patch.
4. Extract this ZIP into the root of your existing repository and allow the `backend` and `docs` folders to merge. The patch adds the R1 files at their exact repository paths.
5. Review the changed-file list. It should contain only the three new Engine files, three new test files, and `docs/viva/spatial-grid.md`.

## Run R1 tests (Windows PowerShell)

From the repository root:

```powershell
dotnet test backend/Availync.Tests/Availync.Tests.csproj --filter FullyQualifiedName~Availync.Tests.Spatial --logger "console;verbosity=detailed"
```

The detailed logger displays the randomized test's xUnit output, including the fixed seed, 10,000 indexed points, 350 queries, exact matches, candidates, false positives, and false-positive ratio.

Then run the full solution checks required by the team guide:

```powershell
dotnet build
dotnet test
```

Do not commit or open a PR unless the local .NET 10 build and tests pass.

## Verification honesty

The archive-preparation environment did not have `dotnet` installed, so C# compilation and xUnit execution could not be performed here. A deterministic Python mirror of the candidate-bound calculation was dry-run over 10,000 generated Lahore-area points and 350 queries; it found no candidate-superset misses. That dry-run is not a substitute for the C# test command above. The limitation is also recorded in `docs/viva/spatial-grid.md`.

## Scope

Included: Haversine distance in kilometres, uniform grid candidate retrieval, provider insert/remove/update, geographic eligibility against both radii, deterministic xUnit coverage, randomized brute-force superset test, and viva documentation.

Not included: R2 availability, R3 API/database work, ranking, frontend, road routing, or KD-tree.
