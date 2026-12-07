# Faz 17d2 - Add path

Desktop publish directory: `C:\dev\BoltFetch\publish\desktop`

Requested per path: 15 measured + 2 warm-up. Successful measured rows enter the statistics.

Each timing cell shows median / p90 / min - max (ms).

| Path | OK / attempted | Start call | Process exit | First GET/HEAD | Send to reply | Send to GET/HEAD |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| desktop-cold | 13 / 15 | 11.30 / 14.55 / 4.04 - 16.98 | 928.51 / 985.95 / 878.75 - 5836.54 | 720.38 / 772.68 / 677.72 - 807.40 | - | - |
| native-cold | 13 / 15 | 4.32 / 6.66 / 2.29 - 6.88 | 842.77 / 865.86 / 825.51 - 876.15 | 1282.19 / 1305.66 / 1235.16 - 1331.30 | 837.53 / 856.57 / 818.66 - 866.70 | 1279.68 / 1301.75 / 1231.96 - 1323.98 |

All timestamps in runs.csv are milliseconds on one Stopwatch clock. t_spawn is just before Process.Start and t_started is its return. Exit and reply are timestamped by the event callback and frame reader. t_req is recorded after the server reads the first matching request headers. Cold means application stopped, with normal OS caches. On desktop-cold, t_exit includes test-requested desktop shutdown and may have a nonzero exit code. On native-cold, t_exit and pid refer to NativeHost, and desktopPid identifies the desktop.

## Cold startup

| Path | Start to process | Start to pipe | Start to first GET/HEAD | Process to pipe | Pipe to GET/HEAD | Process to GET/HEAD | Pipe to reply |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| desktop-cold | 10.69 / 15.35 / 7.45 - 25.13 | 170.93 / 204.26 / 151.34 - 225.32 | 720.38 / 772.68 / 677.72 - 807.40 | 153.54 / 190.67 / 143.69 - 214.37 | 540.85 / 598.58 / 519.64 - 611.78 | 712.73 / 760.34 / 668.02 - 796.71 | - |
| native-cold | 563.89 / 585.57 / 544.01 - 597.22 | 729.46 / 743.52 / 701.74 - 747.51 | 1282.19 / 1305.66 / 1235.16 - 1331.30 | 152.22 / 181.15 / 143.58 - 203.49 | 552.93 / 598.75 / 527.77 - 605.08 | 724.67 / 755.19 / 675.55 - 758.08 | 122.88 / 134.36 / 76.16 - 140.53 |

Cold timestamps record the first observation. The probe waits 1 ms between pipe queries and 2 ms between desktop queries. procPollMaxMs and pipePollMaxMs capture the largest actual gaps, including scheduling and query time. pipeDetectGapMs is the interval from the final absent reading to the first present one. A process snapshot can precede its reported timestamp by the time taken to enumerate it. Pipe presence is queried with WaitNamedPipe. Window detection looks for the BoltFetch WPF main-window title, including hidden HWNDs. windowNote explains absent observations.
Pipe sampling exceeded 5 ms in 10 trial(s), including 0 at first detection.
On native-cold, Pipe to reply includes the wait for a NativeHost retry (250 ms delay between attempts), connection, dispatch and response. Deltas are calculated per trial before aggregation. Close observations can appear out of order.

## Cleanup

- Desktop profili: klasor varligi ve dosya SHA-256 listesi dogrulandi.
- HKCU Run\BoltFetch: deger, tur ve varlik kontrolu basarili.
- Chrome/Edge HKCU native messaging kaydi: once/sonra ayni.
- Gecici dizin temizlendi.

## Notes

- desktop-cold: 13 / 15 gecerli tekrar.
- native-cold: 13 / 15 gecerli tekrar.
- Eksik olcum veya basarisiz kuru kosu.
