# PDM rc6 elle test rehberi (Faz 28)

Yalnız rc6'da değişenler. Her adımda "Beklenen"e uymayan bir şey görürsen ekran görüntüsüyle yaz.

## 0. Hazırlık
1. `%USERPROFILE%\PDM\PDM\BoltFetch.exe`'yi aç. (Uzantı değişmedi; Opera'da yeniden yüklemek gerekmez.)

## A. Geçmiş
2. PDM açılınca ana listeye bak.
   Beklenen: önceki oturumda **Tamamlandı** olan indirmeler (ör. 1GB.bin) ana listede yok. Hatalı/duraklatılmış olanlar
   (ör. 1Gb.dat) ana listede duruyor.
3. Üst çubukta **Geçmiş**'e tıkla.
   Beklenen: tamamlananlar burada; sütunlar Ad / Boyut / Bitiş tarihi / Klasör, en yeni üstte. Boşsa "Geçmişte kayıt yok".
4. Arama kutusuna `1GB` yaz → yalnız eşleşen kalır; sil → hepsi döner.
5. Bir satıra çift tık → dosya açılır (1 GB'lık .bin için Windows "nasıl açılsın" diyebilir, bu normal; pencereyi kapat).
   Sağ tık → **Klasörü aç** → doğru klasör açılır.
6. Ayarlar → Tema **Açık** → Geçmiş'e yeniden bak: yazılar okunur. Sonra **Koyu**'ya dön.
7. **İndirmeler**'e geri dön → ana liste görünür.
8. Geçmiş'te bir satıra sağ tık → **Geçmişten kaldır** → satır gider, dosya diskte kalır (klasörde kontrol et).
   (Dosyayı da silmek istersen **Dosyayla birlikte sil**.)

## B. Tek onay penceresi
9. Opera'da şunu aç ve PDM penceresi gelince **hiçbir şeye basma**:
   https://test-videos.co.uk/vids/bigbuckbunny/mp4/h264/360/Big_Buck_Bunny_360_10s_1MB.mp4
10. Hemen ardından Opera'da ikincisini aç:
    https://test-videos.co.uk/vids/bigbuckbunny/mp4/h264/360/Big_Buck_Bunny_360_10s_2MB.mp4
    Beklenen: ilk PDM penceresi kendiliğinden kapanır, ekranda yalnız ikinci dosyanın (…2MB.mp4) penceresi vardır.
11. **İndir** → listeye yalnız 2MB dosyası eklenir ve iner; 1MB dosyası eklenmez.

## C. Hız sınırı (gerileme kontrolü)
12. Ayarlar → **Küresel hız sınırı**'nı düşük bir değere ayarla (ör. 200 KB/sn).
13. PDM'de **Ekle** → `https://nbg1-speed.hetzner.com/1GB.bin` → **İndir** (aynı dosya varsa "yeni adla kaydet" seç).
    Beklenen: ~200 KB/sn civarında, durmadan iner; 1-2 dakika izle, "Sunucu yanıt vermeyi kesti" çıkmamalı.
14. Hız sınırını eski değerine (sınırsız) geri al → hız yükselir. Satırı sağ tık → **Dosyayla birlikte sil**.

## D. Sunucu meşgul / ulaşılamıyor (proof.ovh.net)
Bu sunucu ~10 sn'de bir isteğe izin veriyor, zorlanınca IP'yi dakikalarca engelliyor.
15. Listede eski **1Gb.dat** varsa seç → **Devam**; yoksa **Ekle** → `https://proof.ovh.net/files/1Gb.dat` → **İndir**.
16. İnmeye başlayınca **Duraklat**, 5 sn bekle, **Devam**.
    Beklenen (rc5'ten farkı): devam 8 bağlantıyla patlamaz, önceki sınırla (1-2) başlar; gerekirse satırda
    "Sunucu meşgul, N sn sonra yeniden denenecek" yazar, sonra kaldığı yerden sürer.
17. Sunucu IP'yi engellerse: satırda "İndiriliyor" yerine **"Sunucuya ulaşılamıyor, yeniden deneniyor (n/5)"** görünür ve
    ~1-1,5 dk içinde (rc5'te ~4 dk) "Sunucu yanıt vermeyi kesti" + **Devam** ile durur; ilerleme korunur.
    16 ya da 17'den hangisi olursa geçerli. Bitince satır sağ tık → **Dosyayla birlikte sil**.

## E. Yeniden açılış
18. Tepsiden **Çık** → PDM'i yeniden aç.
    Beklenen: bu oturumda tamamlanan 2MB.mp4 artık ana listede değil, **Geçmiş**'te.
