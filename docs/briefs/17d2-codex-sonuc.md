Faz 17d2 ölçüm betiği `tools/bench` altında hazır. Satır sonları korundu, değişiklikler çalışma ağacında bırakıldı. Varsayılan 15 ölçüm turu ve soğuk turlar arasında 1 saniye bekleme var.

```powershell
# Tam ölçüm
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\bench\Measure-AddPath.ps1

# Yalnız soğuk yollar
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\bench\Measure-AddPath.ps1 -Paths "desktop-cold,native-cold"

# Varyant klasörüyle
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\bench\Measure-AddPath.ps1 -Paths "desktop-cold,native-cold" -DesktopDir .\publish\desktop-r2r
```

CSV’ye `t_proc`, `t_pipe`, `t_window`, pencere notu, aşama farkları ve yoklama aralıkları eklendi. Mevcut `t_req` ile birlikte özet, yol başına medyan/p90 ve NativeHost için pipe’tan yanıta geçen süreyi gösteriyor.

PowerShell 5.1 kuru koşusu ve iki soğuk yolun sentetik testi geçti. Son sentetik koşuda üç turda yoklama aralığı 5 ms’yi aştı. Pipe’ın ilk görüldüğü aralık altı turun tamamında 5 ms’nin altındaydı. Gerçek ölçüm Opus’a kaldı.