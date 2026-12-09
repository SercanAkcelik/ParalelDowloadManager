# Brief: Faz 24 — Kapat düğmesi uygulamayı tepsiye gönderir

Görünen ad PDM; kod adları BoltFetch. Arayüz metinleri Türkçe (PDM'ye, PDM'nin ekleri).

## İstek (kullanıcı)
Ana penceredeki **X** (ve Alt+F4) uygulamayı tamamen kapatıyor. İstenen: X'e basınca uygulama **arka planda (tepside)
çalışmaya devam etsin**; indirmeler sürsün, tarayıcı yakalamaları gelmeye devam etsin. Kullanıcı gerçekten kapatmak
isterse tepsi simgesine sağ tıklayıp **Çık**'ı seçer.

## Yapılacaklar
- `MainWindow.xaml.cs` `OnClosing` (~:214): kullanıcı X/Alt+F4 ile kapatınca ve tepsi simgesi eklenmişse kapanışı iptal et,
  pencereyi gizle (`Hide`, mevcut küçült→tepsi yolu ~:39 ile aynı davranış: görev çubuğunda düğme kalmaz, geri getirince
  önceki boyut/durum). Simge eklenemediyse (tepsi yok) bugünkü davranış kalır (uygulama kaybolmasın).
- Gerçek çıkış yolları bugünkü gibi kalır: tepsi menüsü **Çık** (aktif indirme varsa mevcut "çıkılsın mı?" onayı),
  kuyruk bitince "uygulamayı kapat" eylemi (QueueCompletionAction.ExitApp), Windows oturum kapanışı/kapatma
  (`SessionEnding` — sorusuz, indirmeler duraklatılır), `--unregister`/yönetim yolları. Bunları kapanış iptalinden ayırmak
  için açık bir "gerçekten çık" bayrağı kullan; X'ten gelen kapanışla karışmasın.
- İlk kez tepsiye gidildiğinde bir kez balon bildirimi: "PDM arka planda çalışmaya devam ediyor. Kapatmak için simgeye
  sağ tıklayıp Çık'ı seçin." Gösterildiği ayarlara kaydedilir, bir daha gösterilmez.
- Ayarlar > Genel'e onay kutusu: **"Kapat düğmesi PDM'yi tepsiye küçültsün"** (varsayılan açık). Kapalıyken X bugünkü gibi
  çıkış yapar. `AppSettings`'e `CloseToTray` (true) + `TrayHintShown` (false); ayar dosyası geriye uyumlu (alan yoksa varsayılan).
  Not: `SettingsStore`'da `LoadedAutoRegisterBrowser` için özel bir birleştirme var (Faz 22c); yeni alanlar normal alanlar
  gibi eklenecek, o mantığa dokunma.
- Tepsi simgesine çift tık/tek tık ile pencerenin geri gelmesi bugünkü gibi çalışmalı; tepside gizliyken gelen tarayıcı
  yakalaması (onay penceresi) pencereyi geri getirir (mevcut `BringToFront`).
- Tepsi menüsünde "PDM'yi aç" ve "Çık" maddelerinin metnini gözden geçir (ürün adı PDM).

## Dokunabileceğin dosyalar
`src/BoltFetch.Desktop/MainWindow.xaml.cs`, `App.xaml.cs` (yalnız çıkış bayrağı/SessionEnding/tepsi menüsü),
`Services/TrayIcon.cs`, `SettingsWindow.xaml`, `ViewModels/SettingsViewModel.cs`, `src/BoltFetch.Core/Settings/AppSettings.cs`,
`src/BoltFetch.Core/Settings/SettingsStore.cs` (yalnız yeni alanların okunup yazılması), yeni `tests/BoltFetch.Tests/Phase24Tests.cs`.

## Testler
- Kapanış kararı saf bir yardımcıya ayrılsın (girdiler: kapanış kaynağı X / tepsi Çık / oturum kapanışı / kuyruk ExitApp,
  `CloseToTray`, tepsi simgesi var mı, ipucu gösterildi mi → çıktı: gizle / onayla-çık / sorusuz çık, balon göster mi) ve
  tüm durumları test et. Ayarlar geriye uyumluluğu (alanlar yoksa CloseToTray=true, TrayHintShown=false).
- WPF pencere/exe başlatan test yazma; arka plan iş parçacığından yakalanmamış istisna kaçmasın (kullanıcının ekranına
  Windows hata penceresi düşüyor). Testler gerçek HKCU'ya ya da gerçek `%LOCALAPPDATA%`'ya yazmasın.
- Sonunda `dotnet build` (0 uyarı) + `dotnet test` özet satırları; sandbox sertifika hatalarını not et.

## Teslim
Commit atma. Değişen dosyalar + test özeti + elle denenecekler listesi.
