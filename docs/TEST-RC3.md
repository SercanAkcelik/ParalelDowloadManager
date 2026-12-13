# PDM rc3 — sıfırdan kullanıcı testi

Hazırlık (Claude yaptı): eski PDM verisi, tarayıcı kayıtları ve "Windows ile başlat" kaydı
`%LOCALAPPDATA%\BoltFetch.yedek-20261213` klasörüne taşındı. rc3 paketi `%USERPROFILE%\PDM` klasörüne açıldı.
Her adımda "Beklenen"den farklı bir şey görürsen ekran görüntüsü al, adım numarasıyla yaz.

## A. Kurulum
1. Opera'da `opera://extensions` → eski PDM uzantısını **Kaldır** (önceki ayarları da gider).
2. `%USERPROFILE%\PDM\PDM\BoltFetch.exe`'ye çift tıkla.
   Beklenen: PDM açılır, liste boş; ayar sormaz. (Arka planda tarayıcı kaydını kendisi yapar.)
3. Opera `opera://extensions` → **Geliştirici modu** aç → **Paketlenmemiş uzantı yükle** → `%USERPROFILE%\PDM\uzanti` seç.
   Beklenen: "PDM" uzantısı görünür, hata yok. Uzantı simgesine tıkla: "Otomatik yakalama" **açık** gelir.

## B. İlk indirme (tarayıcıdan)
4. Opera'da aç: https://www.7-zip.org/a/7z2409-x64.exe
   Beklenen: Opera'nın kendi indirmesi değil, PDM'nin **onay penceresi**: ad `7z2409-x64.exe`, boyut ~1,6 MB, klasör.
5. **İndir**. Beklenen: listede satır, parça çubuğu + "N bağlantı", birkaç saniyede biter; dosya
   `İndirilenler\Programs\` altında. Opera'da yarım/iptal indirme kalmamalı.

## C. Sonra indir / İptal
6. https://test-videos.co.uk/vids/bigbuckbunny/mp4/h264/360/Big_Buck_Bunny_360_10s_5MB.mp4 → **Sonra indir**.
   Beklenen: listede **duraklatılmış** satır, inmiyor. Sağ tık/Devam ile başlat → biter (`Video\`).
7. Aynı videoyu tekrar aç → pencerede **İptal**. Beklenen: hiçbir şey eklenmez.

## D. Aynı dosya (yeni)
8. 7-Zip adresini tekrar aç. Beklenen: sarı **"Bu dosya zaten var"** + 3 seçenek.
   a. **Numaralandırılmış adla ekle** → İndir → `7z2409-x64 (1).exe` oluşur, eski dosya duruyor.
   b. Tekrar aç → **Üzerine yaz** → İndir → yeni `(N)` dosya oluşmaz, `7z2409-x64.exe` güncellenir (Değiştirilme saati yeni).
   c. Tekrar aç → **Mevcut dosyayı göster** → Gezgin dosyayı seçili açar, indirme eklenmez.
9. Listede eski 7-Zip satırına sağ tık → **Dosyayla birlikte sil**.
   Beklenen: satır gider ama `7z2409-x64.exe` **silinmez** (başka indirme üzerine yazdığı için) ve bunu söyleyen mesaj çıkar.

## E. Büyük dosya: duraklat, kapat, devam
10. https://proof.ovh.net/files/1Gb.dat → İndir. Bağlantı sayısı ve parça çubuğu hareket etmeli.
11. ~%30'da **Duraklat**. Sonra tepsi simgesine sağ tık → **Çık**. (Görev Yöneticisi'nde BoltFetch kalmamalı.)
12. `BoltFetch.exe`'yi tekrar aç → satır duraklatılmış, yüzdesi korunmuş → **Devam**.
    Beklenen: sıfırdan değil kaldığı yerden sürer, biter. (İstersen: PowerShell'de `Get-FileHash` ile boyut 1 073 741 824 bayt.)

## F. Tepsi
13. Bir indirme sürerken pencerenin **X**'ine bas. Beklenen: pencere kapanır, indirme sürer, ilk seferde
    "PDM arka planda çalışmaya devam ediyor" balonu (PDM logosuyla). Görev çubuğunda ^ içinde PDM simgesi.
14. Simgeye tıkla → pencere geri gelir. Sağ tık → **Çık** → indirme sürüyorsa onay sorar.
15. PDM kapalıyken Opera'da 7-Zip adresini aç. Beklenen: PDM kendiliğinden açılır ve onay penceresini gösterir.

## G. Görünüm
16. Ayarlar → Genel → Tema: **Koyu**, Kaydet → tüm pencereler koyu. **Açık**'a dön.
17. Ayarlar → Genel: "Aynı indirme listedeyse" / "Dosya zaten varsa" listeleri hizalı ve açılıyor.
18. (İsteğe bağlı) Windows Ayarlar → Ekran → Ölçek %150 → PDM ve onay penceresinde taşan/kesik yazı yok.

## Bitince / eski hâline dönmek
- Test verisini atmak: PDM'den Çık, `%LOCALAPPDATA%\BoltFetch` klasörünü sil.
- Eskiyi geri almak: `%LOCALAPPDATA%\BoltFetch.yedek-20261213\BoltFetch` → `%LOCALAPPDATA%\BoltFetch` olarak geri taşı;
  yedekteki `.reg` dosyalarına çift tıkla (Run kaydı dahil).
