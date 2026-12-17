# REVIEW arşivi (kapatılmış bölümler)

# REVIEW — UI yeniden tasarım (revize 1) — ✅ Kapatıldı

### Kaynak: Opus + Codex çapraz incelemesi, ekran kontrolü

Brief: `docs/briefs/ui-redesign.md`. Codex inceleme dökümü: `docs/briefs/ui-redesign-codex-inceleme.md`.

Görsel (ekran görüntüsünden):
1. **Vurgu rengi tutarsız.** Fluent onay kutusu/radyo/TextBox odak çizgisi sistem vurgusunu (bu makinede mor) kullanıyor, bizim düğmeler #005FB8. Theme.xaml'da Fluent'in vurgu kaynaklarını (SystemAccentColor, SystemAccentColorLight1-3, SystemAccentColorDark1-3 ve bunlardan türeyen Accent* fırçaları — Fluent.xaml'daki gerçek anahtar adlarına bak) #005FB8 ailesine sabitle. Çalışma anında onay kutusunun mavi olduğunu doğrula.
2. **Pencere kenarında renkli çerçeve.** Tüm pencerelerde içerik çevresinde ~8px pembe/gri tonlu (Mica/backdrop) çerçeve görünüyor; içerik beyaz, kenar tonlu. `DialogWindow` stilinde arka plan tüm pencereyi düz SurfaceBrush ile kaplamalı (backdrop'ı kapat ya da Fluent Window şablonundaki iç boşluk/kenarlığı sıfırla). Hiçbir pencerede tonlu kenar kalmasın.
3. **Hız sütunu:** etkin olmayan satırlarda iki satır "—" görünüyor. `AcceptsProgress` false iken Hız sütunu boş kalsın. Başlık ile değer hizası aynı olsun (ikisi de sağa ya da ikisi de sola).
4. **Ayrıntı ayırıcısı** (DetailsSplitter) kalın gri bant gibi; görünür çizgi 1px DividerBrush olsun, tutma alanı ~6px şeffaf kalsın.
5. **Ayrıntı panelinde hata tekrarı:** üstte bant zaten mesaj+eylem düğmesini gösteriyor. Paneldeki "Hata" bölümünde yalnız ham hata metni (RawErrorText) ve gerekirse ErrorDetail kalsın; eylem düğmesi ve büyük kırmızı mesaj kaldırılabilir — ama binding yolları başka yerde (bantta) bulunduğu için sorun yok.

Codex bulguları (kabul):
6. **Kuyruk bitince işareti görünmüyor** (Fluent, işaret alanını IsCheckable=True iken çiziyor). IsCheckable=True yap; tıklamada WPF'nin IsChecked'i kendisi çevirmesine karşı OneWay bağ + komut zaten değeri ayarlıyor; seçili öğeye tekrar tıklayınca işaret düşmemeli (gerekirse Click'te `e.Handled`/bağı yeniden okut). Etiketleri mümkünse `CompletionActions`'tan üret; olmuyorsa sabit kalabilir.
7. **Durum çubuğu taşma:** sağdaki göstergeleri genişliği sınırlı yap (Grid sütunu / WrapPanel), PersistWarning'e tam metni gösteren ToolTip. `CompletionStatusText` ile `CompletionWarning` tekrarını azalt: durum çubuğunda tek gösterge yeterli — Uyku/Kapat iken WarningBrush ile `CompletionWarning` metni, Çık iken `CompletionStatusText`.
8. **Ayrıntılar açılınca liste çok küçülüyor.** Açılışta ve pencere boyutu değişince DetailsScroll.Height'ı, liste için en az ~160 DIP kalacak şekilde sınırla (SizeChanged + expander Expanded). Varsayılan açılış yüksekliği pencerenin ~%40'ı, en çok 260.
9. **Liste klavye odağı:** satıra `IsKeyboardFocusWithin` iken görünür odak işareti (ör. 1px AccentBrush iç kenar veya sol 2px çizgi). PrimaryButton'a `IsDefaulted` görünümü.
10. **Sağ tık hedef satırı seçmiyor:** fareyle sağ tıklanan satır seçili değilse önce onu tek seçim yap (zaten seçiliyse çoklu seçimi koru). DataGrid `PreviewMouseRightButtonDown` ile.
11. **ScheduleEnabled bildirimi:** yalnız bool değiştiğinde ve `_scheduler.Update` sonrasında bildir.
12. **CompletionStatusText** eşleşme yoksa null döndürsün (`FirstOrDefault`); `SetCompletionAction` tanımsız enum değerini (`Enum.IsDefined`) yok saysın.

Kapsam dışı (not): Adres değiştir / Araç kurulumu / Güç geri sayımı pencerelerinde Escape ile iptal HEAD'de de yoktu; bu turda eklenmiyor.

# REVIEW — Faz 18a (revize 1) — ✅ Kapatıldı

### Faz 18a — Bölüm A (Core) revize 1 (kaynak: Codex incelemesi `docs/briefs/18a-codex-inceleme.md` + Opus)

1. **Probe ↔ uygulama arası yarış** (`DownloadManager.ChangeUrl.cs` ~296). Journal kilidi ile `_lock` arasına Resume/Retry girerse
   motor `AcquireTarget`'ta kilitli + aynı URL journal görüp `DownloadInProgress` ile öğeyi Failed yapar. Ayrıca probe sırasında
   başlayıp yeniden Paused/Failed olan öğe denetimden geçiyor.
   Düzeltme: `Entry`'ye "URL değişiyor" bayrağı (ör. `ChangingUrl`); ilk kilit bölümünde kurulur, `finally`'de kalkar.
   Bayrak varken `ScheduleLocked` öğeyi başlatmaz (Resume/Retry Queued yapabilir ama başlatma bayrak kalkınca olur — kalkınca
   `ScheduleLocked` çağır), ikinci `ChangeUrlAsync` `InvalidState` döner. Ek olarak ilk anlık görüntüdeki `DownloadItem` örneğini
   (ya da bir sürüm sayacını) sakla; ikinci denetimde `FinalPath`/`Url`/durum değişmişse `InvalidState`.
2. **`Rewrite` sonucu yok sayılıyor** (~355). Sahiplik + uyum denetimi ve yeniden yazım tek okuma üzerinden yapılsın;
   `Rewrite` `Ok` dönmezse (Missing/Corrupt/başka URL) kuyruk değişmez, `InvalidState` (açıklayıcı ileti).
3. **Restart'ta silme doğrulanmıyor** (~383). `DiscardFiles` hataları yutar; meta (ya da .part) silinemediyse `AppliedRestart`
   dönülmez: dosya varlığını denetle, kalmışsa kuyruk değişmez, `InvalidState` + "dosya silinemedi (kilitli?)".
4. **Kimlik bilgisi kökeni Core'da denetlensin** (`ChangeUrlModels.cs` ~76, ~247). `ChangeUrlCredentials`'a geriye uyumlu üçüncü
   alan ekle: `record ChangeUrlCredentials(string? Cookie, Uri? Referer, Uri? Source = null)` — `Source` yakalanan indirmenin URL'si.
   Cookie yalnız `Source` verilmiş ve `CaptureOptions.IsSameOrigin(Source, newUrl)` ise uygulanır/gönderilir; aksi halde yok sayılır
   (eski kuraldaki gibi). Referer köken denetimsiz kalabilir (sayfa→CDN meşru) ama http/https mutlak olmalı. XML doc'u güncelle.
   (Bölüm B şu an iki alanlı çağrıyla yazılıyor; Opus B'yi `Source` geçirecek şekilde düzeltecek — sen B dosyalarına dokunma.)
5. **Testler** (`Phase18aTests.cs` ~190, ~238, ~445):
   - Kuyruk dosyasını `FlushAsync` **öncesi** oku (senkron yazımı doğrula).
   - Ayna testi B'nin Range yanıtlarının **206** olduğunu doğrulasın (yanıt durumu kaydı yoksa: B'ye giden içerik isteklerinin
     hepsinde Range + If-Range=B ETag'i olduğu ve indirilen toplam baytın kalan bayta yakın olduğu; hangi yolu seçtiğini raporla).
   - Başarılı probe sürerken (probe'u bekleten kapı: `ContentGetHeadersGate` ya da HEAD için benzeri) `Resume` ve `Retry` yarış testleri:
     uygulama tutarlı (ya Applied + öğe yeni URL'yle sonra başlar, ya InvalidState + hiçbir şey değişmez), öğe asla `DownloadInProgress` ile Failed olmaz,
     `(1)` dosyası oluşmaz. Madde 4 için Cookie/Source testi.

Kabul: `dotnet build BoltFetch.sln -warnaserror` temiz, tam `dotnet test` yeşil. Not: Codex aynı anda Desktop/Ipc tarafını yazıyor
(senin dosyalarına dokunmuyor); build'de "dosya kullanımda" türü kilit hatası alırsan biraz bekleyip yeniden dene.

Uygulandı (Sonnet); Bölüm B Opus incelemesiyle onaylandı (revize gerekmedi).

# REVIEW — Faz 17c (revize 1–2) — ✅ Kapatıldı

### Faz 17c — revize 1 (Codex: `docs/briefs/17c-codex-inceleme.md`, Opus onayladı)

1. **Devralma yanlış pozitifi** (`SegmentManager.cs` ~315): 50 ms ve tek bayt farkı yetiyor; eşit hızlı bağlantıda iki okuma arasındaki kısa duraklama hızı %25'in altına düşürebilir. Devralma kararı için kurbanda en az 2 ilerleme örneği / makul bayt (ör. ≥ bir okuma tamponu) şartı ve hız tahmini son okumadan bu yana geçen süreyi de hesaba katsın (yalnız ilk bayttan ortalama değil). Test: eşit hızda, farklı zamanlarda gelen (patlamalı) okumalarla `takeover` oluşmaz.
2. **Boşta 25 ms yoklama maliyeti** (`SegmentWorker.cs` ~172): referans ya da aday kurban yokken de 40/sn uyanıyor. Kısa uyanmayı yalnız karar değişebilecek pencereyle sınırla (ör. referans hız varken ve henüz ölçüm penceresinde olan / yavaş olabilecek aktif segment varken; değilse eski olay + izleyici turu). Hız sınırı, 17b parkı, iptal davranışı aynen kalsın.
3. **drop_fast serisi** (`SegmentWorker.cs` ~466): üç ardışık ilerlemeli kopma `0 → bekleme → 0` üretiyor; stall (watchdog, `IsStall`) da `drop_fast` olabiliyor. Hızlı hak bir kopma serisinin yalnız ilk gövde kopmasına verilsin; seri, deneme kopmadan belirgin süre (ör. ≥ 1 sn) aktıktan sonra sıfırlanabilir. Stall ve `Retry-After` hiçbir zaman hızlı değil. `MaxRetries` sayımı aynı. Test: üç ardışık kopmada sıra `drop_fast(0)`, `transient(>0)`, `transient(>0)`.
4. **Testler** (`SplitConcurrencyTests.cs`): pay ortayı aşarsa devralma yapılmaz; bölme anında uçuştaki okumanın yeni `End`'de kırpılması ve journal'dan devam deterministik sınansın. Uçtan uca yavaşlık istek sırasına değil aralık başlangıcına bağlansın; 3 sn duvar saati sınırı yerine kontrollü zaman ya da trace tabanlı (ör. kurbanın bitişi bölmeden sonra X bayt içinde) kontrol.

Kabul: `dotnet build -c Release` 0 uyarı; tam `dotnet test` özet satırı (dalgalı testleri ayrıca tekrar koş ve raporla).

### Faz 17c — revize 2 (Opus ölçümü)

Eşleştirilmiş ölçüm (5 tur, baseline-16): slow1of3 **0,46 sn** (taban 0,93; hedef ≤ 0,40 ✗), drop2m 0,24 sn ✓, fazla aktarım 1,02 ✓. Trace (slow1of3 tur 3): hızlı iş ~30 ms'de bitiyor, devralma **151 ms**'de, kurban 278 ms'de kapanıyor (persisted 36 KiB @ ~128 KB/s). İki gecikme kaynağı:
1. Devralma kanıtı `delta >= TakeoverMinPadBytes` (16 KiB) 128 KB/s'de ~125 ms bekletiyor. Kanıt için bayt şartını küçült (ör. ≥ 4 KiB; ≥ 2 örnek ve duraklamasız hız şartı kalsın) — yanlış pozitif testleri geçmeye devam etmeli.
2. Pay = hız × 100 ms, alt sınır 16 KiB → kurban bölmeden sonra ~125 ms daha indiriyor. Payı ~hız × 30 ms, alt sınır 4 KiB yap (üst sınır 128 KiB kalabilir); kırpma/journal yolu zaten sınanıyor.
Testleri yeni sabitlere göre güncelle. Kabul: build 0 uyarı, tam test özeti.

# REVIEW — Faz 17d2 (revize 1) — ✅ Kapatıldı

Kapanış: 1–3 uygulandı (Sonnet; inceleme Codex `docs/briefs/17d2-codex-inceleme.md`). 754/754 test. Madde 1 (`Show` ertelemesi) ölçümde pipe → GET'i düşürmedi (~285 ms kaldı); asıl pay pencere/viewmodel kurulumu, PLAN 17d2 notunda. Madde 2: monotonik son tarih, kalan süreyle sınırlı bağlantı/yoklama. Madde 3: pipe görünmesinden ilk gönderime ≤ 75 ms (3 denemenin en iyisi), yarışta iki başlatma kesin, yanıtsız pipe'ta pencere sınırında biter.

# REVIEW — Faz 17b (revize 1) — ✅ Kapatıldı

Kapanış: 1–7 uygulandı (Sonnet; inceleme Codex `docs/briefs/17b-codex-inceleme.md` + Opus). 747/747 test. Madde 1'in (sayaç taşıma) deterministik testi mock eksikliğinden yazılamadı; kod incelemesiyle doğrulandı. Özet istek: `failures`/`reProbes` parçayla taşınır; `segment_return` `ReturnToPending`'den önce; devir testleri olay sırasına bağlı; erken uyanma, tek bağlantı 429, kısmi devir (`range.start == persisted`) ve park sırasında iptal testleri; park eden worker `IdleWorkers`'a girmez.

# REVIEW — Faz 17a (revize 1) — ✅ Kapatıldı

Kapanış: 1–5 uygulandı (Codex). 741/741 test; gofile5 trace 8 → 7 → 6 → 5. Ölçüm PLAN.md "17a" notunda.

Özet istek: 429 anında gözlem = akan yanıt + başlık bekleyen diğer denemeler (gerçek gofile5'te 429'lar 206'dan önce gelir); yalnız başlık bekleyene dayanan düşüş dalga başı sınırının yarısının altına inmez; akan yanıt varsa tabansız; gözlem 0 ya da ≥ sınır → eski yarılama + cooldown. Trace `streaming`, `awaiting_headers`, `floored`.

# REVIEW — Faz 11b (revize 1) — ✅ Kapatıldı (`ce91e87`)

Kapanış: 1–12 uygulandı. Build `-warnaserror` 0 uyarı, 526/526 test. Ekranda yeniden doğrulandı:
- Tepsiden geri getirme artık ikonik kalmıyor; tekrar küçültünce yine gizleniyor.
- Gizliyken indirme sürerken tepsi Çıkış → pencere geliyor ve onay soruluyor → Paused, `.part` + journal korunuyor.
- Yeniden açılınca devam aynı adla tamamlanıyor, hash eşit.
- Süresi dolmuş balona tıklamak yalnız pencereyi getiriyor.
- Hayalet simge yok.

6 (menü dışına tıklama) ve sürükle-bırak gerçek fareyle denenemedi → PLAN.md Faz 11b notu.

İnceleme: REVİZE. Kaynak: çalışma ağacındaki Faz 11b (commit edilmedi), `inceleyici` raporu + Opus'un Debug exe ile UIA/Win32 denemesi.
Doğrulananlar: build `-warnaserror` 0 uyarı, 526/526 test, satır sonları korunmuş (LF). `NOTIFYICONDATAW` x64 düzeni doğru. Ekranda (UIA/Win32):
- Tepsi simgesi taşma alanında "BoltFetch" olarak görünüyor. Kapanıştan sonra hayalet simge yok.
- Küçültünce pencere gizleniyor ve görev çubuğu düğmesi kalkıyor.
- Menü: Göster / Hepsini duraklat (CanExecute'a göre) / Çıkış.
- Tepsideyken indirme tamamlanınca balon kuruluyor. Tıklayınca öğe seçiliyor. Dosya kaynakla bayt bayt aynı.
- Pano izleme:
  - Kapalıyken bildirim yok.
  - Açıkken düz metin, ftp, iki URL ve cümle içi URL için yok; kırpılmış tek URL için var.
  - Balon tıklayınca Ekle penceresi URL dolu açılıyor.
- `--minimized`:
  - Pencere açılmadan başlıyor ve kuyruk yükleniyor.
  - İkinci örnek `--minimized` ile 0 döndürüyor ve hiçbir şey göstermiyor.
  - Simge tıklayınca pencere geliyor.
- Windows ile başlat:
  - Açınca Run değeri `"…\BoltFetch.Desktop.exe" --minimized` oluyor.
  - Kapatınca siliniyor.

Kurallar aynı: commit yok, satır sonları korunur, `-warnaserror` 0 uyarı, tüm testler yeşil.

## Engelleyici
1. **Tepsiden geri getirme pencereyi küçültülmüş bırakıyor** (ekranda görüldü, iki kez).
   - Gözlem: simge/Göster/balon tıklandıktan sonra pencere `IsWindowVisible=true` ama `IsIconic=true`. Görev çubuğunda simge durumunda kalıyor, ekrana gelmiyor.
   - Neden: `App.BringToFront` gizli pencerede önce `WindowState = Normal` atıyor, sonra `Show()` çağırıyor. HWND gizliyken durum değişikliği uygulanmıyor.
   - Düzeltme: önce `Show()`, sonra `WindowState`'i geri yükle (gerekirse `ShowWindow(SW_RESTORE)`).
   - Ayrıca küçültmeden önceki durum (`Normal`/`Maximized`) saklanmalı ve geri getirmede o duruma dönülmeli (inceleyici 6).
   - Bu hatanın yan etkisi: pencere küçültülmüş-görünür kalınca sonraki küçültmede `StateChanged` gelmiyor ve pencere bir daha tepsiye gizlenmiyor.
2. **Gizliyken indirme sürerken tepsi "Çıkış" çöküyor** (ekranda doğrulandı).
   - Gözlem: "Pencere kapatılırken Visibility Visible olarak ayarlanamaz veya Show … çağırılamaz" kutusu çıkıyor, uygulama kapanmıyor.
   - Neden: `MainWindow.OnClosing` → `EnsureVisibleForDialog` → `Show()`, `Closing` olayının içinde çağrılıyor.
   - Düzeltme: `OnClosing`'de `e.Cancel = true` ve `_shuttingDown` denetiminden sonra, pencere görünmüyorsa ve indirme sürüyorsa `Dispatcher.BeginInvoke(() => { app.BringToFront(); Close(); })` + return. Böylece onay sonraki turda görünür pencereyle açılır.
   - Tepsi Çıkış işleyicisinde de `HasRunningDownloads` ise `Close()`'dan önce `BringToFront()` çağrılsın.
   - `await` sonrası iki `EnsureVisibleForDialog` çağrısı kalabilir.

## Önemli
3. **Simge eklenemezse uygulama kaybolur** (`TrayIcon.cs` AddIcon, `MainWindow` StateChanged, `App` `--minimized`).
   - `TrayIcon.IsAdded` dışarı açılsın. Yalnız `IsAdded` ise küçültmede `Hide()` yapılsın.
   - `--minimized` modunda simge yoksa pencere `Minimized` olarak gösterilsin (görev çubuğunda kalır).
   - `NIM_ADD` başarısızsa `NIM_MODIFY` denensin; başarılıysa `_added = true`. Bu, `TaskbarCreated` gelip simge zaten var olduğunda da geçerli.
   - İsteğe bağlı: oturum açılışında kabuk hazır değilse kısa zamanlayıcıyla birkaç yeniden deneme.
4. **Eski balon tıklaması yanlış eylemi çalıştırıyor** (`TrayIcon.cs`, tek `_balloonAction` yuvası).
   - `NIN_BALLOONTIMEOUT` (0x404) ve `NIN_BALLOONHIDE` (0x403) gelince `_balloonAction = null`.
   - Böylece Bildirim Merkezi'ndeki eski bir bildirim en son pano URL'sini açmaz. Eski bildirim tıklaması yalnız pencereyi göstersin.
5. **Kapanışta pano balonu** (`App.xaml.cs` `UrlCopied`): `viewModel.IsClosing` ise hiçbir şey yapılmasın, ya da `ShutdownAsync` başında izleme kapatılsın.
6. **Tepsi menüsü odak deseni** (`App.OpenTrayMenu`).
   - Menü UIA ile açıldı ve doğru konumda çıktı. Dışarı tıklayınca kapanması gerçek fareyle denenemedi.
   - Bilinen sağlam desen: önce `IsOpen = true`, ardından `PresentationSource.FromVisual(_trayMenu)` hwnd'sine `SetForegroundWindow`. Bu desene geçilsin.

## Küçük (hepsi yapılacak)
7. `CommandLineRequest` kullanım metni `--minimized`'ı da ansın.
8. `App.xaml.cs:129` yorumu gerçeğe uysun (açılıştaki Run eşitleme hatası sessizce yutuluyor).
9. `MainViewModel.CurrentSettings` kullanılmıyorsa kaldırılsın.
10. `ClipboardMonitor`: `GetText` sonrası uzunluk sınırı zaten var. Metin 8 KiB'tan uzunsa filtreye hiç verme (erken çık).
11. `DropData` `.url` okuma:
    - En çok 64 KiB + 1 bayt oku (TOCTOU yok).
    - UTF-8 değilse sistem ANSI kod sayfasına düş (`Encoding.Default` .NET'te UTF-8'dir. `CodePagesEncodingProvider` gerekiyorsa ASCII dışı URL'yi yok saymak da kabul edilir; yorumla belirt).
12. Tepsi ipucu ilk açılışta da sayıları göstersin (şu an yalnız `CountsText` değişince güncelleniyor; UIA'da ilk ipucu "BoltFetch").

## Sonraya (uygulayıcıda iş yok; Opus PLAN.md'ye not düşer)
- Run yazımı başarısız olursa `StartWithWindows=true` ayarda kalıyor (mesaj gösteriliyor).
- Pano balonunda tam URL görünüyor; imzalı URL'ler Bildirim Merkezi geçmişinde kalabilir.
- Geliştirme exe'si ayar açıkken çalıştırılırsa Run o exe'ye eşitlenir.

# REVIEW — Faz 11a (revize 1) — ✅ Kapatıldı

Kapanış: 1–7 uygulandı (sunucu döngüsü OCE dışı istisnada `RecoverAsync` ile yeni örnek kurar, handler hatası = red, `next` sızıntısı giderildi, Mutex `UnauthorizedAccessException` → `Shutdown(5)`, bekleyen istek sınırı 32, `LibraryImport` + `AllowUnsafeBlocks`). 8 PLAN.md Faz 11a notuna yazıldı. Build `-warnaserror` 0 hata, 482/482 test; iki süreç denemesi tekrarlandı (`--add` → 0, URL Ekle penceresinde; `ftp://` → uyarı, ilk pencerede bir şey yok; temiz kapanış).

İnceleme: REVİZE (küçük). Kaynak: çalışma ağacındaki Faz 11a (commit edilmedi), `inceleyici` raporu + Opus iki süreç denemesi. Güvenlik tasarımı ve kabul testleri yeterli bulundu (ACL, FirstPipeInstance, istemci CurrentUserOnly, 8 KiB/negatif uzunluk, zaman aşımı, URL doğrulama, ikinci örnek SettingsStore'dan önce çıkıyor).

1. `src/BoltFetch.Core/Ipc/SingleInstancePipe.cs` `RunAsync`: döngü yalnız OCE yakalıyor. `CreateInstance(first:false)` hatası, `_handler` istisnası veya `ServeAsync`'ten beklenmeyen istisna (ör. ObjectDisposedException) sunucu görevini bitirir → oturumun geri kalanında `--add` "ulaşılamadı". Düzeltme: `_handler` çağrısı try/catch (hata = red); döngüde OCE dışı istisnaları yut (gerekirse kısa bekle) ve yeni örnekle devam et. Testle sabitle (fırlatan handler sonrası geçerli mesaj kabul).
2. Aynı yer: `ServeAsync` kapanış token'ıyla OCE fırlatırsa `pipe = next` atanmadan çıkılıyor; `next` (dinleyen örnek) dispose edilmiyor, `served` iki kez kapatılıyor. Düzeltme: `next`'i finally'de de dispose et veya atamayı `ServeAsync`'ten önce yap.
3. `src/BoltFetch.Desktop/App.xaml.cs` `new Mutex(...)`/`WaitOne(0)`: aynı oturumda başka kullanıcı adı kısıtlayıcı ACL ile önceden oluşturursa `UnauthorizedAccessException` yakalanmıyor → OnStartup çöker. Düzeltme: yakala, MessageBox + `Shutdown(5)`; devralma yok.
4. `App.xaml.cs` `_pending`: sınırsız kuyruk (Faz 13 tarayıcı girişi buraya bağlanacak). Üst sınır 32; aşılınca `OnRemoteRequest` false (red).
5. (nit) `OnRemoteRequest` içinde `_viewModel.IsClosing` arka plan iş parçacığından kilitsiz okunuyor — yorumla belirt (asıl karar UI iş parçacığında `Enqueue`'da).
6. (nit) `SingleInstancePipe.cs` `CurrentUserSid()`/`CreateSecurity()`: `WindowsIdentity.GetCurrent()` için `using var`.
7. (nit) `src/BoltFetch.Desktop/Services/Win32.cs`: `AllowSetForegroundWindow` özeti → "Hedef sürece (ilk örneğe) öne alma hakkı tanır."; tutarlılık için `LibraryImport`.
8. (not) İlk örnek kapanırken gelen istek Rejected → ikinci süreç 3 ile çıkıyor (yeniden deneme yok). Kabul edilebilir; PLAN.md Faz 11a notuna yazılacak.

Opus iki süreç denemesi (düzeltmelerden önce, Debug exe, boş `%LOCALAPPDATA%\BoltFetch` ile; deneme sonrası oluşan queue.json silindi): ilk örnek açıkken `--add http://127.0.0.1:9/test-a.bin` → ikinci süreç 0 ile çıktı, ilk pencerede "URL ekle" URL dolu açıldı (UI Automation ile okundu). Ekle penceresi açıkken `--add … --start` → 0, pencere kapanınca öğe listede ve başlatıldı. `--add ftp://x/y` → "Yalnız http/https URL'leri desteklenir." kutusu, ilk pencerede bir şey yok. Fazla argüman → "Yalnız tek bir URL verilebilir." Hata kutularının çıkış kodu (2) gözle doğrulanmadı (kutu UIA ile kapatılamadı, süreç sonlandırıldı). İlk örnek pencere kapatılınca temiz çıktı. Ekran görüntüsü alınamadı (computer-use uygulamayı tanımadı); doğrulama UIA metniyle.

# REVIEW — Faz 10 (revize 1–3) — ✅ Kapatıldı (`1452623`)

İnceleme: REVİZE. Kaynak: çalışma ağacındaki Faz 10 (commit edilmedi), `inceleyici` raporu + Opus.
Doğrulananlar: build `-warnaserror` 0 uyarı, 432/432 test (35 yeni). `GetMap` kilit altında ve boşluksuz; MOTW yalnız tamamlanınca, journal silindikten sonra tek noktada; settings.json atomik, bozuk dosya yedekleniyor, proxy kimlik bilgisi DPAPI bloğunda (test dosyayı tarıyor); `FinalUrl` queue.json'a yazılmıyor; ErrorCatalog tüm enum değerlerini kapsıyor; debounce zamanlayıcıları atılıyor; yeni pencereler WorkArea'ya sığıyor; satır sonları korunmuş.
Aşağıdakiler düzeltilmeden onay yok. Core maddelerine test ekle. Kurallar aynı: commit yok, satır sonları korunur, `-warnaserror` 0 uyarı, tüm testler yeşil.

## Önemli
1. **HTTP durum kodu mesajı arayüze ulaşmıyor.** `ItemDetailsViewModel.cs:244` ve `MainViewModel.cs:549` `ErrorCatalog.Get(code)`'u durum kodsuz çağırıyor; `DownloadItem`'da durum alanı yok → 401/403/404 hep genel "Sunucu isteği başarısız" + "Yeniden dene". Düzeltme: `BoltFetchException.StatusCode` → `DownloadItem.HttpStatus` (`int?`; queue.json'a yazılabilir), `DownloadManager.Run.cs` hata yolunda doldurulsun, Retry/Resume'da temizlensin; iki çağrı `Get(code, status)` kullansın. Test: 404 dönen mock sunucu → öğe `HttpStatus == 404`, `Get` → `CheckUrl`.
2. **"Dosyayla birlikte sil" sessizce dosya bırakıyor.** `DownloadManager.Run.cs:303` (journal başka URL'ye ait → hiçbir şey silinmiyor, boş liste) ve `DownloadManager.cs:515/525` (`shared` → silme yok, `FailedPaths` boş). Düzeltme: bu durumlarda diskte var olan aday yollar `RemoveResult`'ta ayrı bir listede (`SkippedPaths` + kısa neden) dönsün; Desktop mesajı bunları da göstersin ("başka bir indirmeye ait olduğu için silinmedi"). Test (iki durum).

## Küçük (hepsi yapılacak)
3. **Tanımsız `ErrorCode` çöküşü.** `DownloadManager.Persistence.cs:249` doğrulamasız yüklüyor (`"ErrorCode": 99`); `ErrorCatalog` switch'i `_` dalsız → `SwitchExpressionException`, `NotifyCanExecuteChanged` içinde işlenmez. Düzeltme: yüklemede `Enum.IsDefined(ec) ? ec : Unknown`; `ErrorCatalog.Get` başında `!Enum.IsDefined(code)` → `Unknown` girdisi (derleme zamanı denetimi korunur). Test.
4. **Ayrıştırılamayan proxy adresi düz metin sır taşıyabilir.** `AppSettings.cs:93-107`: `user:pass@proxy:8080` (şemasız) `UserInfo` boş ayrışıyor; mod Sistem/Yok'a geçilince alan düz metin yazılıyor. Düzeltme: Normalize sonrası adreste `@` kalıyorsa ya da adres geçerli http/https mutlak URL değilse ve mod Elle değilse `ProxyAddress` = null (Elle modda kaydetme zaten engelleniyor; Core'da da `@` içeren adres hiçbir modda dosyaya yazılmasın). Test.
5. **Yeniden eklemede `Uri.ToString()`.** `MainViewModel.cs:574`, `ItemDetailsViewModel.cs:61/63`: kaçışlar çözülüyor (`%23`, `%2F`) → Add penceresine giden URL farklı olabilir. Yeniden ekleme/kopyalama için `AbsoluteUri`; salt gösterimde `ToString` kalabilir.
6. **Çalıştırılabilir uzantı listesi eksik** (`MainViewModel.cs:31`): `.iso .img .vhd .vhdx .chm .scf .ps1xml .psd1 .psm1 .ws .wsf .settingcontent-ms .library-ms .xll .appref-ms .cpl .jar .msp .pif` ekle.
7. **İlerleme raporu iki kilit** (`DownloadEngine.cs:637/654`): `GetProgress()` ve `GetMap()` tek kilitte birleşsin (ör. `GetProgress(includeMap)`), haritadaki Done toplamı ile `PersistedBytes` aynı ana ait olsun.
8. **MOTW penceresi** (`DownloadEngine.cs:152-154`): Zone.Identifier `.part`'a son taşımadan önce yazılsın (NTFS rename ile taşınır); hata yine yalnız uyarı. Mevcut test geçmeye devam etsin; resume'da `.part` üzerinde eski ADS varsa üzerine yazılması sorun değil.

## Sonraya (uygulayıcıda iş yok; Opus PLAN.md'ye not düşer)
- Kimlik bilgisi (Authorization/cookie) giriş arayüzü yok; `ReenterCredentials` eylemi düğmesiz.
- Mevcut öğenin klasör/URL'si değiştirilemiyor (ChooseOtherFolder/CheckUrl yeni öğe ekler).
- Segment haritası ve sayaçlar kalıcı değil (yalnız aktifken).
- Harita her 250 ms her indirmede ayrılıyor (≤128 giriş); gerekirse seçenekle kapatılabilir.

# Faz 10 — revize 2

Revize 1'in 8 maddesi doğrulandı (build 0 uyarı, 438/438 test). Ekranda doğrulanan: Ayarlar penceresi yerleşimi; kaydet → kapat/aç → değerler korunuyor (klasör, host bütçesi 20, proxy Elle + kullanıcı/parola geri yükleniyor); `settings.json`'da kullanıcı adı/parola düz metin yok (DPAPI blob); varsayılan klasör Add penceresine geliyor; ön izleme "big.bin — 300 MB, Devam ettirilebilir: evet".

## Önemli
9. **Başarılı ön izlemeden sonra "Ekle" çöküyor** — ekranda: "The CancellationTokenSource has been disposed", öğe eklenmiyor. `AddUrlViewModel.cs:243-247`: `finally` CTS'yi dispose ediyor ama `_probeCts` alanı hâlâ ona işaret ediyor; pencere kapanırken `Dispose()` (ve sonraki her URL değişikliğinde `RefreshPreviewAsync`) atılmış CTS'ye `Cancel()` çağırıyor. Düzeltme: `finally`'de `if (_probeCts == cts) { IsProbing = false; _probeCts = null; }` ve sonra `cts.Dispose()`. Ayrıca `Add` sonucu (`Result`) pencere kapanma yolundaki bir istisnadan etkilenmemeli: `Dispose` içindeki `Cancel` `ObjectDisposedException`'a karşı güvenli olsun (ör. try/catch ya da yukarıdaki düzeltmeyle garanti). Aynı deseni Desktop'taki diğer CTS/zamanlayıcı kullanımlarında (ItemDetailsViewModel debounce, MainViewModel) kontrol et.

# Faz 10 — revize 3

Madde 9 doğrulandı (Ekle çalışıyor). Ekranda doğrulanan (yerel Range'li sunucu, bağlantı başı 256 KB/s): kaydırıcı 4→8 → İstenen/Verilen/Aktif 8, 8 segment, hız ~1→1,7 MB/s; 8→3 → İstenen/Verilen 3; duraklat/devam sonrası Aktif 3, 768 KB/s; öğe hız sınırı 1 MB/s → 1,97→1,03 MB/s; küresel sınır (durum çubuğu) → 1,96→1,02 MB/s; segment haritası bekleyen/aktif renkleri; 429 öğesinde Türkçe mesaj + "Daha az bağlantıyla devam et" → bağlantı 4→2 ve yeniden deneme; Mark-of-the-Web (ZoneId=3, sorgusuz HostUrl); dosya kaynakla bayt bayt aynı.

## Küçük (yapılacak)
10. **Hata kutusu görünmüyor.** Ayrıntı paneli sabit ~200 DIP yükseklikte; pencere ekranı kaplasa bile hata kutusu ve eylem düğmesi en altta, epey kaydırmadan görünmüyor. Düzeltme: (a) hata kutusu (mesaj + eylem düğmesi) panelin EN ÜSTÜNE, ad satırının hemen altına; (b) liste ile panel arasına `GridSplitter` (panel yüksekliği kullanıcı tarafından ayarlanabilir; makul `MinHeight`, liste için de `MinHeight`), panel varsayılan yüksekliği pencere yüksekliğiyle orantılı ya da ~260 DIP; (c) ScrollViewer kaydırma adımı normal olsun (fare tekeri bir tıkta birkaç satır kaydırmalı; şu an çok yavaş — iç içe ScrollViewer/`CanContentScroll` kontrol et).
11. **Bağlantı düşürmenin gecikmesi açıklanmıyor.** 8→3'te "Aktif: 8" uzun süre kalıyor (Faz 7 kararı: sürmekte olan istekler kesilmez). Aktif > Verilen iken bağlantı satırına kısa ipucu: "Fazla bağlantılar sürmekte olan parçalar bitince kapanır."

## Faz 13a — revize 1 (2026-12-05) — kapatıldı
inceleyici REVİZE: (1) pipe'ta 64 KiB taşmasında host yanıtsız çöküyordu → IpcProtocolException + son çare catch, değersiz `ok:false`; (2) Ekle penceresinde yalnız host karşılaştırılıyordu → `CaptureOptions.IsSameOrigin` (şema+host+port); nit'ler: cookie 0x20–0x7E, fileName `:<>|?*"` red, start=false'ta tarayıcı dosya adı, host .pdb yayından silindi. Hepsi uygulandı, 613 test.

## Faz 15a — revize 1 (Codex incelemesi, Opus onayıyla)
Kaynak: `docs/briefs/15a-codex-inceleme.md` (ayrıntı ve dosya:satır orada). Kapsam ve dosya sınırları `docs/briefs/15a.md` ile aynı. Motor kararları (bölme, retry, watchdog, eşzamanlılık) değişmez.

1. **Kritik — trace yolu çakışması.** `--trace` yolu hedef dosya, `.part` ya da journal ile aynıysa (tam yol, büyük/küçük harf duyarsız) indirme başlamadan hata ver. Dosya `FileMode.Create` ile kalabilir (aynı trace yoluyla tekrar koşmak serbest), ama çakışma kontrolü motor hedefi belirlendikten sonra, trace dosyası açılmadan önce yapılmalı. Sunucudan belirlenen hedef için de geçerli; gerekirse trace dosyası hedef belirlenince açılır (tembel açma).
2. **Yüksek — trace açıkken zamanlama.** `first_byte` kaydını `Touch`/`MarkBytes` sonrasına al. Hata `close` kaydını `catch when` süzgecinden çıkar; mevcut sınıflandırma/`EndAttempt` sonrasında yaz. Başarı `close`'u da `EndAttempt` sonrası.
3. **Yüksek — gizlilik.** Serbest hata metni (`message`) kayda girmesin. Yerine: hata türü (exception tipi adı), HTTP durumu, `SocketError` kodu, `HttpRequestError` değeri, BoltFetch hata kodu. Test: sunucu ReasonPhrase/gövdede Authorization, Cookie, özel header değeri ve tek başına `?sig=...` yankıladığında bunlar kayıtta yok.
4. **Yüksek — istek sayımı.** `HttpProbe` içindeki her gönderim (ilk probe, re-probe) ve yönlendirme adımları da kayda girsin: `ev: "request"` gibi; alanlar: evre (`probe`/`reprobe`/`segment`), yöntem, aralık, yönlendirme adımı, attempt. Amaç: trace'teki istek sayısı sunucu sayacıyla (`max2`'de ~27) karşılaştırılabilsin. `pre_http` adını `before_response_headers` yap. Başlık öncesi kopma için test ekle (mock sunucu bağlantıyı başlık göndermeden kapatırsa).
5. **Orta — olay sırası.** `concurrency` olayındaki `limit`/`user_limit` değerlerini geçişle aynı kilit altında al (yazım kilit dışında kalsın). `split` kararına, manager kilidi altında artan bir `decision` sıra numarası ekle. Watchdog olayına değerlendirilen denemenin `attempt` ve segmentini eylemden **önce** yakala.
6. **Orta — başlangıç/son olayları.** `download_start`/`download_end` bütün `DownloadAsync`'i kapsasın (probe hatası, hedef hazırlığı, Ctrl+C, son journal/SHA/taşıma hatası dahil; nihai sonuç doğru olsun). Worker özeti ayrı bir `transfer_end` olayı olarak kalabilir.
7. **Orta — yazıcı sağlamlığı.** Eşzamanlı `DisposeAsync` çağrıları aynı tamamlanma görevini beklesin. Kuyruk sınırlı olsun (örn. 64K satır; dolarsa düşür ve say). Disk hatası veya düşürülen olay varsa CLI indirme sonucunu değiştirmeden tek satır uyarı versin (`--quiet`'te de stderr'e). Test: hatalı akış ve eşzamanlı kapanış.
8. **Düşük — kapalıyken iş.** `traceStart` zaman okuması ve yalnız trace'e ait alan yazımları (`_segTry`, `_gotHeaders` vb.) trace null değilken yapılsın; `TryAcquire` taramasındaki ek bilgi yalnız `wantInfo` iken toplansın.
9. **Düşük — `slot_wait`.** Bekleme iptalle bittiğinde de olay yaz (`result: acquired|cancelled`). Aktif deneme yokken `attempt` 0 olsun (önceki `_attemptId` değil).

Bitince: `dotnet build` (0 uyarı) + `dotnet test` özeti; dosyaların satır sonlarını HEAD'deki gibi koru (bazıları CRLF, bazıları LF — Edit aracının dosyayı toptan çevirmediğini `git diff --stat` ile kontrol et).

## Faz 15a — revize 2 (Codex ikinci tur: `docs/briefs/15a-codex-inceleme2.md`)
Uygulanacak:
1. **Hedef yan dosyaları:** çakışma koruması tam eşleşme yerine şunu reddetsin: trace yolu hedefle aynı **ya da** `<hedef>.part` ile başlıyor (büyük/küçük harf duyarsız, tam yol). Böylece journal'ın geçici dosyası (`.part.idm.meta.tmp` vb.) da kapsanır.
2. **Hedef seçilmeden kapanış:** `{"t":` önekine bakarak ezme kaldırılsın. Hedef hiç seçilmediyse dosya `FileMode.CreateNew` ile açılsın; dosya zaten varsa yazılmasın ve CLI uyarısı verilsin. Hedef seçildiyse (koruma geçtiyse) mevcut davranış (`Create`) kalır.
Testler: `.part.idm.meta.tmp` yolu reddediliyor; probe hatasında var olan dosya değişmiyor.

Bilerek alınmayanlar (gerekçe):
- Madde 3 uçtan uca ReasonPhrase testi: serbest metin kaynağı tamamen kaldırıldı; mock sunucu ReasonPhrase desteklemiyor. Birim testi yeterli.
- Madde 5 kalan yarışlar (`SetUserLimit` araya girmesi, watchdog'un yeni attempt'i görmeden okuması): yalnız trace açıkken, teşhis doğruluğunu etkilemeyecek kadar nadir; motor kararını değiştirmez.
- Madde 6 null istek / meşgul `DownloadControl`: argüman hataları, indirme sayılmaz.
- Madde 8 `HttpStatus` yazımı ve `IsSlow` okuması: tek alan erişimi; maliyet eşleştirilmiş koşuyla ölçülecek.
- `HttpProbe.ProbeAsync` imza uyumluluğu: Core yalnız bu çözümdeki projelerce kullanılıyor, hepsi birlikte derleniyor; dış ikili uyumluluk hedefi yok.

## Faz 15b adım 1+2 — revize 1 (Codex incelemesi: `docs/briefs/15b-codex-inceleme.md`)
Uygulayıcı: Sonnet. Dosya sınırları brief'tekiyle aynı (`docs/briefs/15b.md`).

**Yapılacak:**
1. **Sıcak yol (Codex 5):** `ReportReceived` içindeki ilk-bayt zaman damgası/dalı yalnız kuyruk kuralı yapılandırılmışsa (`ConfigureTail` çağrıldı ve `TailMinSplitBytes > 0`) ve manager bölünebilirse çalışsın. Sıralı modda ve kural kapalıyken ek saat okuması olmasın.
2. **Testler (Codex 4):**
   - Stres testine başlangıç bariyeri ekle (`Barrier`/`ManualResetEventSlim`); worker'lar ve örnekleyici aynı anda başlasın.
   - Öldür-devam et testinde iptalden önce en az bir bölmenin gerçekleştiğini doğrula (ör. `StealCount > 0` ya da trace `split` olayı), iptali buna bağla.
   - Uçtan uca kuyruk testinde süre eşiğine ek olarak trace ile en az bir `split` olayında `reason="tail"` olduğunu doğrula. Süre eşiği gevşek kalsın.
3. **Eşit hız tutarlılığı (Codex 1) — birim testi:** `F` hazır verilmeden, gerçek akışa yakın bir senaryo yaz: iki segment aynı hızla ilerliyor; biri biter ve worker'ın ölçülen hızı `F` olur; diğerinin `v`'si ilk bayttan ölçülür. Kuyruk bölmesi **olmamalı**. Başlangıç patlaması (ilk okumada büyük blok) durumunu da kapsasın. Test başarısız olursa `F` ile `v`'yi aynı tanıma getir (ör. ikisi de ilk bayttan, en az 150 ms örnek) ve raporla.

**Alınmayanlar (gerekçe):**
- Codex 2 (hız sınırı bayrağının kilitten önce okunması): yarış penceresinde en fazla bir fazladan bölme olur; doğruluk ve bütünlük etkilenmez. Maliyet/karmaşıklık değmez.
- Codex 3 (public fabrika imzaları): çağıranların hepsi aynı çözümde; önceden derlenmiş dış tüketici yok. Opsiyonel parametre kaynak uyumluluğunu koruyor.

## Faz 15b — revize 2 (Opus, ölçüme dayalı)
Revize 1 sonrası `slow1of3` medyanı yeniden 8,3 sn (`results/slow15b-r1-*`, req=15 → kuyruk bölmesi hiç olmadı). Neden: F'nin worker bileşeni 150 ms asgari ölçüm süresi istiyor; `slow1of3`'te hızlı segmentler ~50–120 ms'de bitiyor → F hep 0.
**Yapılacak:** F (biten segment) için ayrı ve daha kısa asgari: süre ≥ 30 ms **ve** ölçülen bayt (ilk okuma hariç) ≥ 64 KiB. Tanım aynı kalır (ilk bayttan, ilk okuma hariç). v için 150 ms asgari aynen kalır. Revize 1'deki eşit hız/patlama testleri geçmeye devam etmeli; ayrıca "hızlı segment 100 ms'de biter, yavaş kurban 1 MiB altında → kuyruk bölmesi OLUR" testini ekle (bu regresyonu yakalayacak test).

## Faz 15b — revize 3 (Opus, trace'e dayalı)
Revize 2 sonrası da `slow1of3` 8,3 sn (`results/slow15b-r2-*`). Trace (`results/tr15b-20261206-224642/slow1of3-default-1.jsonl`): 221 kararın hiçbiri `tail` değil (207 `below_threshold`). Neden: loopback'te hızlı segmentin ilk bayttan sonuna gövde süresi 30 ms'nin altında (bağlantı kurma hariç); F yine 0.
**Yapılacak:**
1. F (biten segment, `MeasureSegmentSpeed`) için süre asgarisini kaldır: `elapsed` en az 1 ms'ye tabanlanır, yalnız bayt asgarisi (ilk okuma hariç ≥ 64 KiB) kalır. v için 150 ms aynen.
2. Trace: kuyruk kuralı açıkken `none` kararlarında da `ref_bps` (worker referansı ve aktiflerden gelen F) yazılsın; teşhis için.
3. Test: hızlı segment ~10 ms'de biter (ör. 4 MiB) → F bilinir, yavaş kurban `tail` ile bölünür. Mevcut eşit hız/patlama testleri geçmeye devam etmeli.

## Faz 15b — revize 4 (Codex 2. inceleme: `docs/briefs/15b-codex-inceleme2.md`)
Revize 3 ölçümü: `slow1of3` 0,86 sn (default/equal8), eşit hızlı 6 senaryoda trace `tail`=0. Kalan risk: kısa F örneğinde çok okumalı başlangıç patlaması F'yi şişirebilir (Codex 1).
**Yapılacak:**
1. F (biten segment) asgari bayt: ilk okuma hariç **≥ 256 KiB** (64 KiB yerine). 1 ms taban kalır. v değişmez.
2. Deterministik regresyon testi (Codex 2): iki eşit hızlı segment, ortak başlangıç patlaması iki okumaya yayılır; kısa segment gerçekten **tamamlanır** (`Complete`) ve worker referansı `MeasureSegmentSpeed`'den alınır; uzun segmentte `tail` **oluşmaz**. 10 ms gerçek hızlı akış testi (4 MiB) geçmeye devam etmeli.
**Alınmayan:** Codex 3 (hız sınırı bayrağının kilit dışında okunması) — revize 1'deki gerekçe geçerli: en fazla birkaç fazladan bölme, doğruluk etkilenmez.

## Faz 15b — revize 5 (Opus, trace'e dayalı)
Revize 4 sonrası `slow1of3` iki kipli: ~0,9 sn ya da ~2,35 sn (medyan 2,34; `results/final15b-*`, iz `results/tr15b-r4-*/slow1of3-equal8-1.jsonl`). İzde kuyruk bölmeleri 274–277 ms'de 1 MiB → 250 KiB'a iniyor, sonra her kararda `ref_bps` ≈ 135 KB/s (yalnız yavaş kurbanın v'si) → bölme duruyor.
Neden: worker küçük bir kuyruk parçasını bitirince `MeasureSegmentSpeed` 256 KiB şartını karşılamıyor, 0 dönüyor ve `NoteFinishedSegmentSpeed` önceki **geçerli** referansı 0 ile eziyor.
**Yapılacak:** `NoteFinishedSegmentSpeed` (ya da çağıran) ölçüm 0/bilinmiyorsa önceki referansı ve zaman damgasını korusun; yalnız geçerli ölçüm üzerine yazsın (5 sn tazelik aynı). Test: worker önce büyük hızlı segment (geçerli F), sonra 256 KiB altı küçük parça bitirir → referans korunur ve yavaş kurban `tail` ile bölünmeye devam eder.

**Opus doğrulaması (ölçümde):** eşit hızlı senaryolarda (`lat150`, `signed`, `fast32`, `max2`, `max5reject`, `perconn2m`) trace açık koşuda `reason=tail` sayısı 0 olmalı.
- **Kapanış (Opus):** revize 5 sonrası `slow1of3` 0,87/0,90 sn; eşit hızlı senaryolarda `tail`=0 (`results/tr15b-r5-*`); onaylandı.

## Faz 15c — revize 1 (Opus, trace'e dayalı)
Ölçüm `results/m15c-*` (eşleştirilmiş, 5 tur): `max2` 848 → 541 ms (default), 855 → 544 (equal8); istek medyanı 27 (değişmedi). Hedef ≤ 400 ms, ≤ 12 istek tutmadı. `max5reject/equal8` 248 → 432 ms (q3 1091). `drop2m` farkı trace ile gürültü çıktı (eşzamanlılık olayı yok, 204–341 ms).
Trace `results/tr15c-*`:
- `max2`: sınır yalnız bir kez 8 → 4 iniyor; sonra her sinyal `signal_no_change` (yarıya düşürme cooldown'ı). 2'ye hiç inmiyor. Segment isteği 33–38, bölme 16–18.
- `max5reject`: 8 → 4 (sunucu 5'e izin veriyor) → bir bağlantı boşa.

**Yapılacak:**
1. **Kapasiteye göre düşürme (yalnız başlık öncesi kapanma sinyali için):** sinyal anında bu indirmede yanıt başlıklarını almış ve hâlâ akan (başarılı) bağlantı sayısı = gözlenen sunucu kapasitesi `k`. Sınırı yarıya bölmek yerine `max(1, k)` değerine indir (yalnız aşağı; mevcut sınırdan büyükse dokunma). Cooldown bu yol için engel olmamalı; ama aynı `k` ile tekrar sinyal gelirse değişiklik yok. 429 ve watchdog-stall sinyalleri mevcut yarıya düşürme + cooldown davranışında kalır.
   - `k` sayımı için akan bağlantıyı (headers alındı, deneme sürüyor) izleyen hafif bir sayaç ekle (WorkerActivity / session düzeyinde); trace açık/kapalı fark etmeksizin çalışmalı ve kilitsiz/ucuz olmalı.
   - Trace: `concurrency` olayına `reason: capacity` ve `observed` (k) ekle.
2. **İstek sayısı:** sınır düştükten sonra henüz başlamamış (hiç bayt alınmamış, worker'a atanmamış) bitişik segmentler varsa, yeni sınıra göre birleştir ya da sınır düşükken boştaki worker'ın yeni bölme yapmasını, sırada bekleyen başlanmamış segment varken engelle — hangisi daha güvenli/az değişiklikse. Amaç: `max2`'de istek ≤ 12. Journal/snapshot tutarlılığını koru (başlanmamış segmentlerin aralığı değişirse kalıcı durum ile uyum). Bu madde riskliyse gerekçesiyle sadece 1. maddeyi yap ve sınırlamayı yaz.
3. Testler: `max2` benzeri mock (2 bağlantı izin, fazlası başlık öncesi kapatılır) → sınır 2'ye iner (yarıya bölme ile 4'te kalmaz); 5 izinli mock → sınır 5'te kalır (4'e inmez); tekil reset → düşüş yok; 429 testleri değişmeden geçer; birleştirme yapıldıysa SHA ve journal-devam testi.

Kabul (Opus ölçecek): `max2` ≤ 400 ms ve istek ≤ 12 (default, equal8); `max5reject`, `drop2m`, `gofile5`, `slow1of3` gerilemez.

# REVIEW — Faz 16a (revize 1)

Kaynak: Codex incelemesi (`docs/briefs/16a-codex-inceleme.md`) + Opus.

1. **Explorer tam yolu:** `explorer.exe` yerine `Path.Combine(Environment.GetFolderPath(SpecialFolder.Windows), "explorer.exe")`. Yol `Path.IsPathFullyQualified` değilse açma (uyarı göster).
2. **Süre/hız doğruluğu:** `FinishedAt - AddedAt` kuyruk/duraklatma süresini katıyor. `MainViewModel` bu oturumda gözlenen `Running` aralıklarını öğe başına toplasın (bellek içi; kalıcılık yok, `Core/Queue` dokunulmaz). Süre = etkin aktarım süresi; hız = gözlenen ilk `Running` başlangıcındaki bayt sayısından sonra indirilen bayt / etkin süre. Öğe bu oturumda hiç `Running` gözlenmediyse ya da süre < 0,5 sn ise ilgili satırlar gizli. Testleri buna göre güncelle.
3. **Kuyruk sınırı:** `CompletionViewModel` en fazla 50 kayıt tutar; taşınca en eskisi düşer (sayaç yine doğru). Test ekle.
4. **Pencere boyutu:** yol uzunsa pencere çalışma alanını aşmasın: `MaxHeight` = çalışma alanı yüksekliğinin yarısı ya da yol satırını en çok 3 satırla sınırla (`MaxHeight`/`TextTrimming`, tam yol ToolTip'te kalır). Çoklu monitör: birincil monitör kabul (IDM de böyle); kontrol listesinde kalsın.

Alınmayanlar (gerekçe): (a) Tıklamada `File.Exists` UI'ı ağ yolunda dondurabilir — yalnız kullanıcı tıklamasında çalışır, kısa bekleme kabul. (b) Bildirim durumu sorgusu başarısızsa pencere açılıyor — açık kalması (fail-open) bilinçli; ayarla kapatılabilir.

Sonuç: revize 1 uygulandı, onaylandı (2026-12-07).

# REVIEW — Faz 16b (revize 1)

Kaynak: Opus incelemesi. Tam test 729/729 geçti (sandbox dışı).

1. **Dosya adı önceliği (`HttpProbe.cs:178`):** Kategori açıkken `Resolve` argümanları ters çevrilmiş (yönlendirme sonrası URL'nin adı önce). Bu, adı ilgisiz bir ayara bağlıyor ve S3/CDN'e yönlenen bağlantılarda (`.../download/app.zip` → `.../a1b2c3?X-Amz-...`) uzantısız anlamsız ad üretir. Düzeltme: ters çevirme kaldırılsın; `FilenameSanitizer.Resolve` herkes için şu kuralı uygulasın: `Content-Disposition` > özgün URL adı; **ama özgün adın uzantısı yoksa ve son URL adının uzantısı varsa** son URL adı. Böylece CLI ve masaüstü aynı ad kuralını kullanır. Mevcut testler bozulmamalı; iki yönlü test ekle (özgün uzantılı + son uzantısız → özgün; özgün uzantısız `download` + son `file.zip` → `file.zip`).

Sonuç: revize 1 Opus tarafından uygulandı (Codex ilerlemedi), onaylandı (2026-12-07).

## Faz 19 Bölüm 1 — Opus incelemesi (kapandı)
1. `QueueCompletionMonitor`: çevrimde aktiften Paused'a geçen öğe varsa `QueueCompleted` yükseltilmez (durdurma saatinde "bitince kapat" tetiklenmesin). Codex Bölüm 2'de düzeltti + test. Ek Opus düzeltmesi: `WindowsPowerActions` hataları yakalanıp kullanıcıya bildirilir, `async void Shutdown` kaldırıldı.


## Faz 21b-2 — revize 1 (kapandı) (Codex incelemesi `docs/briefs/21b2-codex-inceleme.md` + Opus kararı)
Alınanlar:
1. **Silmede sahiplik (C1):** `.hlsparts` altında yalnız indiricinin kendi ürettiği adlar silinir (durum dosyasındaki segment sayısına göre `00001.seg`…, init/assembly adları); joker `*.seg` yok. Dizin yalnız boşsa silinir. Test: yabancı `backup.seg` korunur.
2. **Hedef sahipliği (C2):** `.hls.json`'a sahip öğe kimliği (`OwnerId`) yazılır. Başka öğe (farklı Id) mevcut durum dosyasını benimsemez → `ad (1)`. Devamda (kayıtlı `FinalPath`) durum dosyası başka sahipliyse ya da playlist özeti tutmuyorsa üzerine yazılmaz → hata (`DiskWriteFailed` değil, anlaşılır bir kod/mesaj) ya da yeni ad; hedef kilidi altında. Test: iptal edilen A + aynı URL'li B senaryosu.
3. **Silme ↔ devam yarışı (C3):** `RemoveWithResultAsync` ilk kilitte öğeyi "siliniyor" olarak işaretlesin; `Resume/Retry/ScheduleLocked/zamanlayıcı` bu öğeyi başlatmasın (18a'daki `ChangingUrl` deseni gibi). Bu yarış HLS'ye özgü değilse de düzelt + test.
5. **Yayımlama sırasında kesinti (C5):** açılışta/devamda: hedef dosya var ve `.hls.json` tamamlanmış birleştirmeyi gösteriyorsa → Completed say (ya da durum dosyası yoksa ve hedef boyutu tahminle uyumluysa tamamlandı kabul etme — en güvenlisi: birleştirmeden önce durum dosyasına `Assembling` + beklenen boyut yaz; açılışta hedef bu boyuttaysa Completed, `.part` varsa birleştirmeyi yeniden yap). Test: birleştirme sonrası kuyruk yazımı olmadan "çökme" benzetimi.
6. **`.hls.json`'da imzalı URL (C6, kısmi):** durum dosyası playlist/varyant URL'sini düz yazmaz; eşleme için SHA-256 özeti saklar. (`queue.json`'daki URL genel politika — bu adımda değişmez.)
7. **İçerik türüyle HLS (C7):** (a) `DownloadPreview`/probe sonucuna `ContentType` ekle (Engine'de yalnız salt okunur alan doldurma; motor davranışı değişmez). Ekle penceresi `.m3u8` olmayan ama mpegurl içerik türlü adreste HLS ön izlemesine geçer. (b) Uzantıdan gelen ipucu: `CaptureOptions.Media` (`"hls"`) — `IpcProtocol` + `NativeCaptureMetadata` (`src/BoltFetch.NativeHost`, `src/BoltFetch.Core/Ipc`, `NativeMessaging`) + `extension/background.js` `sendDownload`'a `media` alanı (yalnız popup'taki medya listesinden gönderimde) → `AddAndStart`/Ekle penceresi `Media = Hls`. Doğrulama: yalnız `"hls"` kabul, başka değer red. Testler: uzantısız master listeyle ön izleme + varyant + ekleme; IPC alanı gidiş-dönüş + red.
8. **Bağlantı bütçesi (C8):** HLS çalışırken zamanlayıcı onun payını düşürüp başka öğeye vermesin (HLS payı çalışma boyunca sabit) — ya da HLS indiriciye çalışırken paralellik/hız değişimini ileten küçük bir denetim nesnesi ekle. Hangisi daha az riskliyse; öğe hız sınırının çalışırken HLS'ye ulaşması tercih edilir. Test: host bütçesi aşılmaz.
9. **HTTP hata testleri (C9):** `MockHlsServer`'a segment/playlist için durum kodu seçeneği; 401/403/404 ve tükenen 429 → `Failed`, `HttpStatus`, `ErrorCatalog` eylemi.

Alınmayan:
4. `OutputSelected` bildirim/kalıcılık sırası — motorun mevcut `OnTargetSelected` deseniyle aynı; tutarlılık için değiştirilmedi.

## Faz 21d Bölüm 1 — kapandı (1: YtDlpCliTests eklendi, komut zaten URL doğrulaması + CommandSupport ile istisna yakalıyor; 2: işçi kuralı brieflerde)
1. **CLI `ytdlp` çöküyor (kullanıcı ekranında Windows "Uygulama Hatası" penceresi, 2026-12-08 11:37):** `boltfetch ytdlp file:///C:/sample.mp4` işlenmeyen istisnayla düştü (0xe0434352). Desteklenmeyen/geçersiz URL (file://, göreli, http/https dışı, `-` ile başlayan) ve yt-dlp bulunamadığında anlamlı Türkçe hata + mevcut düzende çıkış kodu (argüman hatası 2 / araç yok ayrı kod); en üstte beklenmeyen istisnalar da yakalanıp kısa mesaj + çıkış kodu. Test: bu girdilerle komut çağrısı istisna fırlatmaz, doğru çıkış kodu döner.
2. **İşçi kuralı (tüm sonraki adımlar):** elle süreç denemesi yapılmaz; doğrulama testlerle. Zorunluysa yalnız istisnayı yakalayan yoldan ve kullanıcı ekranına pencere açmayacak biçimde.

## Faz 21c Bölüm 2 — revize 1 (kapandı) (Codex incelemesi `docs/briefs/21c2-codex-inceleme.md`; Opus: hepsi alındı)
1. Geçici mux çıktısı (`ad.part.mp4`) öğeye ait çalışma alanına (parça dizini içine) taşınsın; başka indirmenin olası hedefi olan yollar silinmesin. Ad çakışması testi.
2. DASH: hedef seçimi, devralma ve silme aynı sahiplik kuralını kullansın (sahipsiz CLI checkpoint'i kuyruk öğesi benimsemez → `ad (1)`; silme de benimsemediği checkpoint'e dokunmaz). Test.
3. DASH aynı `OwnerId` + değişmiş MPD sıfırlaması kesintiye dayanıklı olsun (önce sahiplik kaydını koruyan yeni checkpoint yazılır, sonra eski parçalar silinir). Kesinti noktası testi.
4. HLS ayrı ses: ses checkpoint'i de `OwnerId` ile doğrulansın (yabancıysa üzerine yazılmaz); yayımlanmış çıktı kurtarılırken ses artıkları da sahiplik denetimiyle silinsin. Test.
5. ffmpeg yolu: `FfmpegLocator` yalnız tam yol (`Path.IsPathFullyQualified`) ve var olan dosya kabul etsin; diskten yüklenen ayar da Validate kuralına tabi (geçersizse yok sayılır). Ayardaki elle seçilmiş exe için `-version` çıktısı "ffmpeg version" ile başlamıyorsa kullanılmasın (bu denetim runner üzerinden; testte sahte).
6. IPC: `media` için bilinmeyen metin ve sayısal değerle çerçeve okuma (protokol düzeyi) red testleri.

## Faz 21d Bölüm 2 — revize 1 (kapandı) (Codex incelemesi `docs/briefs/21d2-codex-inceleme.md`)
Alınanlar:
2. Hazırlık dizini (`.boltfetch-<id>`) yt-dlp başlatılmadan ÖNCE ve taşıma öncesi yeniden: reparse point (junction/symlink) değil, gerçek dizin ve hedef kök altında olmalı; değilse `DiskWriteFailed` benzeri hata, hiçbir şey yazılmaz/taşınmaz. Test (junction oluşturulabiliyorsa; yoksa `FileAttributes.ReparsePoint` denetimini birim düzeyde sına).
3. Hazırlık temizliği yalnız bilinen çıktı/ara dosyalar: `media.<ext>`, `media.f<id>.<ext>`, `.part`, `.ytdl`, `.temp`, `-Frag*` vb. yt-dlp adları — açık desen listesi; `media.notlar.txt` gibi yabancı dosya korunur. Test.
4. Taşıma ↔ `Completed` kaydı arası çökme: taşımadan ÖNCE öğeye hedef yolu (`FinalPath`) + "taşınıyor" işaretini kalıcı yaz; devamda hazırlıkta çıktı yoksa ve hedef dosya var + işaret varsa → Completed (yeniden indirme yok). Başlatılmış öğe ile kapat/aç testi + bu kesinti testi.
5. IPC: `media: "youtube"` yalnız `MediaDetector.IsYouTubeUrl(url)` ise kabul; değilse protokol düzeyinde red. Test.
Alınmayan:
1. Tamamlanmış öğe silmede `FinalPath` güveni — normal dosya indirmeleriyle aynı güven modeli (queue.json kullanıcının kendi dosyası); değiştirilmedi.

## Faz 27b — REVISE 1 (Codex inceledi, Opus ayıkladı, 2026-12-14)
Tam inceleme: `docs/briefs/faz27-codex-review.txt`.

1. **P1 — `DiscardFiles` meta silinemezse `.part`'a dokunmasın.** `.meta` silinemiyorsa (paylaşım ihlali vb.) `.part` silinmez/yeniden oluşturulmaz,
   hata yayılır (öğe hata + mevcut ikili korunur). Önce meta geçersiz kılınır, ancak başarılıysa `.part`. Test: meta açık tutulurken baştan başlatma → `.part` aynen.
2. **P2 — Hızlandırılmış geri kazanım ancak başarıdan sonra.** `TryRecover(serverPacing)` Retry-After aralığını yalnız son 429'dan sonra en az bir
   istek başarıyla gövde akıtmaya başladıysa kullansın; aksi halde normal `RateLimitRecoveryInterval`. Böylece kalıcı 429'da solo streak ilerler ve
   `MaxRateLimitRetries` sonunda `RateLimited` olur. Sahte saatle "monitör önce çalışır" sıralaması testi.
3. **P2 — Probe'da HEAD başarılı + GET 429/503 → HEAD sonucuna DÜŞME.** Bugün `ProbeAsync` GET hatasında `headResult`'u döndürüyor; HEAD'de
   Accept-Ranges yoksa bu Range'siz sonuç devamda "Range kaybı" sayılıp `.part`'ı silebilir. GET 429/503 ise throttle hatası olarak yeniden deneme
   yoluna gitsin (Retry-After'a uyarak); tekrar denemede mümkünse yalnız GET adımı yinelensin. Kapı her gerçek HTTP gönderimini (HEAD ve GET) saysın.
   Re-probe için de aynı. Test: HEAD 200 (Accept-Ranges yok) + GET önce 429 sonra 206 → devam journal ofsetinden, `.part` silinmez.
4. **P2 — `Retry-After: 0` / eksik.** 429 işlenirken (bilet bırakılmadan önce) kapıya pozitif bir asgari kapanma (`RateLimitBaseDelay`) yazılsın;
   bekleme ve aralık aynı 429 için tek yerde hesaplansın.
5. **P2 — `RestartFromScratch` hedef yolu henüz yokken.** Baştan başlatma niyeti ayrı bir (kalıcı olmayabilir) alanla taşınsın ve `BuildRequest`
   `FinalPath` olmasa da `ResumeMode.Never` versin; silme yalnız hata veren hedef/journal sahipliği kilit altında doğrulanınca.
6. **P3 — Bilet ilk pozitif gövde okumasında bırakılsın** (başlıkta değil); boş yanıt/hata/iptal mevcut `finally` ile.
7. **P3 — Araç ipucu nedeni.** "Sunucu kaldığı yerden devamı desteklemiyor" yalnız Range kaybıyla baştan başlandıysa; kullanıcının "Baştan indir"
   eylemi için yalnız "Baştan indiriliyor". (Ayrı bayrak/neden alanı.)

Alınmayanlar (gerekçe):
- Codex 6 (re-probe bütçesi, süresi dolan URL + 429 birlikte): nadir birleşim, rc4 davranışından kötü değil; sonraki faza not.
- Codex 8 (bağlantı kurma için deneme başına 10 sn): en kötü ~67 sn, ama artık deneme/bekleme durum yazısı görünüyor; handler ortak
  `ConnectTimeout`'una dokunmak HTTP/2/havuz riskli. Sonraki faza not.
- Kapı varsayılan açık kalır (`RetryAfterGate=true`): sunucu açıkça Retry-After veriyorsa uymak doğru; eşzamanlılık sınırlı sunucularda
  yavaşlama kabul edildi. 3 eski Faz 17b testi `false` ile kalır.

## Faz 27b — REVISE 2 (Codex son kontrol: `docs/briefs/faz27-codex-review2.txt`)
1. **P1 — Baştan başlatma hedefi kesin olsun.** `PrepareResume` `ResumeNotSafe` (ve hedef seçildikten sonraki diğer hatalar) fırlattığında hata
   veren hedef yolu istisnayla taşınsın (ör. `BoltFetchException.TargetPath`); yönetici öğe `Failed` olurken `FinalPath`'i bununla doldursun.
   `RestartFromScratch` / `ForceRestart` yalnız `FinalPath` doluyken `ResumeMode.Never` versin ve silme o yolla sınırlı kalsın; `FinalPath` yoksa
   normal `Retry` gibi davransın (hiçbir şey silinmez).
2. **P1 — `ForceRestart` adres değişince düşsün.** ChangeUrl/Replace (ve URL'yi değiştiren her yol) bayrağı ve `RestartReason`'ı temizlesin. Test.
3. **P2 — `DiscardCorruptJournal` da katı silme kullansın** (`.meta` silinemiyorsa `.part`'a dokunma, hata).
4. **P2 — Kalıcı 429 döngüsü.** Son 429'dan sonra akış başlamadıysa geri kazanım aralığı `max(RateLimitRecoveryInterval, son Retry-After)` olsun;
   hızlandırılmış geri kazanım "gövde başladı" için ilk pozitif okuma (başlık değil) şartı. Test: sürekli `429 Retry-After: 45` (sahte saat) →
   sonunda `RateLimited`.
Alınmayanlar: yönlendirme zincirinin tek biletle iki gönderim yapması ve kapı beklemesinin son probe denemesinin süresini yemesi (Codex P2 5-6):
nadir birleşimler; sonraki faza not.

Kapandı: Faz 27 (2026-12-14).

## Faz 28 — REVİZE 1 (Codex incelemesi: docs/briefs/faz28-codex-review.txt)
Hepsi uygulanacak:
1. P1 Geçmiş boş açılıyor: `MainWindow.xaml:512` HistoryHost'taki yerel `Visibility="Collapsed"` DataTrigger'ı eziyor; varsayılanı Style Setter'a taşı. Görünüm geçişini test et (en azından VM/XAML düzeyinde).
2. P1 Tek onay penceresi çalışmıyor: `App.xaml.cs` Pump `_pumping` iken yeni yakalama kuyrukta bekliyor, SingleDialogSlot'a ulaşmıyor. Yeni yakalama geldiğinde (açık onay varsa) eski onay UI iş parçacığında iptal edilmeli, yeni onay eski ShowDialog döndükten sonra açılmalı. Kuyruktaki sıra/sayaç (_outstanding) bozulmasın; birden çok yakalama art arda gelirse yalnız sonuncusu kalır, aradakiler iptal sayılır. Bu akışı App/Pump düzeyinde test edilebilir bir parçaya ayırıp test et.
3. P1 Öğrenilen sınırla başlayan devamda TryRecoverLimit sınırı artırınca yeni worker açılmıyor (EnsureWorkers çağrılmıyor); sınır artınca worker sayısı da artmalı. HostMemory'ye yalnız fiilen çalışan değil, kapı sınırı yazılıyorsa bunu da düzelt.
4. P1 Hatırlanan Retry-After probe deneme süresini yiyor: probe denemesinin zaman aşımı kapı beklemesi bittikten sonra başlamalı (ya da kapı beklemesi probe döngüsünden önce ayrı beklenmeli, durum notu "Sunucu meşgul, N sn" ile).
5. P2 HostMemory kaydı: ilk probe ve re-probe 429'ları da HostMemory'ye yazılsın; anahtar 429'u veren yanıtın gerçek (yönlendirme sonrası) host'u olsun.
6. P2 WaitStatus yarışı: Report*/NoteBytes kontrol+yayınlama tek kilit altında; bayt gelmişse eski not yeniden yazılmasın. 429 anında başka gövde açık olduğu için atlanan "Sunucu meşgul" notu, akış bitip worker'lar kapıda beklerken gösterilsin.
7. P2 Göster/Faz 25: aranan kayıt Geçmiş'te ise aramayı temizleyip Geçmiş'e geç; arşivsizse İndirmeler'e geç. Restore'da yalnız `State == Completed` arşivli olsun (`Archived:true` taşıyan Paused/Failed ana listeye dönsün).
8. P2 ConnectTimeout testi: indirme başladıktan sonra uç düşsün; hata kodu AllStalled (ya da kullanıcıya aynı mesajı veren kod) ve süre sınırı doğrulansın. Segment bağlantı zaman aşımı yolunda AllStalled yerine RetriesExhausted çıkıyorsa düzelt (kullanıcı mesajı "Sunucu yanıt vermeyi kesti… korundu" olmalı).
Ayrıca: `transfer_start.connections` etkin (öğrenilmiş) sınırı yazsın.

## Faz 28 — REVİZE 2 (Codex: docs/briefs/faz28-codex-review2.txt)
1–7. maddeler onaylandı (1 ve 7 tam). Kalan:
1. P1 HEAD→Range GET geçişinde ikinci istek aynı deneme token'ıyla kapıya giriyor; Retry-After yine probe bütçesini yiyor. Kapı beklemesi her probe isteğinden önce zaman aşımının dışında olsun (HEAD→GET yolu için test).
2. P1 Çok worker durmuşken ilk tükenen worker RetriesExhausted veriyor: AllStalled kararı başlık almış ama bayt akmayan yanıtları "akıyor" saymasın (NoRecentProgress yeterli ölçüt olsun ya da akış sayacı bayt zamanına göre). Çok worker'lı test + ConnectTimeout dalına gerçekten girildiğini doğrulayan test.
3. P2 HostMemory: bir oturumun geri kazanımı (sınır artışı) başka oturumun daha yeni 429 kaydını ezmesin. Artış yalnız kayıt o oturumun son gördüğü 429'dan bu yana değişmediyse yazılsın (sürüm/zaman damgası); azaltma her zaman yazılır.
4. P2 "Sunucu meşgul" yayını: ClosedRemaining kilit altında okunup yayınlansın; süresi dolmuşsa yayınlanmasın.
5. P2 App.Pump düzeyinde test: açık onay sırasında art arda yakalamalar, _outstanding, yeni modalın açılış sırası (Pump mantığını test edilebilir parçaya ayır).

## Faz 28 — REVİZE 3 (Codex: docs/briefs/faz28-codex-review3.txt)
1. P1 Probe: HEAD'in CancelAfter zamanlayıcısı GET'in kapı beklemesinde çalışmaya devam ediyor. Her istekte kapı beklemesinden ÖNCE zamanlayıcıyı durdur (CancelAfter(Infinite)), beklemeden sonra yeniden kur. Gerçek zamanlayıcıyla (kısa bütçe < kapı süresi) HEAD→GET testi.
2. P1 AllStalled: hız sınırı (bucket) beklemesindeki worker'lar varken sağlıklı aktarım AllStalled ile iptal edilebiliyor (REVİZE 2'nin getirdiği gerileme). Karar watchdog'la aynı ölçütü kullansın: hız kovasında bekleyen/kısılan worker'lar "duruk" sayılmaz. MaxBytesPerSecond'lu, StallTimeout'tan uzun kova beklemeli test: AllStalled olmamalı.
3. P2 HostMemory sürümü: küresel artan sayaç kullan (TTL silip yeniden yaratınca 1'e dönmesin); oturumun sürümü kullandığı sınırı okuduğu anın sürümü olsun, RunAsync'te sonradan alınan daha yeni sürümle eski sınırla geri kazanım yazılmasın.
4. P2 Doğrudan 429 yolundaki ReportServerBusy(wait) de kapının o anki kalan süresini kilit altında kullansın (ReportServerBusyIfClosed gibi).
5. P2 Çoklu worker AllStalled testi: aynı anda başlık almış birden çok durmuş gövde (HTTP/1.1 çoklu bağlantı) + ConnectTimeout dalına girildiğini ayırt eden sayaç (yalnız connect-timeout iptallerini say).
Bundan sonra yalnız P1 için yeni tur yapılacak.

Kapandı: Faz 28

## Faz 29 — REVİZE 1 (Codex: docs/briefs/faz29-codex-review.txt)
1. P1 Geçici klasör süpürme kullanıcı klasörlerini silebilir: yalnız tam olarak `PDM.migrating-<32 hex GUID "N">` deseni silinsin (ya da süpürme tamamen kaldırılsın); bir saat eşiği etkin kopyayı da silebiliyor → kilit/işaret dosyası ile etkin olanı ayırt et ya da eşiği kaldır.
2. P2 Sembolik bağlantı olan dosyalar (queue.json/settings.json) sessizce atlanmasın: hedef içeriği kopyalansın; okunamıyorsa geçiş başarısız sayılsın (PDM yayımlanmasın).
3. P2 Eski BoltFetch açıkken geçiş: eski tek-kopya mutex'i (`Local\BoltFetch.Desktop.{SID}`) / pipe'ı tutuluyorsa geçiş yapılmasın; kullanıcıya "Eski sürüm (BoltFetch) açık; tepsiden Çık deyip PDM'i yeniden açın" mesajı ve çıkış. Ayrıca PDM açıkken eski sürüm aynı anda çalışmasın (eski mutex de denetlensin).
4. P2 Köprü geçişi: eski anahtarlar silinmeden önce Register() her zaman çağrılsın (idempotent) ve host exe'nin varlığı doğrulansın; yazma başarısızsa eski anahtarlar kalsın.
5. P2 Unregister (tarayıcı kaydını kaldır) eski `com.boltfetch.host` anahtarlarını da silsin; kullanıcı kaldırdıysa sonraki açılış yeniden oluşturmasın.
Her madde için test.

Kapandı: Faz 29
