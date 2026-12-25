# Windows performance

## 0.1.7 · Hardware Topology & Performance

Windows 11 x64 build 26300, 8 logical processors, 64 GiB, SDK 10.0.405, standard user. First observation / median [min–max] of three subsequent runs, milliseconds unless specified. No reboot or cache eviction. Compare 3186eac with 3f90874. Small differences can be noise.

### Published executable layout, local runs

Launch to window handle and enabled Export (includes initial scan), polling every 25 ms. Working set in MiB at readiness, including shared pages.

| Build | Edition | Window | Ready | WS |
|---|---|---|---|---|
| 0.1.6 | Portable | 565 / 545 [495–559] | 1303 / 1156 [1089–1414] | 183.7 / 182.6 [182.4–182.6] |
| 0.1.6 | Lite | 480 / 432 [415–470] | 1178 / 940 [890–1040] | 107.6 / 107.2 [105.9–107.6] |
| 3186eac | Portable | 575 / 494 [471–511] | 1178 / 1047 [1025–1053] | 185 / 185.3 [185.3–185.5] |
| 3186eac | Lite | 478 / 443 [440–485] | 1001 / 1121 [1049–1224] | 109.7 / 108.9 [108.8–109.9] |
| 3f90874 | Portable | 573 / 520 [511–565] | 1251 / 1146 [1142–1200] | 186.2 / 186 [185.9–186.4] |
| 3f90874 | Lite | 492 / 475 [448–480] | 1213 / 1160 [1072–1356] | 109.4 / 109.8 [108.2–109.9] |

Portable / Lite / CLI bytes, respectively

- 0.1.6 — 52,707,611 / 1,313,859 / 38,566,774
- 3186eac — 52,755,556 / 1,376,323 / 38,602,431
- 3f90874 — 52,768,346 / 1,392,707 / 38,619,317

### Release-mode STA harness

Local scan including enrichment. The 252-row set is live. Synthetic sets have one root with all remaining rows as direct children, unique Demo node names and a common USB VID_1234. Index construction, table display (one observation), in-memory JSON export and import, predicate pass, tree display, first page expansion and tree → table → tree with message pumping. Expansion creates 83 UI nodes including navigation, irrespective of total children. File I/O is excluded.

| Build | Present | Registered |
|---|---|---|
| 0.1.6 | 346.27 / 251.06 [250.11–270.69] | unavailable |
| 3186eac | 375.89 / 293.59 [292.18-294.77] | 416.19 / 395.29 [387.35-400.96] |
| 3f90874 | 361.88 / 290.09 [286.87-346.1] | 404.51 / 431.99 [385.32-433.97] |

| Build | Rows | Index | Grid | Write JSON | Read JSON | Filter | Tree | Expand | Switch pair |
|---|---|---|---|---|---|---|---|---|---|
| 3186eac | 252 | 1.62 / 0.1 [0.1-0.13] | 288 | 97.06 / 6.52 [5.81-11.72] | 44.02 / 33.33 [32.35-35.1] | 9.09 / 0.15 [0.14-0.18] | 50.57 / 42.75 [41.68-43.8] | — | 86.78 / 75.35 [75.11-77.52] |
| 3186eac | 100 | 0.1 / 0.04 [0.04-0.07] | 128 | 4.47 / 1.73 [1.64-7.19] | 2.81 / 2.73 [2.69-2.74] | 0.07 / 0.05 [0.05-0.05] | 86.1 / 13.01 [11.66-18.09] | 5.0737 / 4.3463 [3.9724–6.2077] | 42.67 / 28.01 [27.32-29.68] |
| 3186eac | 1000 | 4.31 / 0.24 [0.21-4.63] | 44 | 7.76 / 8.06 [7.31-18.85] | 39 / 42.72 [39.24-46.23] | 0.39 / 0.37 [0.35-0.37] | 13.26 / 10.53 [9.6-15.19] | 5.1639 / 4.5577 [4.1125–4.6658] | 44.57 / 34.74 [31.67-34.8] |
| 3186eac | 5000 | 8.14 / 0.75 [0.7-0.75] | 80 | 58.65 / 50.15 [38.08-50.31] | 190.14 / 204.64 [200.45-223.54] | 3.12 / 3.16 [3.11-3.32] | 19.46 / 18.45 [14.69-21.73] | 10.5823 / 8.1231 [7.9156–9.1291] | 101.37 / 72.25 [70.62-79.5] |
| 3186eac | 10000 | 2.43 / 2.06 [1.88-2.18] | 172 | 112.02 / 95.28 [77.66-119.19] | 365.59 / 316.17 [307.09-335.16] | 3.18 / 2.32 [1.86-2.44] | 11.47 / 10.62 [9.89-10.71] | 5.5374 / 5.2842 [4.9245–7.0149] | 86.86 / 78.06 [64.46-92.73] |
| 3f90874 | 252 | 2.23 / 0.13 [0.11-0.22] | 299 | 111.81 / 8.07 [7.24-16.82] | 44.5 / 35.8 [34.93-35.95] | 2.03 / 0.1 [0.07-0.13] | 63.02 / 62.47 [56.81-64.63] | — | 107.93 / 121.29 [111.86-125.4] |
| 3f90874 | 100 | 0.16 / 0.07 [0.07-0.07] | 165 | 11.57 / 2.31 [1.84-8.15] | 2.96 / 3.16 [2.8-3.2] | 0.06 / 0.02 [0.02-0.03] | 70.75 / 9.81 [9.73-11.51] | 5.5558 / 4.5303 [4.1115–4.8092] | 38.36 / 30.76 [29.77-31.91] |
| 3f90874 | 1000 | 4.47 / 0.24 [0.21-4.58] | 48 | 8.38 / 8.52 [8.29-25.95] | 41.67 / 42.95 [42.54-46.65] | 0.17 / 0.13 [0.13-0.13] | 12.3 / 11.44 [10.57-11.66] | 4.3948 / 5.8121 [5.2478–10.3992] | 47.17 / 37.02 [35.08-38.81] |
| 3f90874 | 5000 | 8.14 / 0.74 [0.71-0.75] | 86 | 63.15 / 49.89 [39.9-58.94] | 205.97 / 213.42 [204.77-217.71] | 0.83 / 0.9 [0.83-0.9] | 11.26 / 9.29 [8.99-9.78] | 4.0315 / 4.3518 [3.9542–5.6489] | 74.1 / 61.59 [61.1-72.2] |
| 3f90874 | 10000 | 2.28 / 2.05 [1.9-2.07] | 153 | 106.62 / 84.74 [77.96-122.6] | 352.59 / 347.91 [315.64-371.65] | 0.5 / 0.46 [0.43-0.57] | 10.89 / 11.12 [9.87-12.89] | 5.5922 / 4.0988 [3.8091–5.6917] | 128.4 / 95.37 [87.1-102.43] |

