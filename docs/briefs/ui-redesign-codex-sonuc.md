# Ayarlar ve diyaloglar yeniden tasarım sonucu

## Değişen dosyalar ve bağlamaların yerleri

Aşağıdaki kaynak dosyalar `src/BoltFetch.Desktop` altında. Mevcut bağlama, komut ve `x:Name` değerleri pencere bazında tekrar sayılarıyla karşılaştırıldı. Kaldırılan bağlama veya komut yolu yok.

### SettingsWindow.xaml ve SettingsWindow.xaml.cs

| Eski konum | Yeni konum | Bağlama ve komut yolları |
| --- | --- | --- |
| Genel sekmesindeki yeni indirmeler grubunun klasör satırı | Genel → Varsayılan klasör | `DefaultFolder`, `BrowseFolderCommand` |
| Genel → İndirme kategorileri | Genel → Onay kutusu ve kapalı başlayan Kategori klasörleri | `CategorizeDownloads`, `Categories`, satırlarda `Name`, `Extensions` |
| Genel → Windows ile bütünleşme | Genel → Kategori klasörlerinin altı | `StartWithWindows`, `MonitorClipboard`, `ShowCompletionDialog` |
| Genel → Yeni eklenen indirmeler için | Bağlantı → Yeni indirmeler için | `DefaultConnections`, `HttpVersionIndex`, `IsHttp3Available`, `Http3Tooltip`, `UserAgent`, `DefaultUserAgent`, `ComputeHash` |
| Genel → Hemen uygulananlar | Bağlantı → Hemen uygulanır | `MaxConcurrent`, `HostBudget`, `GlobalLimitEnabled`, `GlobalLimitValue`, `GlobalLimitUnit` |
| Genel → Yeni eklenen indirmeler içindeki proxy | Bağlantı → Proxy | `ProxyModeIndex`, `IsManualProxy`, `ProxyAddress`, `ProxyUser`, `CredentialsWarning`. Parola hâlâ `ProxyPasswordBox` ve `OnProxyPasswordChanged` üzerinden güncelleniyor. |
| Genel → ffmpeg ve yt-dlp grupları | Medya araçları → ffmpeg ve yt-dlp | `FfmpegPath`, `FfmpegStatus`, `BrowseFfmpegCommand`, `InstallFfmpegCommand`, `YtDlpPath`, `YtDlpStatus`, `BrowseYtDlpCommand`, `InstallYtDlpCommand`, `CheckYtDlpVersionCommand`, `UpdateYtDlpCommand` |
| Üstteki Zamanlayıcı sekmesi | Soldaki Zamanlayıcı bölümü | `Schedule` veri bağlamı, `Enabled`, `Start`, `Stop`, `Days`, gün şablonunda `Label` ve `Selected`, `PreventSleep`. Saat etiketlerinin hedefleri korundu. |
| Genel → Tarayıcı entegrasyonu grubu | Tarayıcı sekmesi | `HasBrowserIntegration` görünürlüğü sekmeye taşındı ve bağlama çözülene kadar sekme gizli. `BrowserStatus`, `RegisterBrowserCommand`, `UnregisterBrowserCommand` içerikte. |
| Sekmelerin altındaki hata ve düğmeler | Gezinme ve içeriğin altındaki hata satırı ve sabit alt eylem alanı | `ErrorText`, `SaveCommand` |

Sol gezinme `TabControl` ile çalışıyor. Pencere 760 × 560 DIP, asgari boyutu 560 × 420 DIP. Yapıcı, genişliği çalışma alanına göre sınırlar. `RequestedSection` görünür ve başlığı eşleşen sekmeyi açar ve bir kez tüketilir. Varsayılan bölüm Genel.

### AddUrlWindow.xaml

| Eski konum | Yeni konum | Bağlama ve komut yolları |
| --- | --- | --- |
| Formun URL ve hedef klasör satırları | Bağlantılar kutusu, altındaki uyarı ve hedef klasör satırı | `UrlText`, `InputWarning`, `TargetFolder`, `BrowseFolderCommand`. Bağlantılar etiketi `UrlBox` hedefini kullanır. |
| Kimlik bilgisi bölümünün altındaki kenarlıklı ön izleme | Hedef klasörün altındaki nötr ön izleme alanı | `IsProbing`, `PreviewText`, `IsHeightStream`, `StreamLabel`, `Variants`, `SelectedVariant`, `IsYouTube`, `YouTubeChoices`, `SelectedYouTubeChoice`, `YtDlpMissing`, `InstallYtDlpCommand`, `FfmpegMissing`, `InstallFfmpegCommand`, `YouTubeNotice`, `CredentialError`, `CategorySuggestion`, `ResumeWarning` |
| Formdaki dosya adı ve SHA-256 satırları ile kimlik bilgisi bölümü | Kapalı başlayan Gelişmiş seçenekler | `CanEditName`, `FileName`, `CanEditHash`, `ExpectedHash`, `BasicUser`, `Cookie`, `OtherHeaders`, `IsBatch`. Etiketlerin denetim hedefleri ve parola olayı korundu. |
| SHA-256 alanının altındaki uyarı | Ön izlemenin altında, Gelişmiş seçenekler dışında | `HashWarning` |
| Formun altındaki başlatma tercihi ve düğmeler | İçerik sonunda başlatma tercihi ve sabit alt eylem alanı | İki radyo düğmesinde `StartImmediately`, Ekle düğmesinde `AddCommand`. `IsDefault="False"` korundu. |

