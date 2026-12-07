# Faz 17d2 - Add path

Desktop publish directory: `C:\dev\BoltFetch\publish\desktop`

Requested per path: 15 measured + 2 warm-up. Successful measured rows enter the statistics.

Each timing cell shows median / p90 / min - max (ms).

| Path | OK / attempted | Start call | Process exit | First GET/HEAD | Send to reply | Send to GET/HEAD |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| desktop-no-pipe | 15 / 15 | 2.38 / 2.95 / 2.10 - 4.62 | 147.52 / 167.46 / 143.22 - 174.62 | - | - | - |
| desktop-warm | 15 / 15 | 5.94 / 7.83 / 3.95 - 10.56 | 180.14 / 195.04 / 173.54 - 208.47 | 159.01 / 181.96 / 151.70 - 191.05 | - | - |
| native-eof | 15 / 15 | 2.04 / 3.74 / 1.75 - 18.36 | 30.21 / 47.56 / 21.90 - 77.61 | - | - | - |
| native-warm | 15 / 15 | 2.39 / 3.91 / 1.98 - 6.63 | 46.70 / 64.38 / 39.29 - 71.18 | 44.44 / 67.14 / 37.71 - 75.21 | 40.95 / 55.74 / 34.83 - 65.93 | 41.50 / 63.69 / 35.43 - 68.44 |
| desktop-cold | 15 / 15 | 3.41 / 6.80 / 2.37 - 20.20 | 755.63 / 849.90 / 708.15 - 894.30 | 446.23 / 520.68 / 422.95 - 578.02 | - | - |
| native-cold | 15 / 15 | 2.81 / 6.50 / 2.44 - 7.69 | 243.99 / 327.45 / 227.84 - 350.11 | 517.56 / 581.39 / 476.16 - 622.66 | 239.22 / 320.19 / 223.17 - 339.77 | 514.78 / 575.70 / 473.49 - 614.52 |
| cli | 15 / 15 | 8.10 / 10.58 / 4.24 - 18.17 | 64.99 / 128.51 / 51.11 - 163.27 | 49.43 / 100.92 / 36.80 - 140.92 | - | - |
| mdm | 15 / 15 | 9.91 / 13.03 / 6.11 - 13.87 | 90.38 / 104.15 / 80.95 - 108.38 | 47.24 / 69.80 / 28.79 - 91.20 | - | - |

All timestamps in runs.csv are milliseconds on one Stopwatch clock. t_spawn is just before Process.Start and t_started is its return. Exit and reply are timestamped by the event callback and frame reader. t_req is recorded after the server reads the first matching request headers. Cold means application stopped, with normal OS caches. On desktop-cold, t_exit includes test-requested desktop shutdown and may have a nonzero exit code. On native-cold, t_exit and pid refer to NativeHost, and desktopPid identifies the desktop.

## Cold startup

| Path | Start to process | Start to pipe | Start to first GET/HEAD | Process to pipe | Pipe to GET/HEAD | Process to GET/HEAD | Pipe to reply |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| desktop-cold | 12.09 / 16.72 / 9.52 - 49.15 | 156.92 / 200.91 / 148.88 - 237.43 | 446.23 / 520.68 / 422.95 - 578.02 | 143.17 / 178.26 / 134.79 - 204.85 | 287.71 / 330.49 / 274.08 - 420.84 | 436.18 / 500.47 / 412.33 - 568.28 | - |
| native-cold | 64.51 / 101.87 / 48.15 - 109.81 | 215.14 / 296.52 / 198.75 - 330.27 | 517.56 / 581.39 / 476.16 - 622.66 | 150.63 / 201.32 / 138.36 - 234.29 | 285.21 / 318.39 / 274.68 - 346.63 | 459.43 / 492.18 / 413.04 - 526.68 | 29.79 / 37.56 / 17.40 - 38.79 |

Cold timestamps record the first observation. The probe waits 1 ms between pipe queries and 2 ms between desktop queries. procPollMaxMs and pipePollMaxMs capture the largest actual gaps, including scheduling and query time. pipeDetectGapMs is the interval from the final absent reading to the first present one. A process snapshot can precede its reported timestamp by the time taken to enumerate it. Pipe presence is queried with WaitNamedPipe. Window detection looks for the BoltFetch WPF main-window title, including hidden HWNDs. windowNote explains absent observations.
Pipe sampling exceeded 5 ms in 18 trial(s), including 0 at first detection.
On native-cold, Pipe to reply includes the wait for a NativeHost retry (250 ms delay between attempts), connection, dispatch and response. Deltas are calculated per trial before aggregation. Close observations can appear out of order.

## Startup proxies and differences

Desktop --minimized against the running instance exits before pipe delivery. NativeHost with empty stdin exits before delivery. Their lifetimes approximate process/runtime overhead. Differences below are signed differences of medians, with overlapping stages and exit/dispatch overhead.

| Comparison | Difference (ms) |
| --- | ---: |
| Desktop warm exit minus desktop no-pipe exit | 32.62 |
| Desktop warm first request minus desktop no-pipe exit | 11.49 |
| NativeHost first request minus NativeHost EOF exit | 14.23 |
| NativeHost exit minus NativeHost EOF exit | 16.49 |
| Desktop warm first request minus CLI first request | 109.58 |
| Desktop cold first request minus CLI first request | 396.80 |
| NativeHost first request minus CLI first request | -4.99 |
| Desktop warm exit minus MDM second-process exit | 89.77 |

## Cleanup

- Desktop profili: klasor varligi ve dosya SHA-256 listesi dogrulandi.
- MDM profili: klasor varligi ve dosya SHA-256 listesi dogrulandi.
- HKCU Run\BoltFetch: deger, tur ve varlik kontrolu basarili.
- Chrome/Edge HKCU native messaging kaydi: once/sonra ayni.
- Gecici dizin temizlendi.
