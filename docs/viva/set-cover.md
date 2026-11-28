# Viva: Greedy Weighted Set Cover

1. The problem is to cover every customer-selected service category using as few/low-cost provider packages as possible.
2. Each provider is a set of categories; its fixed package cost is the sum of its cheapest usable listing estimates for required categories it offers.
3. At every step, greedy selects the provider with the greatest number of newly covered categories per package cost.
4. A `HashSet<int>` tracks covered categories because membership checks are frequent and are expected `O(1)` on average (`O(R)` worst case for a pathological hash distribution).
5. Candidate preparation sorts in `O(P log P + L log L)`; repeated provider/category scans take `O(P * R^2)` worst-case time, and the provider-category map uses `O(P * R)` space.
6. `HashSet`/`Dictionary` membership is expected `O(1)` and worst-case `O(R)` under pathological collisions. A sorted tree was rejected because ordered lookup is unnecessary; explicit sorting supplies deterministic output. Output-list append is amortized `O(1)` (worst-case resize is linear).
7. Greedy is an approximation, not an optimal solver. For positive fixed costs, the classical weighted Set Cover guarantee is harmonic `H(R) <= 1 + ln(R)`, but the API also has top-100 candidate and price-estimate limitations.
8. Tests use brute-force enumeration on small seeded random instances to measure the actual greedy-versus-optimal gap; that exact measurement must be reported after the test suite is run.
