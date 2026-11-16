# R1 – Spatial grid and Haversine distance

## 1. The exact problem

Availync needs to find service providers close to a customer's location. The search engine must not scan every provider for every request when it can first narrow the set using a spatial index.

R1 implements two deliberately separate stages:

1. **Candidate retrieval:** `UniformSpatialGrid.QueryRadius` returns provider IDs from every grid cell that could intersect the requested radius. It is allowed to return providers that are actually too far away.
2. **Exact geographic filtering:** `HaversineDistance.CalculateKm` calculates straight-line surface distance. `GeographicEligibility.IsEligible` accepts a provider only when that exact distance is within both the customer's search radius and the provider's own service radius.

The grid is not the final distance test. A candidate must not be treated as eligible until the exact Haversine check succeeds.

## 2. Why a uniform grid?

Availync's initial target is a local marketplace in Lahore, not a global geospatial database. A uniform grid is straightforward to implement, explain, test and update as providers change their locations.

The implementation uses a `Dictionary<CellKey, HashSet<int>>`:

- `CellKey` identifies a latitude/longitude cell.
- The dictionary maps a cell to the provider IDs currently inside it.
- A second dictionary maps each provider ID to its recorded coordinates. That reverse map makes removal and movement use the provider's **old** cell rather than guessing it from new coordinates.

The default cell size is **0.05 degrees** in both dimensions. At Lahore's approximate latitude of 31.5°:

- 0.05° latitude is approximately 5.56 km.
- 0.05° longitude is approximately 4.75 km.

The cells are not equal-sized squares in kilometres. Longitude distance per degree decreases with latitude. The radius query therefore computes a conservative spherical bounding box rather than assuming one degree of longitude always has the same physical length.

The cell size is a constructor parameter. Smaller cells reduce the number of unrelated providers in returned candidates but require visiting more cells. Larger cells reduce cell traversal but return more false-positive candidates. The best size depends on the actual provider distribution and should be benchmarked with representative data; this implementation does not claim an unmeasured optimal size.

## 3. Why a HashMap alone is not proximity search

A normal dictionary/hash map answers an exact-key question efficiently, such as “which provider has ID 42?” It does not know that two different coordinate keys are geographically close. A radius query must inspect a range of coordinate space, which a plain hash lookup cannot do. The grid supplies that spatial partition; dictionaries and hash sets make cell and provider lookup efficient.

## 4. Haversine distance

`HaversineDistance.CalculateKm` computes the great-circle distance between two latitude/longitude coordinates using a mean Earth radius of 6371.0088 km. The calculation:

1. Converts latitude and longitude differences to radians.
2. Applies the Haversine formula.
3. Clamps the intermediate floating-point value to [0, 1] before the square root and inverse sine.
4. Returns kilometres.

This is straight-line distance over a spherical Earth approximation. It is **not** road distance, travel time, or a route through Lahore's street network.

## 5. Query correctness and boundaries

For a query point and radius, the grid:

1. Converts the radius to an angular radius using the same Earth radius as Haversine.
2. Computes a conservative latitude interval and its intersecting latitude cells.
3. Computes a conservative longitude bound. At high latitudes, where longitude coverage becomes very wide, it safely falls back to scanning every longitude cell.
4. Splits a longitude range at the antimeridian when needed. The range logic does not assume that 360 degrees is an exact multiple of the configured cell size.
5. Unions provider IDs from all selected cells into a `HashSet<int>`.

The bounding rectangle contains the spherical radius circle. Consequently, any provider whose exact Haversine distance is within the radius must be in one of the visited cells. False positives are expected and are removed by the exact distance check.

Coordinates are validated. Radius must be finite and non-negative. Inserting an existing provider ID is an upsert: the old cell membership is removed before the new location is added. Removing an unknown ID is harmless.

## 6. Complexity

Let:

- `N` be the number of indexed providers.
- `C` be the number of grid cells visited by a query.
- `K` be the number of candidate IDs found in those cells.