### Diğer pencereler

| Dosya | Eski → yeni konum | Bağlama ve komut yolları |
| --- | --- | --- |
| `CredentialsWindow.xaml` | Kaydırılabilir form → aynı kaydırılabilir form. Form içi düğmeler → sabit alt eylem alanı. | Formda `FileName`, `BasicUser`, `ClearAuthorization`, `PasswordHint`, `Cookie`, `ClearCookie`, `CookieHint`, `OtherHeaders`, `Error`, `ResumeImmediately` ve etiket hedefleri. Alt alanda `SaveCommand`. |
| `ChangeUrlWindow.xaml` | Adres ve durum formu → aynı form. Form içi eylemler → satıra sığmadığında sarılan alt eylem alanı. | Formda `FileName`, `CurrentUrl`, `NewUrl`, `CanEdit`, `CaptureMessage`, `Message`, `IsBusy`, `ResumeImmediately`, `IsApplied` ve etiket hedefleri. Alt alanda `WaitForCaptureCommand`, `CheckCommand`, `ForceResumeCommand`, `RestartDownloadCommand`, `CanForceResume`, `CanRestart`, `IsApplied`. Tamam ve İptal olayları korundu. |
| `CompletionWindow.xaml` | Başlık, ileri/geri, dosya bilgileri, uyarı ve onay kutusu → aynı içerik sırası. İçerikteki düğmeler → alt eylem alanı. | İçerikte `Current.Name`, `HasMultiple`, `PreviousCommand`, `CounterText`, `NextCommand`, `Current.SizeText`, `Current.FullPath`, `HasDuration`, `Current.DurationText`, `HasSpeed`, `Current.SpeedText`, `Warning`, `DontShowAgain`. Alt alanda `OpenCommand`, `RevealCommand`, `CloseCommand`. ToolWindow ve açılış davranışı korundu. |
| `PowerCountdownWindow.xaml` | Geri sayım mesajı ve sayaç → aynı içerik. İçerikteki İptal → alt eylem alanı. | `CountdownMessage`, `RemainingSeconds`, İptal düğmesi ve Escape için `CancelCountdownCommand`. |
| `ToolInstallWindow.xaml` | Başlık ve kurulum ilerlemesi → aynı konum, ince ilerleme çubuğu. İçerikteki İptal → alt eylem alanı. | `Title`, `StatusText`, `Percent`, `IsIndeterminate`, `CancelCommand`. |

## Adlar ve yerel stiller

- Mevcut `x:Name` değerleri aynen korundu. Ayarlar’a bölüm seçimi için `Sections`, şablonda içerik sunucusu ve seçim göstergesi için `PART_SelectedContentHost` ve `NavigationBackground` eklendi.
- Ayarlar’da `SettingsNavigation`, `SettingsNavigationItem` ve ortak `HintText` stilinden türeyen `SettingsHint` yerel. Bağlantı ekleme penceresinde nötr ön izleme rozetleri için yerel `PreviewBadge` var. Mevcut görünürlük koşullarını taşıyan yerel stiller gerektiğinde ortak stillerden türetildi.
- Yedi pencere ortak `DialogWindow` ve `DialogFooter` stillerini kullanıyor. Kod-arkasında yalnız `SettingsWindow.xaml.cs` değişti. ViewModel değişikliği gerekmedi.

## Doğrulama

- `dotnet build src/BoltFetch.Desktop --no-restore -p:TargetPlatformDisplayName=Windows` başarılı, **0 uyarı ve 0 hata**. İlk denemede Windows SDK görünen adı keşfinde profil dizinine erişim hatası oluştu ve yetki isteği işlenemedi. Geri yükleme denemesinde kullanıcıya ait NuGet yapılandırması da erişim hatası verdi. Son derleme mevcut paket geri yüklemesini kullandı. Geçici DLL kilidi kalktıktan sonra yeniden çalıştırıldı. MainWindow kaynaklı hata görülmedi.
- Derlenmiş WPF pencereleri bir STA iş parçacığında ekrana açmadan oluşturulup yerleşimleri ölçüldü. Yedi pencerenin ortak stilleri, Zamanlayıcı’nın doğrudan seçilmesi, isteğin bir kez tüketilmesi, varsayılan Genel sekmesi, tarayıcı sekmesinin koşullu görünürlüğü, kapalı genişleticiler, SHA-256 uyarısının görünürlüğü, URL kutusunun çok satırlı davranışı ve Completion pencere bayrakları doğrulandı.
- `git diff --check` temiz.
