# Faz 17d2 - Add path

Desktop publish directory: `C:\dev\BoltFetch\publish\desktop-folder`

Requested per path: 15 measured + 2 warm-up. Successful measured rows enter the statistics.

Each timing cell shows median / p90 / min - max (ms).

| Path | OK / attempted | Start call | Process exit | First GET/HEAD | Send to reply | Send to GET/HEAD |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| desktop-cold | 12 / 15 | 11.91 / 14.94 / 5.49 - 20.23 | 868.76 / 915.97 / 845.10 - 5804.64 | 672.10 / 704.74 / 642.02 - 734.92 | - | - |
| native-cold | 15 / 15 | 4.46 / 6.42 / 2.66 - 7.68 | 852.29 / 880.06 / 825.83 - 881.50 | 1229.18 / 1309.89 / 1205.72 - 1315.92 | 845.17 / 872.24 / 818.38 - 874.22 | 1226.18 / 1303.41 / 1202.47 - 1310.64 |

All timestamps in runs.csv are milliseconds on one Stopwatch clock. t_spawn is just before Process.Start and t_started is its return. Exit and reply are timestamped by the event callback and frame reader. t_req is recorded after the server reads the first matching request headers. Cold means application stopped, with normal OS caches. On desktop-cold, t_exit includes test-requested desktop shutdown and may have a nonzero exit code. On native-cold, t_exit and pid refer to NativeHost, and desktopPid identifies the desktop.

## Cold startup

| Path | Start to process | Start to pipe | Start to first GET/HEAD | Process to pipe | Pipe to GET/HEAD | Process to GET/HEAD | Pipe to reply |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| desktop-cold | 12.00 / 19.04 / 7.64 - 20.99 | 162.92 / 177.25 / 149.41 - 180.98 | 672.10 / 704.74 / 642.02 - 734.92 | 150.37 / 163.72 / 140.37 - 165.18 | 506.33 / 546.77 / 484.02 - 568.01 | 659.36 / 690.93 / 631.87 - 724.63 | - |
| native-cold | 567.64 / 598.04 / 544.51 - 608.13 | 725.35 / 755.61 / 688.99 - 788.04 | 1229.18 / 1309.89 / 1205.72 - 1315.92 | 150.92 / 175.76 / 138.22 - 195.11 | 516.73 / 581.30 / 494.51 - 605.79 | 665.22 / 729.66 / 638.47 - 747.65 | 125.70 / 133.18 / 91.47 - 136.91 |

Cold timestamps record the first observation. The probe waits 1 ms between pipe queries and 2 ms between desktop queries. procPollMaxMs and pipePollMaxMs capture the largest actual gaps, including scheduling and query time. pipeDetectGapMs is the interval from the final absent reading to the first present one. A process snapshot can precede its reported timestamp by the time taken to enumerate it. Pipe presence is queried with WaitNamedPipe. Window detection looks for the BoltFetch WPF main-window title, including hidden HWNDs. windowNote explains absent observations.
Pipe sampling exceeded 5 ms in 18 trial(s), including 0 at first detection.
On native-cold, Pipe to reply includes the wait for a NativeHost retry (250 ms delay between attempts), connection, dispatch and response. Deltas are calculated per trial before aggregation. Close observations can appear out of order.

## Cleanup

- Desktop profili: klasor varligi ve dosya SHA-256 listesi dogrulandi.
- HKCU Run\BoltFetch: deger, tur ve varlik kontrolu basarili.
- Chrome/Edge HKCU native messaging kaydi: once/sonra ayni.
- Gecici dizin temizlendi.

## Notes

- desktop-cold: 12 / 15 gecerli tekrar.
- Eksik olcum veya basarisiz kuru kosu.
