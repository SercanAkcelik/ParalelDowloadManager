# Brief 17d-ölçüm — Masaüstü ekleme yollarının gecikmesi (yalnız ölçüm)

Uygulayıcı: Codex (`workspace-write`). İnceleyen: Opus. Dayanak: PLAN.md "Faz 17 → 17d", `docs/bench/ANALIZ-FAZ15-SONRASI.md` (masaüstü `start` ~180–215 ms, CLI ~65 ms, MDM ikinci süreç 24–45 ms), `docs/bench/DEGERLENDIRME.md` öneri 4.

**Motor/uygulama kodu değişmez.** Amaç, hızlı yol yazmaya değip değmeyeceğine ve neresinin yavaş olduğuna veriyle karar vermek.

## Ölçülecek yollar (her biri ≥ 20 tekrar + 2 ısınma, medyan / p90)
1. **`--add`, uygulama açık:** `publish\desktop\BoltFetch.exe --add <url> --start` (bench'in kullandığı biçim; `tools/bench/lib/Clients.ps1`'e bak).
2. **NativeHost → pipe, uygulama açık:** `publish\desktop\BoltFetch.NativeHost.exe`'yi tarayıcının yaptığı gibi başlat (Chrome native messaging: stdin'e 4 bayt little-endian uzunluk + UTF-8 JSON; mesaj biçimi `src/BoltFetch.NativeHost/**` ve eklentiden `extension/**` ya da ilgili klasörden). Gönderim → yanıt çerçevesi ve → ilk HTTP isteği.
3. **`--add`, uygulama kapalı (soğuk):** uygulama hiç çalışmıyorken `--add` → ilk HTTP isteği.

Her yol için zaman damgaları (Stopwatch, aynı süreçte):
- `t_spawn` → süreç başlatıldı; `t_exit` → ekleyen süreç çıktı (çıkış kodu); `t_req` → yerel HTTP sunucusunda **ilk GET/HEAD isteğinin geldiği an**.
- Mümkünse ayrıştırma: süreç başlangıcı ile pipe bağlantısı arası (ör. `--add` için boş/geçersiz argümanla salt süreç ömrü; ya da ETW/`Process.StartTime`) — "süreç + çalışma zamanı yükü" ile "pipe devri + uygulamada işleme" payları ayrı görünsün.
- Karşılaştırma tabanı: aynı URL'le `publish\cli\boltfetch.exe` → ilk istek; MDM varsa (`tools/bench` MDM yolu) `/d` ikinci süreç süresi.

## Ortam
- İndirme hedefi: küçük dosya (`tiny` benzeri, ≤ 64 KB) sunan yerel HTTP sunucusu; ilk isteğin zamanını kaydetmeli (BenchServer'ın `tiny` senaryosunu ve yönetim/istatistik portunu kullanabilir ya da betik içinde basit `HttpListener` kurabilirsin — ilk istek zamanı ile aynı saat kaynağı şart).
- Masaüstü verisi/ayarı bench gibi yedeklenip geri yüklenir (`tools/bench/lib` yardımcılarını kullan; `CategorizeDownloads: false`); indirilen dosyalar geçici klasöre; bitince uygulama kapatılır, durum ölçüm öncesiyle aynı olmalı (settings.json, queue.json, LOCALAPPDATA, Run anahtarı, native messaging kaydı).
- NativeHost kaydı gerekmiyorsa (doğrudan exe başlatılıyorsa) kayda dokunma.

## Çıktı
- Betik: `tools/bench/Measure-AddPath.ps1` (+ gerekirse `tools/bench/lib/` altında yardımcı). Windows PowerShell 5.1 uyumlu.
- Sonuç: `docs/bench/results/addpath-<zaman>/` altında `runs.csv` + `summary.md` (yol başına medyan, p90, min–maks; `t_exit` ve `t_req`; ayrıştırma payları).
- `tools/bench/README.md`'ye kısa kullanım bölümü.

## Dokunulabilecek dosyalar
- `tools/bench/**`, `docs/bench/results/addpath-*`. **Dokunma:** `src/**`, `tests/**`, PLAN.md, diğer docs. **Commit atma.** Satır sonlarını koru.

## Son mesaj (Türkçe, kısa)
Yol başına medyan/p90 tablosu, paylar (süreç/çalışma zamanı vs pipe+uygulama), CLI ve MDM ile fark, ölçüm sınırlamaları, ortamın geri yüklendiğinin kanıtı. Önerin: hızlı yol değer mi, hangi parçada?
