# Faz 17d2 - Add path

Desktop publish directory: `C:\dev\BoltFetch\publish\desktop`

Requested per path: 15 measured + 2 warm-up. Successful measured rows enter the statistics.

Each timing cell shows median / p90 / min - max (ms).

| Path | OK / attempted | Start call | Process exit | First GET/HEAD | Send to reply | Send to GET/HEAD |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| desktop-no-pipe | 15 / 15 | 2.32 / 3.66 / 2.05 - 4.29 | 146.12 / 167.82 / 141.39 - 185.02 | - | - | - |
| desktop-warm | 15 / 15 | 7.80 / 16.68 / 4.37 - 24.83 | 191.28 / 218.86 / 169.61 - 247.51 | 173.02 / 197.77 / 154.98 - 230.40 | - | - |
| native-eof | 15 / 15 | 2.64 / 3.60 / 1.89 - 4.81 | 33.75 / 39.51 / 27.58 - 46.47 | - | - | - |
| native-warm | 15 / 15 | 2.86 / 5.29 / 1.88 - 7.22 | 46.75 / 61.27 / 40.56 - 72.56 | 44.68 / 59.44 / 39.13 - 70.83 | 40.33 / 52.81 / 36.27 - 67.14 | 41.55 / 53.77 / 37.03 - 67.88 |
| desktop-cold | 15 / 15 | 3.34 / 6.09 / 2.34 - 7.84 | 762.34 / 805.70 / 716.62 - 839.39 | 475.21 / 518.42 / 435.20 - 546.51 | - | - |
| native-cold | 15 / 15 | 2.87 / 6.08 / 2.19 - 7.68 | 244.17 / 333.11 / 207.36 - 345.39 | 531.56 / 605.04 / 471.60 - 680.17 | 239.59 / 324.48 / 202.93 - 335.00 | 528.11 / 597.58 / 469.29 - 677.71 |
| cli | 15 / 15 | 8.02 / 11.27 / 4.03 - 12.75 | 68.90 / 93.48 / 49.22 - 100.87 | 52.05 / 70.86 / 36.70 - 82.85 | - | - |
| mdm | 15 / 15 | 9.50 / 17.00 / 6.15 - 31.69 | 96.69 / 104.59 / 86.59 - 121.87 | 61.84 / 76.18 / 35.95 - 103.28 | - | - |

All timestamps in runs.csv are milliseconds on one Stopwatch clock. t_spawn is just before Process.Start and t_started is its return. Exit and reply are timestamped by the event callback and frame reader. t_req is recorded after the server reads the first matching request headers. Cold means application stopped, with normal OS caches. On desktop-cold, t_exit includes test-requested desktop shutdown and may have a nonzero exit code. On native-cold, t_exit and pid refer to NativeHost, and desktopPid identifies the desktop.

## Cold startup

| Path | Start to process | Start to pipe | Start to first GET/HEAD | Process to pipe | Pipe to GET/HEAD | Process to GET/HEAD | Pipe to reply |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| desktop-cold | 11.14 / 17.40 / 8.37 - 21.68 | 164.62 / 175.07 / 147.84 - 182.84 | 475.21 / 518.42 / 435.20 - 546.51 | 150.49 / 161.27 / 137.26 - 167.29 | 307.50 / 364.49 / 284.36 - 377.97 | 457.52 / 507.27 / 423.59 - 538.14 | - |
| native-cold | 66.59 / 100.03 / 35.31 - 103.43 | 215.45 / 296.53 / 185.83 - 318.42 | 531.56 / 605.04 / 471.60 - 680.17 | 163.00 / 195.07 / 139.95 - 222.31 | 294.15 / 332.01 / 273.44 - 422.23 | 458.54 / 508.63 / 423.83 - 612.08 | 29.36 / 36.63 / 18.60 - 42.04 |

Cold timestamps record the first observation. The probe waits 1 ms between pipe queries and 2 ms between desktop queries. procPollMaxMs and pipePollMaxMs capture the largest actual gaps, including scheduling and query time. pipeDetectGapMs is the interval from the final absent reading to the first present one. A process snapshot can precede its reported timestamp by the time taken to enumerate it. Pipe presence is queried with WaitNamedPipe. Window detection looks for the BoltFetch WPF main-window title, including hidden HWNDs. windowNote explains absent observations.
Pipe sampling exceeded 5 ms in 15 trial(s), including 0 at first detection.
On native-cold, Pipe to reply includes the wait for a NativeHost retry (250 ms delay between attempts), connection, dispatch and response. Deltas are calculated per trial before aggregation. Close observations can appear out of order.

## Startup proxies and differences

Desktop --minimized against the running instance exits before pipe delivery. NativeHost with empty stdin exits before delivery. Their lifetimes approximate process/runtime overhead. Differences below are signed differences of medians, with overlapping stages and exit/dispatch overhead.

| Comparison | Difference (ms) |
| --- | ---: |
| Desktop warm exit minus desktop no-pipe exit | 45.16 |
| Desktop warm first request minus desktop no-pipe exit | 26.90 |
| NativeHost first request minus NativeHost EOF exit | 10.93 |
| NativeHost exit minus NativeHost EOF exit | 13.00 |
| Desktop warm first request minus CLI first request | 120.97 |
| Desktop cold first request minus CLI first request | 423.16 |
| NativeHost first request minus CLI first request | -7.37 |
| Desktop warm exit minus MDM second-process exit | 94.59 |

## Cleanup

- Desktop profili: klasor varligi ve dosya SHA-256 listesi dogrulandi.
- MDM profili: klasor varligi ve dosya SHA-256 listesi dogrulandi.
- HKCU Run\BoltFetch: deger, tur ve varlik kontrolu basarili.
- Chrome/Edge HKCU native messaging kaydi: once/sonra ayni.
- Gecici dizin temizlendi.
