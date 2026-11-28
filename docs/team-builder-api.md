# Team Builder API

`POST /api/team-builder` builds a small provider team for customer-selected service category IDs.

The first version is connected to the existing `EngineHost` snapshot and `SearchPipeline`. For each required category, it runs the same indexed search path used by ordinary search. Therefore candidate retrieval reuses the category/skill index, spatial index, exact distance check, availability check and budget filter. No natural-language inference is performed: customers explicitly select category IDs.

## Request

```json
{
  "requiredCategoryIds": [2, 4, 7, 9],
  "customerLatitude": 31.5204,
  "customerLongitude": 74.3587,
  "searchRadiusKm": 10,
  "requestedStartUtc": "2026-12-01T08:00:00Z",
  "requestedEndUtc": "2026-12-01T12:00:00Z",
  "budget": 25000
}
```

`requestedStartUtc` and `requestedEndUtc` must both be supplied or both omitted. Timestamps must be UTC. `budget` is optional. The request's category IDs are the only service requirements; the API does not infer extra requirements.

## Response

The response contains:

- `team`: selected providers and the categories assigned to each provider;
- `estimatedPackageCost`: the estimated package cost used by the greedy selection;
- `covers`: listing estimate and pricing model for each assigned category;
- `uncovered`: categories that no eligible candidate with a numeric price estimate could cover;
- `totalEstimatedCost`: sum of selected provider package estimates;
- `explanation`: plain-language summary and an explicit approximation caveat.

## Price-estimate rules

All listing amounts and the budget are in PKR.

- `Fixed`: use the listed amount as the estimate.
- `Starting`: use the starting amount as a lower-bound estimate, not a guaranteed final quote.
- `Hourly`: use one hour of the listed hourly amount because v1 has no duration estimate.
- `Quote`: there is no numeric estimate, so the listing cannot participate in cost-based greedy selection. If only quote listings exist for a category, it is reported as uncovered with that reason.
- Missing or negative amounts are not eligible.

A provider's fixed package cost is the sum of its cheapest usable listing estimates for all required categories it offers. That fixed cost is used for weighted Set Cover, even if some of those categories are already covered by another selected provider. This is a simplifying package-cost assumption; the estimate is not a binding quote.

## Algorithm and limitations

The Engine receives candidate lists as input and remains pure: it does not access SQL, HTTP or Identity. The API currently creates those lists by searching each required category through the existing search pipeline.

The search pipeline returns at most its top 100 ranked candidates per category. Therefore the team builder optimizes over the retrieved candidate pool, not every provider in the database. This can omit a provider that would have produced a cheaper team outside that top-100 pool.

The greedy rule repeatedly selects the provider with the largest number of newly covered categories per fixed package cost. Ties are deterministic: lower package cost, then greater coverage, then lower provider ID. Free packages are considered before positive-cost packages.

For positive fixed provider costs, weighted greedy Set Cover has the harmonic approximation guarantee `H(r) <= 1 + ln(r)`, where `r` is the number of required categories. This is a worst-case upper bound relative to the optimal solution, not a prediction of actual performance. Free-cost candidates are handled separately. The guarantee does not remove the candidate-pool limitation or the uncertainty in Starting/Hourly estimates.

Let `P` be candidate providers, `R` required categories and `L` candidate listings. Preparation sorts providers/listings and builds the provider-to-category map in `O(P log P + L log L)` time. The greedy loop performs at most `R` rounds; each round scans providers and their category maps, so it is `O(P * R^2)` worst-case. Final uncovered-reason diagnosis is at most `O(P * R)` and is dominated by the greedy loop. Overall time is `O(P log P + L log L + P * R^2)`. Working space is `O(P * R)` for the provider-category map plus `O(P + R)` for candidates, covered IDs and output.

The most frequent operation is checking whether a category is already covered while scanning a candidate provider. `HashSet<int>` and `Dictionary<int, ...>` provide expected `O(1)` membership/lookup, with `O(R)` worst-case behavior under pathological hash collisions. A sorted tree was rejected because ordered lookup is not needed; deterministic ordering is provided explicitly when candidates and output are prepared. Output lists append in amortized `O(1)` time (a resize can cost `O(P)` or `O(R)` in the worst case). A bitset could reduce repeated membership work, but was not chosen because the first version prioritizes clarity and small team sizes. The brute-force optimal solver exists only in tests and is exponential (`O(2^P * (P + L))` for the small test instances), so it is not used by the API.

A deterministic randomized test compares greedy results against brute-force optimum on small instances and prints how often/how much greedy costs more. No measured comparison result is claimed until that test is run.
