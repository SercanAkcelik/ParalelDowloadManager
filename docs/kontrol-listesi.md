# Elle kontrol listesi (Faz 12c)

Otomatik ya da ekran denetimiyle doğrulanamayan maddeler. Her maddeyi deneyip [x] işaretleyin; sorun varsa altına not düşün.

- [ ] **Gerçek %150 ve %175 ölçek** (Ayarlar > Ekran > Ölçek; oturumu kapatıp açmak gerekebilir): ana pencere, URL ekle, ayarlar ve ayrıntı paneli kırpılmadan ve bulanıklaşmadan görünür; tepsi ve pencere simgesi keskin.
  - Nasıl: Sistem ölçeğini %150'ye, sonra %175'e alın (gerekirse oturumu kapatıp açın); her birinde ana pencereyi, URL ekle penceresini, ayarları ve ayrıntı panelini açıp bakın.
  - Beklenen: Hiçbir pencere ya da panel kırpılmaz veya bulanıklaşmaz; tepsi ve pencere simgesi keskin görünür.

- [ ] **Tepsi simgesi**: Uygulama açıkken simge tepside (Windows 11'de gerekirse ^ taşma alanında) görünür ve keskindir.
  - Nasıl: Pencereyi küçültün; tepsi simgesine sol tıklayın.
  - Beklenen: Küçültünce pencere görev çubuğundan kaybolur; simgeye tıklayınca geri gelir.

- [ ] **Gerçek fareyle sürükle-bırak**: Explorer'dan `.url` dosyası, tarayıcıdan bağlantı ve seçili metin ana pencereye sürüklenir.
  - Nasıl: Her biri için gerçek fare ile sürükleyip bırakın; geçersiz içerik (ör. URL olmayan metin) için de deneyin.
  - Beklenen: Geçerli içerikte URL ekle penceresi dolu açılır; geçersiz içerikte hiçbir şey olmaz.

- [ ] **Tepsi balonu**: İndirme bitince balon ya da toast görünür; tıklayınca ilgili işlem yapılır.
  - Nasıl: Küçük bir dosya indirin, bitmesini bekleyin; balona tıklayın, ardından aynı bildirimi Bildirim Merkezi'nden tıklayın.
  - Beklenen: Balon görünür; her iki tıklamada da ilgili işlem gerçekleşir (hangi işlem olduğunu not edin).

- [ ] **Tepsi menüsü**: Sağ tık menüsü açılır; dışarı tıklayınca kapanır.
  - Nasıl: Tepsi simgesine sağ tıklayın; ardından pencerenin ve masaüstünün boş bir yerine tıklayın.
  - Beklenen: Menü açılır ve dışarı tıklanınca kapanır.

- [ ] **Explorer yeniden başlatma**: Tepsi simgesi geri gelir.
  - Nasıl: Uygulama açık ve tepsideyken Görev Yöneticisi > Windows Gezgini > Yeniden başlat.
  - Beklenen: Birkaç saniye içinde tepsi simgesi geri gelir.

- [ ] **Windows ile başlat**: Ayar açılır, oturum kapatılıp açılınca uygulama tepside gizli başlar; ayar kapatılınca Run değeri silinir.
  - Nasıl: Ayarlardan "Windows ile başlat"ı açın, oturumu kapatıp açın; sonra ayarı kapatıp `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` altındaki `BoltFetch` değerine bakın.
  - Beklenen: Oturum açılınca pencere görünmez, simge tepsidedir; ayar kapatıldıktan sonra `BoltFetch` değeri yoktur.

- [ ] **Pano izleme (açıkken)**: Tarayıcıda bir indirme URL'si kopyalanınca bildirim ya da öneri çıkar.
  - Nasıl: Ayarlardan pano izlemeyi açın; tarayıcıda büyük bir dosyanın bağlantısını kopyalayın.
  - Beklenen: Bildirim ya da URL ekle önerisi görünür.

- [ ] **Kaldırma sonrası temizlik**: Run değeri ve veri klasörü yok.
  - Nasıl: Uygulamayı kapatın; README'deki "Kaldırma" adımlarını uygulayın; ardından Run değerine ve `%LOCALAPPDATA%\BoltFetch` klasörüne bakın.
  - Beklenen: `BoltFetch` Run değeri ve `%LOCALAPPDATA%\BoltFetch` klasörü bulunmaz.

## Faz 13 — tarayıcı

- [ ] **Paketlenmemiş yükleme ve kimlik (Chrome ve Edge)**: Uzantı yüklenir, kimlik `ifbafkhbhlfifffhpiihnnfaocgadlfc` görünür.
  - Nasıl: `BoltFetch.exe --register-browser` çalıştırın; `chrome://extensions` ve `edge://extensions` > Geliştirici modu > Paketlenmemiş öğe yükle > `extension` klasörü.
  - Beklenen: Her iki tarayıcıda hatasız yüklenir ve kimlik eşleşir.

- [ ] **Bağlam menüsü (bağlantı, resim, video, ses)**: "BoltFetch ile indir" dört türde de çıkar ve URL ile dolu BoltFetch Ekle penceresini açar.
  - Nasıl: Bir bağlantıya, resme, video ve ses öğesine sağ tıklayın; seçin. blob: bir video üzerinde de deneyin.
  - Beklenen: http/https öğelerde Ekle penceresi açılır; blob:/data: öğede simgede "!" rozeti çıkar.

- [ ] **Uygulama kapalıyken bağlam menüsü**: BoltFetch açılır; tarayıcı ya da host kapanınca BoltFetch yaşamaya devam eder (job nesnesi).
  - Nasıl: BoltFetch'i kapatın; menüden bir bağlantı gönderin; Ekle penceresi gelince tarayıcıyı kapatın.
  - Beklenen: BoltFetch (tepside) açık kalır, pencere ve kuyruk bozulmaz.

- [ ] **Otomatik yakalama**: Açıkken listedeki uzantılı, eşiği aşan indirmeler BoltFetch'e geçer; kapalıyken tarayıcı indirir.
  - Nasıl: Açılır pencerede açın; bir `.zip` (>1 MB), küçük bir `.zip` (<1 MB) ve uzantı listesinde olmayan bir dosya indirin; sonra kapatıp tekrar deneyin. Eşiği değiştirip deneyin.
  - Beklenen: Uyan indirme BoltFetch'te görünür ve tarayıcıdaki kayıt silinir; uymayanlar ve kapalıyken tüm indirmeler tarayıcıda sürer.

- [ ] **BoltFetch ulaşılamazken tarayıcı indirmesi**: Kayıt yokken (`--unregister-browser`) ya da BoltFetch kurulu değilken otomatik yakalama açıkken indirme tarayıcıda devam eder.
  - Beklenen: İndirme kısa bir duraklamadan sonra tamamlanır; simgede "!" rozeti çıkar.

- [ ] **Cookie seçeneği**: Açılırken izin istemi gelir; oturum gerektiren bir indirme çalışır; kapatınca izin geri alınır.
  - Nasıl: Açılır pencerede "Cookie'leri aktar"ı açın, izni verin; giriş gerektiren bir sitede dosyaya sağ tık > BoltFetch ile indir.
  - Beklenen: İndirme oturumla başarılı olur; seçenek kapalıyken aynı indirme oturum açılmadığı için başarısız olur.

- [ ] **Ayarlar > Tarayıcı entegrasyonu**: Kaydet/Kaldır düğmeleri çalışır, durum metni güncellenir.
  - Nasıl: Ayarlar'da Kaydet'e, sonra Kaldır'a basın; registry anahtarlarına bakın.
  - Beklenen: Durum metni "kayıtlı"/"kayıtlı değil" olarak değişir. Chrome ve Edge'in HKCU anahtarları ve ortak manifesti eklenip silinir. Firefox kaydı da eklenip silinir (Faz 20).

- [ ] **Ekle penceresinde köken değişimi (isteğe bağlı)**: Cookie'li gelen istekte URL başka bir kökene değiştirilince cookie gitmez.
  - Nasıl: "Sormadan başlat" kapalı, cookie açık; menüden gönderin, Ekle penceresinde URL'yi başka bir siteye çevirip ekleyin; sunucu logunda Cookie başlığına bakın.
  - Beklenen: Yeni siteye Cookie/Referer gitmez.

- [ ] **`--unregister-browser` sonrası**: Uzantı "host bulunamadı" hatası gösterir.
  - Nasıl: `BoltFetch.exe --unregister-browser`; tarayıcıyı yeniden başlatıp menüden bir indirme gönderin.
  - Beklenen: Simgede "!" rozeti ve BoltFetch ana bilgisayar uygulamasının bulunamadığını söyleyen mesaj.

## Faz 16a — "İndirme tamamlandı" penceresi

- [ ] **Görünüm ve konum (%100 ve %150 ölçek)**: Pencere çalışma alanının sağ altında, görev çubuğuna taşmadan ve metinleri kesilmeden açılır; görev çubuğunda ayrı düğmesi yoktur.
  - Nasıl: Ekran ölçeğini %100'e, sonra %150'ye getirin (oturumu yeniden açmak gerekebilir); küçük bir dosya indirin.
  - Beklenen: Dosya adı, boyut, tam konum, süre ve ortalama hız görünür; Esc ve Kapat pencereyi kapatır.

- [ ] **Odak çalmama**: Başka bir uygulamada yazarken indirme bitince yazma kesilmez.
  - Nasıl: Not defterinde yazarken bir indirmenin bitmesini bekleyin.
  - Beklenen: Pencere en üstte açılır ama yazı Not defterinde devam eder.

- [ ] **Aç / Klasörü aç / dosya yok**: Aç dosyayı varsayılan uygulamayla, Klasörü aç Explorer'da dosya seçili açar; dosya silinmişse pencerede uyarı çıkar (hata kutusu yok).
  - Nasıl: İki düğmeyi deneyin; sonra dosyayı silip yeniden deneyin.
  - Beklenen: Dosya silinince "Dosya artık yok" uyarısı; kullanıcı tıklamadan hiçbir dosya çalıştırılmaz.

- [ ] **Birden çok tamamlanma**: Pencere açıkken biten yeni indirmeler ikinci pencere açmaz; "1/3" sayacı ve < > düğmeleriyle gezilir.
  - Nasıl: Aynı anda 3 küçük dosya indirin.
  - Beklenen: Tek pencere, 3 kayıt; gösterilen kayıt kendiliğinden değişmez.

- [ ] **Rahatsız etmeyin / tam ekran**: Windows "Rahatsız etmeyin" açıkken ya da tam ekran uygulamada pencere açılmaz.
  - Nasıl: Rahatsız etmeyi açın (ya da bir videoyu tam ekran yapın) ve bir indirme bitirin.
  - Beklenen: Pencere çıkmaz; tepsi balonu (pencere tepsideyse) davranışı değişmez.

- [ ] **Ayar**: "Bir daha gösterme" kutusu ve Ayarlar > "İndirme bitince pencere göster" aynı ayarı değiştirir ve yeniden başlatınca korunur. Hatalı/iptal edilen indirme pencere açmaz.
  - Nasıl: Kutuyu işaretleyin, Ayarlar'da durumu görün, uygulamayı yeniden başlatıp indirme bitirin; bir indirmeyi hata ile bitirin.
  - Beklenen: Ayar kapalı kalır, pencere çıkmaz; hatada pencere çıkmaz, mevcut hata gösterimi sürer.

## Faz 18a — Adresi değiştir

- [ ] **Uyumlu adres.** Kısmen inmiş bir öğeyi duraklatın. Satırın bağlam menüsünden veya ayrıntı panelinden “Adresi değiştir…” penceresini açın. Mevcut adresi kopyalayın ve aynı dosyanın uyumlu yeni adresini uygulayın. Korunan ilerleme gösterilmeli. “Hemen devam et” seçiliyken Tamam ile indirme kaldığı yerden sürmeli, seçim kaldırıldığında öğe duraklatılmış kalmalı. Başka durumdaki satırlarda komut pasif olmalı.
- [ ] **Doğrulayıcı uyuşmazlığı.** Aynı boyutta, farklı ETag sunan bir adres girin. Dosya bozulması uyarısıyla “Yine de devam et” ve “Baştan indir” seçenekleri görünmeli. “Yine de devam et” ile ilerleme korunmalı.
- [ ] **Boyut uyuşmazlığı veya devam desteği yok.** Farklı boyutta bir dosya ya da Range desteği olmayan bir adres girin. Mevcut ve yeni boyutla kaybolacak ilerleme gösterilmeli. Devam için tek seçenek “Baştan indir” olmalı ve indirme aynı hedefte sıfırdan başlamalı.
- [ ] **Hata ve iptal.** Geçersiz veya erişilemeyen bir adres girin. Pencere satır içi hatayla açık kalmalı. Yanıtı geciken bir sunucuda kontrol sırasında düğmeler pasif olmalı ve İptal sonrasında öğenin adresi korunmalı.
- [ ] **Masaüstünden tarayıcı yakalama.** “Tarayıcıdan yakala”ya basın. Tarayıcıdan önce adı ve boyutu uymayan, sonra adı ya da boyutu uyan bir indirme gönderin. İlk istek normal ekleme akışına girmeli. İkinci istek yalnızca adres kutusunu doldurmalı. URL’yi düzenlediğinizde yakalanan cookie ve Referer yeni isteğe taşınmamalı. Bir yakalamadan sonra, iki dakika dolduğunda veya pencere kapanınca bekleme sona ermeli.
- [ ] **Uzantının tek kullanımlık modu.** Açılır penceredeki güncelleme seçeneğini işaretleyin. Bir indirme veya bağlam menüsü isteği gönderin. Masaüstü yakalama bekliyorsa adres o pencereye gelmeli ve bilinen boyut farklıysa uyarı çıkmalı. Bekleme yoksa yalnız tek eşleşmede diyalog açılmalı. Eşleşme yoksa veya birden çoksa bilgi gösterilmeli ve yeni öğe eklenmemeli. Seçenek bir gönderimden sonra veya iki dakika sonunda kapanmalı.

## Faz 18b — Kimlik bilgisi ve başlıklar

- [ ] **Basic ile ön izleme ve indirme.** Kimlik bilgisi olmadan 401 döndüren bir test adresini Ekle penceresine yazın. “Kimlik bilgisi ve başlıklar” bölümünde doğru kullanıcı adını ve parolayı girin. Ön izlemede dosya adı ve boyutu görünmeli, indirme tamamlanmalı. Ek başlıklara `X-Api-Key: deneme` ekleyin, ardından `Range: bytes=1-` girerek hata metninin çıktığını ve Ekle düğmesinin pasif olduğunu doğrulayın.
- [ ] **401 sonrası yeniden deneme.** Aynı test adresini farklı bir hedef klasöre kimlik bilgisi olmadan ekleyin. 401 hata kutusundaki eylemden kimlik bilgisi penceresini açın. Doğru bilgileri yazıp varsayılan yeniden deneme seçeneğiyle kaydedin. İndirme tamamlanmalı. Bağlam menüsü ve ayrıntı paneli aynı pencereyi açmalı, aktif indirmede komut pasif olmalı.
- [ ] **Duraklatılmış öğe.** Kısmen inmiş bir öğeyi duraklatın. Kimlik bilgisi penceresinde kullanıcı adının ve kayıtlı parola/Cookie ipuçlarının gösterildiğini, parola ve Cookie kutularının boş olduğunu doğrulayın. Cookie’yi değiştirerek kaydedin. Devam seçeneği açıksa indirme mevcut ilerlemeden sürmeli, kapalıysa duraklatılmış kalmalı.
- [ ] **Kuyruk dosyası.** Deneme kullanıcı adı, parola, Cookie ve `X-Api-Key` kullanın. Kaydedip uygulamayı normal yoldan kapatın. `queue.json` içinde `ProtectedSecrets` alanını kontrol edin. Kullanıcı adı, parola, Basic için Base64 kodlanmış kullanıcı adı/parola, Cookie ve ek başlık değeri düz metin olarak görünmemeli.

## Faz 19 — Zamanlayıcı ve kuyruk bitişi

- [ ] **Ayarlar ve gün seçimi.** Ayarlar → Zamanlayıcı'da etkin kutusunu işaretleyin. Geçersiz saat, iki boş saat ve hiç gün seçilmemiş durumlarda kaydı ayrı ayrı deneyin. Her durumda hata gösterilmeli. Tek saatle ve seçili günlerle kaydedin. Uygulama yeniden açılınca saat, gün, etkinlik ve uyku engelleme tercihleri korunmalı.
- [ ] **Başlatma ve durdurma.** Bugünü seçin, yakın bir başlama ve durma saati ayarlayın ve duraklatılmış bir indirme hazırlayın. Başlama saatinde indirme devam etmeli, durma saatinde çalışan ve sırada bekleyen öğeler duraklamalı. Kimlik bilgisi bekleyen öğe duraklatılmış kalmalı. Başlama saati durma saatinden sonraysa durma seçili başlangıç gününün ertesi günü gerçekleşmeli.
- [ ] **Duraklatma sonrası bitiş.** İlk indirme bitince ikincisi çalışırken elle veya zamanlayıcıyla kuyruğu duraklatın. “Kuyruk bitince” seçimi açıkken geri sayım çıkmamalı. Duraklatılan indirmeyi devam ettirip tamamlayınca tek geri sayım çıkmalı.
- [ ] **Bitiş seçimi ve iptal.** “Hiçbiri” ile başarılı bir indirmeyi tamamlayın. Geri sayım çıkmamalı. “Uyku” ve “Kapat” seçeneklerinin uyarılarını ana pencerede ve yeniden açılışta kontrol edin. “Çık” seçeneğiyle bir indirmeyi tamamlayın. Pencere 60 saniyeden saymalı ve tepsideyken de görünmeli. Ayrı denemelerde İptal düğmesi, Esc ve pencerenin kapatma düğmesini kullanın. Her iptalde 60 saniye geçtikten sonra BoltFetch açık kalmalı.
- [ ] **Otomatik uyku engeli.** Windows otomatik uyku süresini kısa tutup uzun bir indirme başlatın. “İndirme sürerken otomatik uykuyu engelle” açıkken indirme boyunca sistem uyanık kalmalı. İndirme duraklatıldığında, tamamlandığında veya ayar kapatıldığında normal otomatik uyku davranışı geri gelmeli.
- [ ] **Gerçek güç eylemleri yalnız kullanıcı tarafından elle denenir.** Açık belgelerinizi kaydedin. “Uyku” ve “Kapat” seçeneklerini ayrı oturumlarda, küçük bir deneme indirmesiyle seçin. Süre dolana kadar beklediğinizde seçili güç eylemi gerçekleşmeli. Deneme bitince seçimi “Hiçbiri”ne alın.

## Faz 20 — Firefox uzantısı

- [ ] Depo kökünde `powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\extension\Package-Firefox.ps1` komutunu çalıştırın. `publish/extension-firefox/` ve `publish/boltfetch-firefox.zip` oluşmalı.
- [ ] Firefox 128 veya sonrasında `about:debugging#/runtime/this-firefox` adresini açın. **Geçici Eklenti Yükle** ile `publish/extension-firefox/manifest.json` dosyasını seçin. Uzantı kimliği `boltfetch@boltfetch.app` olmalı.
- [ ] BoltFetch'te **Ayarlar → Tarayıcı entegrasyonu → Kaydet** düğmesine basın. `HKCU\Software\Mozilla\NativeMessagingHosts\com.boltfetch.host` anahtarının varsayılan değeri, `%LOCALAPPDATA%\BoltFetch\native-host\com.boltfetch.host.firefox.json` dosyasına işaret etmeli.
- [ ] Uzantının açılır penceresinde **Sormadan başlat** seçeneğini açın. Firefox'ta bir HTTP(S) dosya bağlantısına sağ tıklayıp **BoltFetch ile indir** seçeneğini kullanın. İndirme BoltFetch'te başlamalı.
- [ ] Açılır pencerede **Cookie'leri aktar** seçeneğine tıklayın. Firefox'un site erişimi istemi gelmeli. İzin verilirse seçenek açık kalmalı, istem reddedilirse seçenek kapanmalı. Seçeneği kapattığınızda verilen izin geri alınmalı.
- [ ] **Kalıcı kurulum (kullanıcı işi).** Firefox paketini kendi AMO hesabınızla `web-ext sign --channel=unlisted` veya AMO'nun **kendi dağıtımın (unlisted)** akışı üzerinden imzalayın.

## Faz 21a — Uzantıda video algılama

- [ ] Chrome/Edge'de güncel uzantıyı yükleyin veya Firefox'ta Faz 20'deki paketleme adımlarını izleyin. **Bu sayfadaki videolar** bölümünde algılama kapalı görünmeli. **Sayfadaki videoları algıla** seçeneğini açıp erişim istemini reddedin. Liste boş kalmalı. Tekrar açıp erişim verin.
- [ ] Seçtiğiniz DRM'siz HLS test akışını bir oynatıcı sayfasında başlatın. Örneğin [hls.js demo oynatıcısı](https://hlsjs.video-dev.org/demo/) hazır akışlar sunar. İzni oynatma sırasında verdiyseniz sayfayı yenileyin. Açılır pencerede HLS etiketi, kısaltılmış adres ve sayfa başlığı görünmeli. Ana liste varyantların üstünde yer almalı ve rozet liste sayısını göstermeli. `.ts` ve `.m4s` parçaları ayrı satır olarak görünmemeli.
- [ ] HLS ana listesinin yanındaki **BoltFetch ile indir** düğmesine basın. Masaüstünde HLS öğesi açılmalı veya **Sormadan başlat** ayarına göre doğrudan başlamalı. Önerilen ad sayfa başlığından türemeli. Bir DASH test akışında DASH etiketi görünmeli ve indirme düğmesi etkin olmalı (Faz 21c).
- [ ] İkinci bir sekmeye geçin, ilk sekmeye dönün ve başka bir adrese gidin. İlk listenin ve sayının yalnız ilk sayfa için göründüğünü doğrulayın. Algılamayı kapatınca liste ve sayı silinmeli, tarayıcı site iznini geri almalı. Cookie aktarımı açıksa o da kapanmalı.

## Faz 21c — DASH ve ayrı sesli HLS (ffmpeg)

- [ ] ffmpeg'i **yüklü değilken** (PATH'te yok, `%LOCALAPPDATA%\BoltFetch\tools\ffmpeg` boş) **Ayarlar → ffmpeg** satırında “Bulunamadı” yazmalı.
- [ ] **İndir ve kur…** düğmesine basın. Onay penceresinde kaynak adres, yaklaşık boyut, **GPL** lisansı ve “BoltFetch bu dosyayı GitHub'daki BtbN/FFmpeg-Builds sürümünden indirir” cümlesi görünmeli. **Hayır** deyin: hiçbir şey indirilmemeli, satır “Bulunamadı” kalmalı.
- [ ] Yeniden **İndir ve kur…** → **Evet**. İlerleme penceresi açılmalı ve **İptal** çalışmalı. Bir kez daha kurup tamamlayın: satır “Bulundu: …\tools\ffmpeg\ffmpeg.exe” olmalı. **Gözat…** ile elle bir `ffmpeg.exe` seçince yol satıra yazılmalı; başka adlı bir dosya kaydederken reddedilmeli.
- [ ] Bir DASH (.mpd) test akışının adresini **URL ekle** penceresine yapıştırın. “DASH akışı” etiketi ve kalite listesi görünmeli. Ekleyin: öğe satırında **DASH** rozeti, indirme sürerken ilerleme ve “~” boyut, bitince tek `.mp4` dosyası. Dosya oynatıcıda **hem görüntü hem ses** vermeli. Duraklat/devam, **Dosyayla birlikte sil** (parça klasörü ve `.dash.json` kalmamalı) ve uygulamayı kapatıp açıp devam ettirmeyi deneyin.
- [ ] Ses ayrı akışta olan bir HLS ana listesi (`#EXT-X-MEDIA:TYPE=AUDIO,URI=…`) ekleyin. ffmpeg yokken öğe indirmeye başlamadan **Ses ve görüntüyü birleştirmek için ffmpeg gerekli** hatasıyla düşmeli ve **ffmpeg'i kur** düğmesi görünmeli; onaylayıp kurunca öğe kendiliğinden yeniden denenmeli. Çıktı `.mp4` olmalı ve oynatıcıda ses ile görüntü eşzamanlı çalmalı.
- [ ] Uzantıda bir DASH sayfası algılandığında açılır penceredeki **BoltFetch ile indir** düğmesi etkin olmalı; masaüstünde “DASH akışı” olarak açılmalı.