| Operation | Average case | Worst case |
|---|---:|---:|
| Insert | O(1) expected dictionary/hash-set work | O(N) if hash operations degrade; practically O(1) expected |
| Remove | O(1) expected | O(N) under pathological hash collisions |
| Update (remove + insert) | O(1) expected | O(N) under pathological hash collisions |
| Radius query | O(C + K) expected | O(N + C) in a heavily clustered or very broad query; all providers may be candidates |
| Storage | O(N + occupied cells) | O(N + occupied cells) |

These are expected hash-table costs, not a guarantee of constant-time behaviour. A large radius can visit many cells. Extreme clustering can put most providers into a small number of cells, making the candidate set approach a full scan.

## 7. Alternatives

### Full scan

A full scan computes Haversine distance for all N providers: O(N) exact checks per query. It is simple and is the correctness baseline used by the randomized test. It may be reasonable for a tiny catalogue, but repeats distance work for every provider on every query.

### KD-tree

A KD-tree recursively partitions coordinate space and can make nearest-neighbour/range queries efficient, especially for static or moderately changing point sets. However, it needs more careful implementation and balancing, and frequent provider movement can require removal/reinsertion or rebuilding. Distance calculations on a sphere also need careful bounding logic; a naive Euclidean KD-tree over latitude/longitude can be misleading. A KD-tree may outperform a grid for some distributions, but should be selected only after benchmarking this marketplace's real data. R1 intentionally does not implement one.

### Plain HashMap

A hash map is excellent for exact key lookup but does not, by itself, provide a neighbourhood/radius relation between different coordinate keys.

## 8. Limitations and honest claims

- The design is tuned for a local, relatively compact service area such as Lahore. It is not a complete global GIS solution.
- Longitude cells shrink physically toward the poles. The implementation preserves conservative candidate retrieval by visiting all longitude cells when necessary, but queries near a pole can become expensive.
- The query code splits longitude ranges across the antimeridian; this avoids a simple wraparound correctness bug. Nevertheless, antimeridian-heavy/global workloads are outside the intended Lahore use case and need dedicated geographic test coverage before production use at that scale.
- Uniform cell sizes are inefficient for extreme clustering or highly uneven provider density.
- Haversine models a spherical Earth. It is appropriate for approximate local straight-line filtering, not survey-grade geodesy.
- The grid is in-memory. It is not persistent, distributed, road-aware, or thread-safe. The API/data layer is responsible for loading and refreshing indexed provider locations.
- The grid returns candidates only. It does not rank providers or decide availability.

## 9. Tests and observable output

Run from the repository root:

```powershell
dotnet test backend/Availync.Tests/Availync.Tests.csproj --filter FullyQualifiedName~Availync.Tests.Spatial --logger "console;verbosity=detailed"
```

The deterministic randomized test indexes 10,000 providers in a Lahore-area distribution and performs 350 queries with radii from 0.1 km to 50 km. For every query it brute-force checks every point with Haversine and asserts that every exact in-radius point is present in the grid candidate set.

The test writes the seed, point count, query count, number of exact matches, candidate count, false-positive candidate count and false-positive ratio to xUnit test output. The detailed console logger makes those measurements visible during the test run. The random seed is fixed (`20261115`) so the test is repeatable.

The test suite also covers known Lahore–Islamabad and Lahore–Karachi distances, zero distance, symmetry, antimeridian wrapping, cell boundaries, radii larger than one cell, zero radius, insert/update/remove behaviour, same-cell providers, high-latitude fallback, invalid input, and the two-radius geographic eligibility rule.

## 10. Handoff verification note

The handoff container used to prepare this archive did not have the .NET SDK installed (`dotnet` was not found), so the C# solution and xUnit tests could not be executed in that container. A deterministic Python mirror of the grid-bound calculation was dry-run against 10,000 generated Lahore-area points and 350 random queries; it found no candidate-superset misses and reported a 25.48% false-positive ratio for that generated workload. This is a logic cross-check, **not** a substitute for running the C# tests. Run the xUnit command above on the development machine and require it to pass before committing or opening the PR.
