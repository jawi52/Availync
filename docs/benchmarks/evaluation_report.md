# Availync Algorithmic Evaluation & Benchmarking Report

**Date:** 2026-12-26 17:18 UTC
**Environment:** .NET 10.0 (Release Build), x64 Architecture
**Host OS:** Microsoft Windows NT 10.0.26300.0
**Logical Cores:** 8
**Spatial Grid Cell Size:** `0.01` degrees

## 1. Executive Summary
This report evaluates Availync's indexed search engines against a strict $O(N)$ sequential baseline (`NaiveBaselineSearch`) across deterministic synthetic datasets from 1,000 to 100,000 Lahore providers after a dedicated JIT warmup pass:
- **`IndexedSearchEngine` (legacy 0–100 benchmark scorer):** Preserved for direct Top-$K$ equivalence checking against `NaiveBaselineSearch`.
- **`ProductionPipelineSearchEngine` (real 0–1 Bayesian scorer + `AvailabilityChecker`):** Measures the exact production `SearchPipeline` and `RankingEngine` with candidate-set equivalence checks.

- Legacy Top-$K$ equivalence: **100% PASS**
- Production pipeline candidate-set equivalence: **100% PASS**

## 2. Query Latency Comparison (Median & P95)

| Dataset Size | Query Profile | Baseline (ms) | Legacy Indexed (ms) | Legacy Speedup | Prod Pipeline (ms) | Prod P95 (ms) | Prod Speedup | Correctness (Idx / Prod) |
|---|---|---|---|---|---|---|---|---|
| 1,000 | `Q1_Selective_TightRadius_Schedule` | 0.302 | 0.119 | **2.5x** | 0.338 | 0.468 | **0.9x** | PASS / PASS |
| 1,000 | `Q2_Popular_WideRadius_NoSchedule` | 0.446 | 0.234 | **1.9x** | 1.334 | 2.246 | **0.3x** | PASS / PASS |
| 1,000 | `Q3_HighRating_Experience_Skills` | 0.167 | 0.002 | **98.0x** | 3.633 | 5.969 | **0.0x** | PASS / PASS |
| 1,000 | `Q4_ZeroMatch_NonExistent` | 0.111 | 0.000 | **555.0x** | 2.307 | 4.472 | **0.0x** | PASS / PASS |
| 1,000 | `Q5_BudgetConstrained_BusyWindow` | 0.157 | 0.090 | **1.7x** | 5.546 | 7.564 | **0.0x** | PASS / PASS |
| 10,000 | `Q1_Selective_TightRadius_Schedule` | 2.674 | 1.478 | **1.8x** | 1.902 | 3.119 | **1.4x** | PASS / PASS |
| 10,000 | `Q2_Popular_WideRadius_NoSchedule` | 4.701 | 1.883 | **2.5x** | 3.430 | 6.034 | **1.4x** | PASS / PASS |
| 10,000 | `Q3_HighRating_Experience_Skills` | 1.035 | 0.006 | **167.0x** | 16.351 | 30.532 | **0.1x** | PASS / PASS |
| 10,000 | `Q4_ZeroMatch_NonExistent` | 0.670 | 0.000 | **6701.0x** | 5.828 | 18.979 | **0.1x** | PASS / PASS |
| 10,000 | `Q5_BudgetConstrained_BusyWindow` | 1.339 | 0.218 | **6.1x** | 24.673 | 40.082 | **0.1x** | PASS / PASS |
| 50,000 | `Q1_Selective_TightRadius_Schedule` | 8.639 | 3.949 | **2.2x** | 7.333 | 28.105 | **1.2x** | PASS / PASS |
| 50,000 | `Q2_Popular_WideRadius_NoSchedule` | 26.996 | 9.369 | **2.9x** | 54.407 | 116.091 | **0.5x** | PASS / PASS |
| 50,000 | `Q3_HighRating_Experience_Skills` | 4.765 | 0.049 | **96.7x** | 84.388 | 114.283 | **0.1x** | PASS / PASS |
| 50,000 | `Q4_ZeroMatch_NonExistent` | 7.091 | 0.000 | **35457.5x** | 30.976 | 51.119 | **0.2x** | PASS / PASS |
| 50,000 | `Q5_BudgetConstrained_BusyWindow` | 8.211 | 4.142 | **2.0x** | 40.745 | 65.222 | **0.2x** | PASS / PASS |
| 100,000 | `Q1_Selective_TightRadius_Schedule` | 35.056 | 13.694 | **2.6x** | 27.727 | 81.702 | **1.3x** | PASS / PASS |
| 100,000 | `Q2_Popular_WideRadius_NoSchedule` | 107.629 | 38.128 | **2.8x** | 177.147 | 281.824 | **0.6x** | PASS / PASS |
| 100,000 | `Q3_HighRating_Experience_Skills` | 14.524 | 0.066 | **219.1x** | 176.472 | 223.712 | **0.1x** | PASS / PASS |
| 100,000 | `Q4_ZeroMatch_NonExistent` | 14.481 | 0.000 | **144807.0x** | 65.619 | 108.479 | **0.2x** | PASS / PASS |
| 100,000 | `Q5_BudgetConstrained_BusyWindow` | 21.770 | 8.347 | **2.6x** | 118.897 | 261.713 | **0.2x** | PASS / PASS |

