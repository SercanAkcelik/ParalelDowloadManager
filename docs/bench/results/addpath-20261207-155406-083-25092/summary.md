# Faz 17d2 - Add path

Desktop publish directory: `C:\dev\BoltFetch\publish\desktop-folder-r2r`

Requested per path: 15 measured + 2 warm-up. Successful measured rows enter the statistics.

Each timing cell shows median / p90 / min - max (ms).

| Path | OK / attempted | Start call | Process exit | First GET/HEAD | Send to reply | Send to GET/HEAD |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| desktop-cold | 13 / 15 | 11.58 / 14.77 / 6.13 - 16.58 | 5795.07 / 5855.76 / 870.93 - 5915.16 | 649.23 / 705.36 / 614.93 - 765.77 | - | - |
| native-cold | 13 / 15 | 3.25 / 5.33 / 2.31 - 6.80 | 835.24 / 864.62 / 805.87 - 873.34 | 1236.54 / 1254.90 / 1188.06 - 1291.24 | 828.84 / 857.32 / 800.64 - 868.19 | 1233.73 / 1251.92 / 1182.39 - 1288.78 |

All timestamps in runs.csv are milliseconds on one Stopwatch clock. t_spawn is just before Process.Start and t_started is its return. Exit and reply are timestamped by the event callback and frame reader. t_req is recorded after the server reads the first matching request headers. Cold means application stopped, with normal OS caches. On desktop-cold, t_exit includes test-requested desktop shutdown and may have a nonzero exit code. On native-cold, t_exit and pid refer to NativeHost, and desktopPid identifies the desktop.

## Cold startup

| Path | Start to process | Start to pipe | Start to first GET/HEAD | Process to pipe | Pipe to GET/HEAD | Process to GET/HEAD | Pipe to reply |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| desktop-cold | 8.89 / 13.11 / 7.23 - 15.66 | 158.88 / 184.72 / 149.32 - 204.12 | 649.23 / 705.36 / 614.93 - 765.77 | 150.09 / 175.10 / 141.02 - 194.78 | 483.20 / 547.44 / 465.61 - 561.65 | 636.71 / 697.12 / 606.63 - 756.43 | - |
| native-cold | 562.86 / 588.83 / 530.19 - 598.01 | 722.36 / 758.44 / 673.08 - 786.43 | 1236.54 / 1254.90 / 1188.06 - 1291.24 | 145.94 / 179.18 / 142.88 - 212.82 | 497.09 / 545.09 / 477.56 - 563.12 | 655.99 / 714.49 / 628.55 - 717.63 | 119.13 / 130.50 / 54.96 - 130.96 |

Cold timestamps record the first observation. The probe waits 1 ms between pipe queries and 2 ms between desktop queries. procPollMaxMs and pipePollMaxMs capture the largest actual gaps, including scheduling and query time. pipeDetectGapMs is the interval from the final absent reading to the first present one. A process snapshot can precede its reported timestamp by the time taken to enumerate it. Pipe presence is queried with WaitNamedPipe. Window detection looks for the BoltFetch WPF main-window title, including hidden HWNDs. windowNote explains absent observations.
Pipe sampling exceeded 5 ms in 12 trial(s), including 0 at first detection.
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
