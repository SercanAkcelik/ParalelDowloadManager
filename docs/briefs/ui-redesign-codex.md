# Codex görevi — Ayarlar ve diyaloglar

Önce `docs/briefs/ui-redesign.md` dosyasını tamamen oku. Tema (`src/BoltFetch.Desktop/Themes/Theme.xaml`) hazır; oku ama DEĞİŞTİRME. Eksik bir stil gerekirse ilgili pencerenin `Window.Resources`'ında yerel tanımla ve sonuç dosyasına yaz.

Görevin: brifteki "Ayarlar ve diyaloglar" bölümü. Dokunabileceğin dosyalar YALNIZ:
- src/BoltFetch.Desktop/SettingsWindow.xaml + .xaml.cs (RequestedSection statik özelliği dahil)
- src/BoltFetch.Desktop/AddUrlWindow.xaml (+ .xaml.cs gerekirse)
- src/BoltFetch.Desktop/CredentialsWindow.xaml, ChangeUrlWindow.xaml, CompletionWindow.xaml, PowerCountdownWindow.xaml, ToolInstallWindow.xaml (+ ilgili .xaml.cs yalnız gerekirse)
MainWindow, App.xaml, Theme.xaml ve ViewModel dosyaları başka işçide — DOKUNMA. ViewModel'de değişiklik gerekiyorsa yapma, sonuç dosyasına yaz.

Kurallar: commit atma; `sed -i` kullanma; mevcut x:Name'leri koru; var olan her `{Binding}`/`Command=` yolu yeni XAML'de bulunmalı (kaldırdığın varsa gerekçesini yaz). Başka bir işçi aynı projeyi aynı anda derleyebilir; build dosya kilidi hatası verirse biraz bekleyip yeniden dene.

Doğrula: `dotnet build src/BoltFetch.Desktop` 0 uyarı/0 hata (MainWindow tarafındaki işçinin yarım işi nedeniyle MainWindow kaynaklı hata görürsen onu ayrıca not et, senin dosyalarından gelmediğini belirt).

Sonuç: `docs/briefs/ui-redesign-codex-sonuc.md` dosyasına yaz — değişen dosyalar, her pencerede eski→yeni binding yerleri (kaldırılan yol varsa gerekçe), x:Name değişiklikleri (olmamalı), build sonucu.