## 3. Index Construction & Dynamic Mutation Costs

| Dataset Size | Legacy Build (ms) | Prod Pipeline Build (ms) | Memory Allocated (MB) | Insert Latency (µs) | Update Latency (µs) | Delete Latency (µs) |
|---|---|---|---|---|---|---|
| 1,000 | 1.08 | 2.52 | 0.53 | 0.88 | 0.58 | 0.86 |
| 10,000 | 16.97 | 51.16 | 4.75 | 1.05 | 0.66 | 1.16 |
| 50,000 | 64.80 | 131.97 | 18.70 | 0.59 | 0.67 | 0.72 |
| 100,000 | 139.61 | 524.22 | 37.21 | 1.59 | 1.91 | 1.78 |

## 4. Micro-benchmarks

| Experiment | Workload Size | Baseline Approach | Optimized DSA | Speedup |
|---|---|---|---|---|
| Spatial Retrieval: Full Scan vs Grid | 50,000 | 9.295 ms | 10.347 ms | **0.90x** |
| Top-K Selection: Full Sort vs Min-Heap (K=10, N=10k) | 10,000 | 0.761 ms | 0.106 ms | **7.20x** |

## 5. Spatial Grid Cell-Size & Key Representation Sweep

| N | Cell Size (deg) | Key Type | Build (ms) | RAM (MB) | 5 km (ms) | 5 km Cands | 8 km (ms) | 8 km Cands | 15 km (ms) | 15 km Cands |
|---|---|---|---|---|---|---|---|---|---|---|
| 50,000 | 0.050 | `Current` | 105.9 | 7.27 | 1.649 | 29,629 | 2.711 | 45,851 | 2.755 | 48,039 |
| 50,000 | 0.050 | `PackedLong` | 14.5 | 2.28 | 1.687 | 29,629 | 3.116 | 45,851 | 2.605 | 48,039 |
| 50,000 | 0.020 | `Current` | 19.4 | 7.13 | 1.566 | 27,260 | 2.408 | 42,185 | 2.967 | 47,669 |
| 50,000 | 0.020 | `PackedLong` | 10.2 | 2.13 | 1.156 | 27,260 | 2.709 | 42,185 | 3.079 | 47,669 |
| 50,000 | 0.010 | `Current` | 22.5 | 7.06 | 1.606 | 24,405 | 2.709 | 40,457 | 3.501 | 47,669 |
| 50,000 | 0.010 | `PackedLong` | 15.8 | 2.07 | 1.672 | 24,405 | 3.535 | 40,457 | 3.883 | 47,669 |
| 50,000 | 0.005 | `Current` | 35.3 | 7.41 | 2.207 | 21,816 | 3.553 | 39,849 | 3.406 | 47,601 |
| 50,000 | 0.005 | `PackedLong` | 17.4 | 2.42 | 1.773 | 21,816 | 4.406 | 39,849 | 3.574 | 47,601 |
| 100,000 | 0.050 | `Current` | 32.8 | 15.07 | 3.152 | 59,176 | 6.100 | 91,674 | 21.486 | 96,093 |
| 100,000 | 0.050 | `PackedLong` | 28.3 | 4.70 | 2.813 | 59,176 | 6.035 | 91,674 | 6.829 | 96,093 |
| 100,000 | 0.020 | `Current` | 43.2 | 13.12 | 3.227 | 54,535 | 8.433 | 84,303 | 6.297 | 95,354 |
| 100,000 | 0.020 | `PackedLong` | 37.2 | 2.86 | 3.572 | 54,535 | 8.226 | 84,303 | 5.997 | 95,354 |
| 100,000 | 0.010 | `Current` | 49.0 | 13.01 | 3.548 | 48,871 | 8.555 | 80,885 | 8.418 | 95,354 |
| 100,000 | 0.010 | `PackedLong` | 36.6 | 2.77 | 2.708 | 48,871 | 6.951 | 80,885 | 7.629 | 95,354 |
| 100,000 | 0.005 | `Current` | 59.3 | 13.27 | 3.611 | 43,698 | 7.580 | 79,592 | 8.999 | 95,220 |
| 100,000 | 0.005 | `PackedLong` | 52.4 | 3.03 | 3.401 | 43,698 | 6.903 | 79,592 | 9.238 | 95,220 |

## 6. Honest Interpretation & Limitations
1. **Small Dataset Threshold (N = 1,000, non-zero queries):** Sequential scans run in 0.16–0.45 ms; legacy indexed speedups range from 1.7x to 98.0x (measured after JIT warmup, eliminating cold-start spikes).

2. **Production Pipeline at N = 100,000 (non-zero queries):** `ProductionPipelineSearchEngine` (real 0–1 Bayesian scoring + `AvailabilityChecker`) achieves 0.1x–1.3x median speedup over the naive scan.

3. **Zero-Match Queries (Q4 at N = 100,000):** `IndexedSearchEngine` completes in 0.000 ms because the category inverted index returns empty immediately; `ProductionPipelineSearchEngine` takes 65.619 ms because default `SearchPipelineOptions.SuggestRelaxationsWhenHitsAtMost = 0` runs `RelaxationFinder` retries on zero-hit queries (even when `Category` is empty).

4. **Memory Trade-offs:** At 100,000 providers, the legacy indexed engine allocates **37.21 MB** of RAM (`index_metrics.csv`).
