# Faz 17d2 - Add path

Desktop publish directory: `C:\dev\BoltFetch\publish\desktop-r2r`

Requested per path: 15 measured + 2 warm-up. Successful measured rows enter the statistics.

Each timing cell shows median / p90 / min - max (ms).

| Path | OK / attempted | Start call | Process exit | First GET/HEAD | Send to reply | Send to GET/HEAD |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| desktop-cold | 13 / 15 | 10.04 / 13.20 / 5.26 - 15.85 | 5716.09 / 5776.28 / 5646.65 - 5804.38 | 587.01 / 669.12 / 556.54 - 678.73 | - | - |
| native-cold | 14 / 15 | 4.63 / 6.46 / 2.84 - 7.40 | 854.54 / 882.51 / 818.74 - 898.53 | 1168.82 / 1214.60 / 1121.66 - 1223.23 | 848.85 / 874.40 / 811.74 - 889.52 | 1162.62 / 1208.39 / 1117.01 - 1220.26 |

All timestamps in runs.csv are milliseconds on one Stopwatch clock. t_spawn is just before Process.Start and t_started is its return. Exit and reply are timestamped by the event callback and frame reader. t_req is recorded after the server reads the first matching request headers. Cold means application stopped, with normal OS caches. On desktop-cold, t_exit includes test-requested desktop shutdown and may have a nonzero exit code. On native-cold, t_exit and pid refer to NativeHost, and desktopPid identifies the desktop.

## Cold startup

| Path | Start to process | Start to pipe | Start to first GET/HEAD | Process to pipe | Pipe to GET/HEAD | Process to GET/HEAD | Pipe to reply |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| desktop-cold | 8.61 / 12.07 / 7.42 - 16.01 | 154.27 / 189.97 / 149.43 - 200.79 | 587.01 / 669.12 / 556.54 - 678.73 | 145.83 / 180.28 / 140.95 - 184.78 | 437.58 / 476.45 / 404.55 - 491.89 | 578.53 / 658.24 / 545.63 - 662.72 | - |
| native-cold | 586.01 / 610.71 / 544.85 - 624.65 | 732.15 / 770.63 / 693.23 - 788.35 | 1168.82 / 1214.60 / 1121.66 - 1223.23 | 150.04 / 170.95 / 136.16 - 178.11 | 428.15 / 474.29 / 409.95 - 490.76 | 576.40 / 634.16 / 546.11 - 642.87 | 121.13 / 127.12 / 90.45 - 132.04 |

Cold timestamps record the first observation. The probe waits 1 ms between pipe queries and 2 ms between desktop queries. procPollMaxMs and pipePollMaxMs capture the largest actual gaps, including scheduling and query time. pipeDetectGapMs is the interval from the final absent reading to the first present one. A process snapshot can precede its reported timestamp by the time taken to enumerate it. Pipe presence is queried with WaitNamedPipe. Window detection looks for the BoltFetch WPF main-window title, including hidden HWNDs. windowNote explains absent observations.
Pipe sampling exceeded 5 ms in 18 trial(s), including 0 at first detection.
On native-cold, Pipe to reply includes the wait for a NativeHost retry (250 ms delay between attempts), connection, dispatch and response. Deltas are calculated per trial before aggregation. Close observations can appear out of order.

## Cleanup

- Desktop profili: klasor varligi ve dosya SHA-256 listesi dogrulandi.
- HKCU Run\BoltFetch: deger, tur ve varlik kontrolu basarili.
- Chrome/Edge HKCU native messaging kaydi: once/sonra ayni.
- Gecici dizin temizlendi.

## Notes

- desktop-cold: 13 / 15 gecerli tekrar.
- native-cold: 14 / 15 gecerli tekrar.
- Eksik olcum veya basarisiz kuru kosu.
