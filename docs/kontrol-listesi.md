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

## Bilinen gözlemler

- `--add` ve `--start` olmadan çalıştırıldığında URL ekle diyalogu açılır.
- Geçersiz URL'de ikinci örnek hata kutusunda bekler; betikte bu süreç kapanmadan bekleyebilir, dikkat edin.
- Pencereyi kapatmak uygulamadan çıkar (indirme sürüyorsa onay sorar); tepsiye gizlemek için pencereyi küçültün.
