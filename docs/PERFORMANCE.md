# Windows performance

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
