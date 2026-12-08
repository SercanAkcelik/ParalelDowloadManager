# e2e düzeltme: UTF-8 BOM'lu JSON dosyaları bozuk sayılıyor

## Bulgu (uçtan uca kontrol, 2026-12-08)
`%LOCALAPPDATA%\BoltFetch\settings.json` geçerli JSON ama UTF-8 BOM (EF BB BF) ile başlıyorsa (ör. PowerShell 5.1 `Out-File -Encoding utf8` / `Set-Content -Encoding UTF8`, bazı düzenleyiciler) `SettingsStore` onu "bozuk ya da desteklenmeyen sürüm" sayıyor, `.bad-…` yedeği alıp varsayılanlara dönüyor (kullanıcının ayarları sessizce kaybolur). Neden: `JsonSerializer.Deserialize(ReadOnlySpan<byte>)` BOM'u atlamıyor.

## İstek
- `src/BoltFetch.Core/Settings/SettingsStore.cs` (okuma, ~satır 58–67) ve `src/BoltFetch.Core/Queue/DownloadManager.Persistence.cs` (~satır 203–207): deserialize etmeden önce baştaki UTF-8 BOM'u atla (span dilimle; kopya gerekmez). Gerekirse `ResumeJournal.cs:141` için de aynısı (yalnız aynı desen ise).
- Küçük ortak yardımcı uygunsa Core içinde (ör. `Utf8Bom.Skip(ReadOnlySpan<byte>)`), değilse yerinde.
- Yazma tarafı değişmez (BOM'suz yazmaya devam).
- Testler (`tests/BoltFetch.Tests`): BOM'lu geçerli settings.json → ayarlar okunur, `.bad-` dosyası oluşmaz, uyarı yok; BOM'lu queue.json → öğeler yüklenir. Mevcut test desenlerini izle.

## Kurallar
- Yalnız yukarıdaki dosyalar + yeni test dosyası/dosyaları. Commit atma. İnternetten bir şey indirme.
- Satır sonları karışık: `sed -i` kullanma; düzenlemeyi dosyanın mevcut satır sonunu koruyarak yap.
- Doğrulama: `dotnet build -c Release` 0 uyarı; `dotnet test --filter` ile yeni ve ilgili testler (SettingsStore*, Persistence*/Queue*). Sonucu `docs/briefs/e2e-bom-codex-sonuc.md` dosyasına kısa yaz.
