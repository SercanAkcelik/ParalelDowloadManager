# Brief: Faz 26a — uzantı: "Farklı Kaydet" penceresi ve yakalanmayan dosya türleri

Görünen ad PDM. Commit atma. Dokunulabilecek dosyalar: `extension/background.js`, `extension/settings.js`,
`extension/popup.*` (yalnız metin gerekiyorsa), `tools/extension/test-media.mjs` (ya da yeni `tools/extension/test-capture.mjs`), README'deki
uzantı türleri satırı. Masaüstü (src/) koduna dokunma.

## Kullanıcı testinde görülen
1. Opera'da "her dosyanın nereye kaydedileceğini sor" açıkken 7-Zip indirmesi PDM'ye düşüyor (PDM onay penceresi açılıyor)
   AMA aynı anda Opera'nın **"Farklı Kaydet"** penceresi de açılıyor. Neden: yakalama `downloads.onCreated` + `pause`
   ile yapılıyor; Chromium kayıt yeri penceresini dosya adı belirlenirken açar, `pause` bunu engellemez.
2. `https://proof.ovh.net/files/1Gb.dat` yakalanmadı, Opera kendisi indirdi: varsayılan uzantı listesinde `dat`/`bin` yok.

## İstek
1. Chromium'da (`chrome.downloads.onDeterminingFilename` varsa) yakalama kararını **onDeterminingFilename** içinde ver:
   dinleyici `true` döndürüp asenkron karar versin. Yakalanacaksa PDM'ye gönder; `ok` ise indirmeyi `cancel` + `erase`
   (suggest çağırmadan) — böylece kayıt penceresi hiç açılmaz. Yakalanmayacaksa ya da gönderim başarısızsa `suggest()`
   (argümansız; tarayıcı kendi adını/penceresini kullansın). Her yolda suggest ya da cancel tam bir kez; istisnada da suggest.
   Uzun beklemede tarayıcı takılmasın: gönderim için makul zaman aşımı (ör. 15 sn) sonra suggest.
   Firefox'ta (onDeterminingFilename yok) bugünkü `onCreated` + pause yolu aynen kalsın. İki yol aynı indirmeyi iki kez
   işlemesin (onDeterminingFilename varsa onCreated yakalama dalı devre dışı).
   Mevcut davranışlar korunsun: `byExtensionId` olan / http(s) olmayan indirmeler atlanır, "yenile" (refreshUntil) modu,
   cookie/referer gönderimi, boyut eşiği (onDeterminingFilename anında totalBytes/fileSize; bilinmiyorsa yalnız uzantı),
   hata rozeti (`showError`/`clearError`).
2. Varsayılan uzantı listesine ekle: `bin,dat,img,bz2,xz,tgz,zst,cab,msix,appx,jar,webm,wmv,flv,m4v,m4a,aac,wav,ogg,epub`
   (mevcutlar kalsın, tekrar yok). Kayıtlı listesi olan eski kurulumlar etkilenmez (storage değeri esas).
3. Testler (node:test, vm ile background.js yükleyen sahte `chrome` nesnesi; mevcut `test-media.mjs`'teki desen):
   onDeterminingFilename yolu — yakalanır+ok → cancel+erase, suggest yok; yakalanmaz → suggest; PDM hatası → suggest + hata;
   istisna → suggest; Firefox (API yok) → onCreated yolu çalışır; `1Gb.dat` varsayılan listede yakalanır; 500 KB `.exe` yakalanmaz.
   `node --test tools/extension/` ile çalıştır, özet ver.
Sonunda değişen dosyalar + test özeti. Gerçek tarayıcıyı başlatma.