## Faz 21d — YouTube (yt-dlp)

- [ ] yt-dlp **yüklü değilken** (PATH'te yok, `%LOCALAPPDATA%\BoltFetch\tools\yt-dlp` boş) **Ayarlar → yt-dlp** satırında “Bulunamadı” yazmalı. **İndir ve kur…** → onay penceresinde kaynak `github.com/yt-dlp/yt-dlp`, ~18 MB, **Unlicense** ve kullanım şartları notu görünmeli (ffmpeg metni olmamalı). **Hayır** deyin: hiçbir şey indirilmemeli. Sonra **Evet** ile kurun (ilerleme/iptal çalışmalı); **Sürümü denetle** sürümü göstermeli, 60 günden eskiyse güncelleme uyarısı çıkmalı; **Güncelle…** aynı onay akışını izlemeli.
- [ ] **URL ekle** penceresine bir YouTube izleme adresi (`youtube.com/watch?v=…`, `youtu.be/…`, `shorts/…`) yapıştırın. İlk kullanımda kullanım şartları notu bir kez görünmeli. yt-dlp yoksa “yt-dlp'yi kur…” önerilmeli; varsa birkaç saniye içinde başlık ve **kalite listesi** (En iyi, 1080p, 720p…, Yalnız ses) gelmeli ve ad başlıktan türemeli. Kurulu yt-dlp, BoltFetch'in kendi kopyası ve 60 günden eskiyse “güncellensin mi?” sorulmalı; **Hayır** → mevcut sürümle devam.
- [ ] ffmpeg **yokken** ses+görüntü ayrı bir kalite seçin: “ffmpeg'i kur…” önerilmeli. Canlı yayın adresinde açık hata görünmeli ve **Ekle** kapalı kalmalı. Oynatma listesi / kanal adresi YouTube video olarak tanınmamalı.
- [ ] Bir videoyu (hakkınız olan bir içerik) ekleyin: öğede **YouTube** rozeti, ilerleme ve “~” boyut; bitince tek dosya hedef klasörde, **ses ve görüntü birlikte** oynamalı. Hedef klasörde indirme sürerken `.boltfetch-…` hazırlık klasörü olmalı, bitince kalmamalı. Aynı ad doluysa `ad (1).uzantı` olmalı (kapsayıcı yt-dlp'nin seçimidir: mp4, webm ya da mkv olabilir).
- [ ] İndirme sürerken **Duraklat** → süreç kapanmalı (Görev Yöneticisi'nde yt-dlp kalmamalı), **Devam** kaldığı yerden sürmeli. Uygulamayı kapatıp açın, devam ettirin. Duraklatılmış öğeyi **Dosyayla birlikte sil**: hazırlık klasörü silinmeli, hedefteki başka dosyalara dokunulmamalı.
- [ ] Tarayıcı uzantısı: YouTube izleme sayfasında açılır pencerede **Bu videoyu BoltFetch ile indir** düğmesi görünmeli (başka sitede görünmemeli; tarayıcı yalnız “etkin sekme” izni kullanır, ek uyarı çıkmamalı). Düğme masaüstünde YouTube öğesini açmalı (**Sormadan başlat** açıksa en iyi kaliteyle doğrudan başlamalı).

## Bilinen gözlemler

- `--add` ve `--start` olmadan çalıştırıldığında URL ekle diyalogu açılır.
- Geçersiz URL'de ikinci örnek hata kutusunda bekler; betikte bu süreç kapanmadan bekleyebilir, dikkat edin.
- Pencereyi kapatmak uygulamadan çıkar (indirme sürüyorsa onay sorar); tepsiye gizlemek için pencereyi küçültün.
