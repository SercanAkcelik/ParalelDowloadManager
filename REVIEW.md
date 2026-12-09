# REVIEW

Kapatılmış bölümler: REVIEW-ARSIV.md.

## Faz 22a — onay penceresi — REVISE 1 (Codex inceledi, Opus ayıkladı, 2026-12-09)
Tam inceleme: `docs/briefs/faz22a-codex-review.txt`.

1. **P0 — pencere açılmıyor.** `CaptureConfirmWindow.xaml:15` `Label`'a `TextBlock` hedefli `BodyStrongText` stili veriliyor → WPF çalışma zamanı hatası, yakalama kuyruktan çıkmış olduğu için kaybolur. Label yerine TextBlock (ya da Label'a uygun stil). Ek: pencereyi gerçek uygulama temasıyla (App kaynakları / Theme.xaml) STA iş parçacığında oluşturan bir test (Phase18aUiTests'teki desen). Ayrıca `Pump()`'ta onay penceresi açılırken istisna olursa yakalama sessizce kaybolmasın: hata MessageBox ile gösterilsin.
2. **P1 — tarayıcı kaynağı IPC'de kayboluyor.** Bağlam menüsü cookie kapalıyken yalnız URL (+ eski autoStart) gönderebiliyor → masaüstünde `Capture == null` → onay atlanıyor (`autoStart=true` → sormadan başlar). Çözüm: NativeHost yolundan gelen her istek tarayıcı kaynaklıdır; native host / `NativeHostSession` tarafında `Capture`'ı her zaman (boş da olsa) doldur ya da IPC'ye açık bir `FromBrowser` işareti ekle. `--add` komut satırı yolu etkilenmesin. Test: metadata boşken start=true ve start=false → ikisi de onay.
3. **P1 — adres değiştirme yolu.** `App.xaml.cs:337` `TryCaptureChangeUrl` yalnız tarayıcı yakalamalarına (`Capture != null`) uygulansın; `--add URL [--start]` asla adres değiştirme penceresine gitmesin. Test ekle.
4. **P1 — probe ↔ onay yarışı.** İçerik türü henüz bilinmezken (uzantı media ipucu yok, probe sürüyor) İndir/Sonra indir'e basılırsa istek `MediaKind.File` olarak yazılabiliyor. Çözüm: medya türü bilinmiyorsa düğmeler probe bitene / hata verene / zaman aşımına kadar pasif ("Boyut alınıyor…" görünürken); uzantı ipucuyla tür zaten biliniyorsa bekleme yok. Hata/zaman aşımında İndir açılır. Test: probe sürerken CanExecute false, bitince true; hata sonrası true.
5. **P1 — Referer.** Probe ve indirme isteğinde Referer, hedef URL'yle aynı köken değilse yalnız köken (`scheme://host[:port]/`) olarak gönderilsin (tarayıcıların strict-origin-when-cross-origin davranışı). Ortak yerde (`AddUrlViewModel.CredentialsFor`/request kurulumu, ~:224) uygula ki Ekle penceresi de aynı kalsın. Test: aynı köken → tam, farklı köken → yalnız köken.
6. **P2 (kısmen) — testler.** `Cancel_adds_nothing` gerçek iptal akışını sınasın (probe başlamışken iptal → probe iptal edilir, `Result` boş, `AddRequests` çağrılmaz). Kontrollü probe zaman aşımı testi (sahte motor gecikmesi) ekle.

Alınmayan: HLS/DASH ayrı ses için onay penceresinde ffmpeg önerisi (Codex P2) — mevcut Ekle penceresinde de yok, indirme zaten "ffmpeg'i kur" eylemiyle duruyor; ayrı iş.
