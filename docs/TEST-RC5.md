# PDM rc5 — düzeltmelerin testi

rc5, `%USERPROFILE%\PDM` klasörüne kuruldu (önceki ayarların ve listen duruyor). Yalnız rc4'te sorun çıkan adımlar ve bekleyen tepsi adımları var.
"Beklenen"den farklı bir şey görürsen ekran görüntüsü al ve adım numarasıyla yaz.

## 0. Hazırlık
1. `%USERPROFILE%\PDM\PDM\BoltFetch.exe`'yi aç.
2. Opera `opera://extensions` → PDM kartında **yeniden yükle** (↻) simgesine bas.

## B. Onay penceresinde dosya adı (koyu tema)
3. Ayarlar → Genel → Tema: **Koyu** → Kaydet.
4. Opera'da aç: https://www.7-zip.org/a/7z2409-x64.exe (dosya varsa sarı uyarı çıkar, sorun değil).
   Beklenen: "Dosya adı" kutusunda ad seçili gelir ve **okunur**: koyu mavi zemin üzerinde açık renk yazı. Pencereyi **İptal** ile kapat.
5. Ayarlar → Tema: **Açık** → aynı adresi tekrar aç. Beklenen: ad açık mavi zemin üzerinde koyu yazıyla okunur. **İptal**.

## C. İptal (7. adımın açık hali)
6. Opera'nın adres çubuğuna şunu yapıştırıp Enter'a bas:
   https://test-videos.co.uk/vids/bigbuckbunny/mp4/h264/360/Big_Buck_Bunny_360_10s_5MB.mp4
   PDM penceresi gelince **İptal**'e bas. Beklenen: listeye yeni satır eklenmez, Opera da indirmez.

## E. Büyük dosya: çoklu bağlantı, duraklat / devam
7. PDM'de **Ekle** → `https://nbg1-speed.hetzner.com/1GB.bin` yapıştır → **İndir**.
   (Opera'da açma: Hetzner bu sunucuda tarayıcı kimliğiyle gelen istekleri ve HEAD'i yanıtsız kapatıyor,
   Opera "ERR_EMPTY_RESPONSE / hiç veri göndermedi" der. PDM kendi kimliğiyle gittiği için iner.)
   Beklenen: birkaç saniye içinde satırda "8 bağlantı"ya yakın sayı ve parça çubuğunda birden çok parça ilerler.
8. ~%20'de **Duraklat**, 5 sn bekle, **Devam**.
   Beklenen: en çok birkaç saniye "Başlatılıyor", sonra kaldığı yüzdeden sürer (sıfırlanmaz).
9. ~%40'ta **Duraklat** → tepsi simgesine sağ tık → **Çık** → `BoltFetch.exe`'yi tekrar aç → satırda **Devam**.
   Beklenen: kaldığı yerden sürer ve biter. Dosya `İndirilenler\General\1GB.bin`, boyutu 1 073 741 824 bayt.
10. (rc4'teki hatanın kendisi.) PDM'de **Ekle** → `https://proof.ovh.net/files/1Gb.dat` → **İndir**.
    Bu sunucu yaklaşık 10 saniyede bir yeni isteğe izin veriyor; fazlasına "429, 10 sn bekle" diyor.
    Beklenen: indirme başlar; bağlantı sayısı 1-2'de kalabilir (sunucu sınırı). Satırda "Sunucu meşgul, … sn sonra
    yeniden denenecek" görünebilir; hata vermeden kendisi sürmeli.
11. ~%5-10'da **Duraklat**, 5 sn bekle, **Devam**.
    Beklenen: rc4'teki gibi "Başlatılıyor"da takılıp "sunucu yanıt vermedi" ile düşmez; gerekirse "Sunucu meşgul…" yazısıyla
    bekler, sonra kaldığı yüzdeden sürer (sıfırlanmaz). Sunucu IP'yi geçici engellerse: satırda anlaşılır bir mesaj
    ("Sunucuya ulaşılamadı. İndirilen bölüm korundu…") ve **Devam** düğmesi kalır; birkaç dakika sonra Devam ile sürer.
    Bitmesini beklemen gerekmez: sonra satıra sağ tık → **Dosyayla birlikte sil**.

## F. Tepsi
12. Bir indirme sürerken (ör. 7. adımdaki dosyayı yeniden başlat ya da 1Gb.dat) pencerenin **X**'ine bas.
    Beklenen: pencere kapanır, indirme sürer; ilk seferde "PDM arka planda çalışmaya devam ediyor" balonu (PDM logosuyla) çıkar.
    Görev çubuğundaki ^ içinde PDM simgesi var.
13. Simgeye tıkla → pencere geri gelir. Sağ tık → **Çık** → indirme sürüyorsa onay sorar → onayla.
14. PDM kapalıyken Opera'da https://www.7-zip.org/a/7z2409-x64.exe adresini aç.
    Beklenen: PDM kendiliğinden açılır ve onay penceresini gösterir (en çok ~10 sn).

## Bitince
- Test dosyalarını silebilirsin: `İndirilenler\General\1GB.bin`, `1Gb.dat` (ve listede sağ tık → Sil).
