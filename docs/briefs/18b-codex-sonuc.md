# Faz 18b — Kimlik bilgisi ve başlık girişi

Ekle penceresinde Basic, Cookie ve ek HTTP başlıkları girilebiliyor. Ön izleme ile indirme aynı kimlik bilgilerini kullanıyor. Tarayıcıdan yakalanan Cookie ve Referer aynı kökende korunuyor. Kullanıcının girdiği Cookie ve Referer ilgili yakalama değerine öncelik veriyor.

Kimlik bilgisi penceresi bağlam menüsünden, ayrıntı panelinden ve 401 hata eyleminden açılıyor. Kayıtlı Basic kullanıcı adı ile Cookie ve parola durumları gösteriliyor. Kullanıcı adı tek başına değiştirildiğinde mevcut Basic parolasının baytları korunuyor. Kayıttan sonra varsayılan seçenek başarısız indirmeyi yeniden deniyor veya duraklatılmış indirmeyi sürdürüyor.

Kuyruk güncellemesi kilit altında birleştiriliyor. Değiştirilmeyen alanlar ve proxy ayarı korunuyor. Saklama, mevcut `ProtectedSecrets` yolundan DPAPI ile yapılıyor.

## Değişen dosyalar

| Dizin | Dosyalar |
| --- | --- |
| `src/BoltFetch.Core/Queue` | `CredentialModels.cs`, `DownloadManager.Credentials.cs` |
| `src/BoltFetch.Desktop` | `AddUrlWindow.xaml(.cs)`, `CredentialsWindow.xaml(.cs)`, `MainWindow.xaml` |
| `src/BoltFetch.Desktop/Services` | `IDialogService.cs`, `WpfDialogService.cs` |
| `src/BoltFetch.Desktop/ViewModels` | `AddUrlViewModel.cs`, `CredentialsViewModel.cs`, `MainViewModel.cs`, `MainViewModel.SuggestedActions.cs` |
| `tests/BoltFetch.Tests` | `Phase18bTests.cs`, `BoltFetch.Tests.csproj`, `TestServer/MockDownloadServer.cs`, `TestServer/MockServerOptions.cs` |
| `docs` | `kontrol-listesi.md`, `briefs/18b-codex-sonuc.md` |

## Doğrulama

- Standart `dotnet build BoltFetch.sln -warnaserror` ve `dotnet test` komutları, sandbox Windows SDK dizinine erişimi engellediği için `MSB4184` verdi. Otomatik izin istekleri reddedildi.
- `--no-restore '-p:TargetPlatformMoniker=Windows%2cVersion=7.0'` ile çözüm derlemesi 0 uyarı ve 0 hatayla tamamlandı. Core için trim veya AOT uyarısı çıkmadı.
- Tam test koşusunda 872 testten 857’si geçti. Faz 18a raporunda da görülen PKCS#12 yükleme hatası, 14 HTTP/2 testi ve 1 HTTPS proxy testini durdurdu. Son değişikliklerden sonra Faz 18b, Faz 18a masaüstü görünüm modeli ve güvenlik filtreleriyle 92/92 test geçti.
- CLI gerileme ölçümünde HEAD ve Faz 18b Core değişiklikleri aynı .NET çalışma zamanı ile Release olarak derlendi. Dört yerel senaryoda beşer ölçümün tümü SHA-256 doğrulamasından geçti. Medyanlar, taban → aday olarak, `perconn2m` 6.922 → 6.846 ms, `tiny` 262 → 272 ms, `slow1of3` 421 → 358 ms, `max2` 568 → 525 ms. WMI erişimi engellendiği için geçici ölçüm kopyasında makine bilgileri WMI kullanılmadan toplandı. [Gerileme ölçümü özeti](../../obj/Phase18bBench-fbb8c5db/results/18b-reg-20261208-100856/summary.md)
- Gerçek WPF oturumu elle doğrulanmadı. [Elle kontrol adımları](../kontrol-listesi.md#faz-18b--kimlik-bilgisi-ve-başlıklar)