### Interactive search

On 10,000 rows, enter successive prefixes of “Demo node 9” without intentional delays, pump messages and wait for 1,111 matches. Elapsed time includes the new 150 ms delay. Managed allocations measure allocation traffic, not retained memory.

| Build | ms | Allocated MiB |
|---|---|---|
| 3186eac | 1333 / 1165 [1002–1346] | 340.46 / 330.62 [322.09–335.77] |
| 3f90874 | 366 / 214 [203–247] | 9.42 / 8.78 [8.67–8.78] |

Coalescing edits avoids repeatedly rebuilding intermediate views on large searches. Individual operations such as importing 10,000 rows and switching views took longer in this sample. No general speedup inferred.

With notifications registered and no hardware changes, two successive ~12 s intervals consumed 828 and 78 ms of host CPU in both builds, including startup activity and message pumping. Injected change to stale state on 10,000 rows took 56 and 49 ms respectively (single samples). Physical hotplug latency remains unmeasured.

## Historical measurements

Windows 11 x64 build 26300, 8 logical processors, 64 GiB, standard account, Release, SDK 10.0.405, runtime 10.0.16. Single observations from 0.1.4 and the 0.1.5 development build before the row batching change. Times in ms. No reboot or cache eviction, so the first process approximates cold start only. UI Automation polls the window every 25 ms. Scan completion is elapsed from launch.

|Real hardware, 240 devices|0.1.4|0.1.5|
|---|---:|---:|
|Portable window, first / warm|561 / 481|542 / 509|
|Populated view, first / warm|930 / 898|1039 / 1070|
|Working set after warm launch, bytes|188739584|192221184|
|Scanner first / repeat|228 / 212|276 / 260|
|Local ID catalog load|36.75|33.47|
|Scanner harness peak working set, bytes|61710336|63037440|
|Portable / Lite / CLI bytes (preview)|52620528 / 1206339 / 38483787|52707603 / 1313859 / 38566766|

The extra property reads cost about 48 ms per scan here. These samples cannot predict timing on other hardware.

|Synthetic, 100 / 1000 / 5000 rows|0.1.4|0.1.5|
|---|---|---|
|Name substring filter, all match|0.020 / 0.042 / 0.188|0.016 / 0.032 / 0.110|
|Culture-aware name sort|0.047 / 0.379 / 2.327|0.044 / 0.380 / 2.255|
|WinForms grid population and message pump|27.80 / 136.81 / 545.94|29.25 / 133.94 / 577.71|
|After bulk insertion|—|15.43 / 11.85 / 29.46|

Sorted redraw at 5000 rows fell from 578.10 to 54.81 ms. Initial control initialization affects small samples. Three-row JSON import took 9.28 / 9.85 ms respectively. A synthetic installation log with an exact final match took 19.83 ms at 1 MiB and 58.28 ms at 33 MiB (32 MiB tail). Peak harness working set including fixtures was 174424064 bytes.

Manual coverage on Windows 11 included RU/EN, light/dark, simulated contrast and 150% layout, grouped selection, imported data, supplied logs, CMD and PowerShell, cancellation and session settings. Windows 10, hardware DPI changes and a clean machine without Desktop Runtime remain unverified.
