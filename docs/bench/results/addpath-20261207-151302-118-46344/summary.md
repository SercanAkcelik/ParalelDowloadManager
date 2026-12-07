# Faz 17d - Add path

Requested per path: 20 measured + 2 warm-up. Successful measured rows enter the statistics.

Each timing cell shows median / p90 / min - max (ms).

| Path | OK / attempted | Start call | Process exit | First GET/HEAD | Send to reply | Send to GET/HEAD |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| desktop-no-pipe | 20 / 20 | 2.45 / 3.55 / 1.96 - 4.39 | 157.55 / 170.65 / 145.10 - 233.82 | - | - | - |
| desktop-warm | 20 / 20 | 5.83 / 9.00 / 3.63 - 13.69 | 188.27 / 199.26 / 177.82 - 253.84 | 171.14 / 177.28 / 161.37 - 237.97 | - | - |
| native-eof | 20 / 20 | 1.97 / 2.42 / 1.69 - 2.53 | 24.68 / 33.90 / 20.34 - 46.43 | - | - | - |
| native-warm | 20 / 20 | 2.37 / 4.36 / 1.94 - 4.51 | 34.23 / 42.20 / 30.81 - 73.60 | 36.92 / 43.07 / 31.93 - 74.49 | 29.32 / 36.85 / 26.02 - 66.40 | 34.07 / 40.30 / 29.88 - 69.89 |
| desktop-cold | 20 / 20 | 3.89 / 4.78 / 2.47 - 5.29 | 987.53 / 5936.55 / 920.93 - 5959.14 | 757.16 / 778.18 / 713.68 - 795.21 | - | - |
| cli | 20 / 20 | 8.33 / 19.78 / 3.36 - 23.83 | 70.06 / 124.29 / 44.46 - 166.07 | 49.38 / 99.76 / 32.12 - 138.82 | - | - |
| mdm | 20 / 20 | 8.24 / 11.36 / 6.87 - 15.47 | 89.50 / 97.32 / 80.74 - 103.68 | 37.64 / 59.56 / 26.78 - 83.45 | - | - |

All timestamps in runs.csv are milliseconds on one Stopwatch clock. t_spawn is just before Process.Start and t_started is its return. Exit and reply are timestamped by the event callback and frame reader. t_req is recorded after the server reads the first matching request headers. Cold means application stopped, with normal OS caches. Cold t_exit includes test-requested shutdown and can have a nonzero exit code when the app needs to be terminated.

## Startup proxies and differences

Desktop --minimized against the running instance exits before pipe delivery. NativeHost with empty stdin exits before delivery. Their lifetimes approximate process/runtime overhead. Differences below are signed differences of medians, with overlapping stages and exit/dispatch overhead. They do not pinpoint when the pipe connects or isolate UI processing.

| Comparison | Difference (ms) |
| --- | ---: |
| Desktop warm exit minus desktop no-pipe exit | 30.72 |
| Desktop warm first request minus desktop no-pipe exit | 13.59 |
| NativeHost first request minus NativeHost EOF exit | 12.24 |
| NativeHost exit minus NativeHost EOF exit | 9.55 |
| Desktop warm first request minus CLI first request | 121.77 |
| Desktop cold first request minus CLI first request | 707.79 |
| NativeHost first request minus CLI first request | -12.46 |
| Desktop warm exit minus MDM second-process exit | 98.77 |

## Cleanup

- Desktop profili: klasor varligi ve dosya SHA-256 listesi dogrulandi.
- MDM profili: klasor varligi ve dosya SHA-256 listesi dogrulandi.
- HKCU Run\BoltFetch: deger, tur ve varlik kontrolu basarili.
- Chrome/Edge HKCU native messaging kaydi: once/sonra ayni.
- Gecici dizin temizlendi.
