# Brief 17d2-ölçüm — Soğuk açılış: tarayıcı yolu ve açılış dökümü (yalnız ölçüm)

Uygulayıcı: Codex (`workspace-write`). Çalıştıran ve yorumlayan: Opus (sandbox dışı). Dayanak: PLAN.md "Faz 17 → 17d" ölçüm notu (`--add` soğuk 757 ms; NativeHost sıcak 37 ms), kullanıcı kararı: **soğuk açılış** iyileştirilecek.

**`src/**` değişmez.** Mevcut `tools/bench/Measure-AddPath.ps1` (+ `lib/AddPathTiming.cs`) genişletilir.

## Eklenecekler
1. **`native-cold` yolu:** uygulama kapalıyken NativeHost'a gerçek mesaj (sıcak yoldaki çerçeveyle aynı) → yanıt çerçevesi ve → ilk HTTP isteği. NativeHost uygulamayı `--minimized` ile kendisi başlatır (`src/BoltFetch.NativeHost/PipeHostBackend.cs`) ve pipe'ı `NativeHostSession.RetryInterval` (250 ms) aralıkla yokluyor (`src/BoltFetch.Core/NativeMessaging/NativeHostSession.cs`) — bu yoklamanın payı görünür olsun. Her tur sonunda uygulama kapatılır (soğuk tur nasıl yapıyorsa).
2. **Soğuk açılış dökümü** (hem `desktop-cold` hem `native-cold` için, kod değişikliği olmadan dışarıdan gözlenebilen damgalar, aynı Stopwatch saati):
   - `t_proc`: BoltFetch.exe sürecinin görüldüğü an (native-cold'da NativeHost başlatır; süreç listesini sık yokla ya da WMI olayı — hangisi doğruysa; doğruluk sınırını not et),
   - `t_pipe`: tek örnek pipe'ının (`SingleInstancePipe.DefaultPipeName()`, adı kaynaktan bul) ilk var olduğu an (`\\.\pipe\` listesini ya da `WaitNamedPipe`'ı sık yokla, ≤ 5 ms aralık),
   - `t_window`: ana pencere tutamacının oluştuğu an (`--minimized` ile gizli olabilir; bulunamıyorsa boş bırak ve nedenini yaz),
   - `t_req`: ilk HTTP isteği (mevcut).
   Özet: yol başına medyan/p90 `t_proc`, `t_pipe`, `t_req` ve aralarındaki farklar.
3. **Varyant karşılaştırması:** `-DesktopDir <klasör>` parametresi (varsayılan `publish\desktop`) ve `-Paths <liste>` (yalnız istenen yolları koştur, ör. `desktop-cold,native-cold`). Böylece Opus farklı publish ayarlarıyla (ReadyToRun vb.) üretilmiş masaüstü klasörlerini aynı betikle karşılaştırır. NativeHost aynı klasördeki `BoltFetch.exe`'yi başlattığı için varyant klasöründe NativeHost da bulunmalı — betik yoksa açık hata versin.
4. Soğuk turlar arasında sabit bekleme (ör. 1 sn) ve tur sayısı parametresi; soğuk tur `-Rounds` varsayılanı 15.

## Kurallar
- Dokunulabilecek: `tools/bench/**`. **Dokunma:** `src/**`, `tests/**`, PLAN.md, diğer docs. Commit atma. Satır sonlarını koru (yeni dosyalar mevcut komşularıyla aynı).
- Ortam geri yükleme mevcut betikteki gibi (profil, Run, native messaging kaydı; hash doğrulamalı).
- Windows PowerShell 5.1 uyumlu; stdin'e BOM yazılmaması düzeltmesi (`AddPathTiming.cs`, `Console.InputEncoding`) korunmalı.
- Sandbox'ta yapabildiğin kadar kuru koşu/sözdizimi kontrolü; gerçek ölçümü Opus yapar.

## Son mesaj (Türkçe, kısa)
Çalıştırma komutları (tam ölçüm, yalnız soğuk yollar, varyant klasörüyle), eklenen sütunlar, doğrulayamadıkların.
