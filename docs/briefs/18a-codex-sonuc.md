# Faz 18a Bölüm B uygulama raporu

Duraklatılmış veya başarısız indirmelerde “Adresi değiştir…” komutu bağlam menüsünden ve ayrıntı panelinden açılıyor. Diyalog uyumlu adreste korunan ilerlemeyi gösteriyor, doğrulayıcı uyuşmazlığında kullanıcıya devam veya yeniden başlatma seçeneği sunuyor ve boyut ya da devam desteği uyuşmazlığında yalnız yeniden başlatmaya izin veriyor. Başarılı uygulamadan sonra “Hemen devam et” seçiliyken Tamam düğmesi indirmeyi başlatıyor.

Masaüstü ve uzantı yakalama kipleri iki dakika ve tek istekle sınırlı. Masaüstündeki etkin bekleme, eşleşen olağan isteği veya açıkça güncelleme olarak işaretlenen isteği yakalıyor. Açık bekleme yokken güncelleme isteği yalnız tek eşleşmede diyalog açıyor. Uzantıdaki tek kullanımlık mod, bir sonraki uygun HTTP(S) indirmesi için otomatik yakalama filtresini geçici olarak geçersiz kılıyor. Yakalanan kimlik bilgileri, adres kutusu değişmemişse Core’a yakalama kaynağıyla birlikte iletiliyor.

## Değişen dosyalar

| Dizin | Dosyalar |
| --- | --- |
| `src/BoltFetch.Desktop/` | `App.xaml.cs`, `MainWindow.xaml`, `ChangeUrlWindow.xaml`, `ChangeUrlWindow.xaml.cs` |
| `src/BoltFetch.Desktop/Services/` | `IChangeUrlDialogService.cs`, `WpfDialogService.cs` |
| `src/BoltFetch.Desktop/ViewModels/` | `AddUrlViewModel.cs`, `DownloadItemViewModel.cs`, `MainViewModel.cs` |
| `src/BoltFetch.Core/Ipc/` | `CaptureOptions.cs`, `IpcProtocol.cs`, `NativeCaptureMetadata.cs` |
| `src/BoltFetch.NativeHost/` | `Program.cs`, `PipeHostBackend.cs` |
| `extension/` | `background.js`, `popup.html`, `popup.js`, `settings.js` |
| `tests/BoltFetch.Tests/` | `IpcTests.cs`, `Phase18aUiTests.cs` |
| `docs/` | `kontrol-listesi.md`, `briefs/18a-codex-sonuc.md` |

Test projesindeki mevcut kaynak bağlantısı `AddUrlViewModel.cs` dosyasını derlediği için `ChangeUrlViewModel` bu dosyada ayrı sınıf olarak yer alıyor. NativeHost, yeni alanları girişte ayrıştırıyor ve temel alanların doğrulanmasıyla teslimatı mevcut native oturuma bırakıyor. Bu seçimler, brief’te belirtilen dosya kapsamına uyuyor.

## Doğrulama

- İstenen `dotnet build BoltFetch.sln -warnaserror` ve `dotnet test` komutları çalıştırıldı. Her ikisi de Windows SDK dizinine erişim engeli nedeniyle `MSB4184` ile durdu. İzinli yeniden çalıştırma isteği araç tarafından reddedildi.
- `dotnet build BoltFetch.sln -warnaserror --no-restore '-p:TargetPlatformMoniker=Windows%2cVersion=7.0' '-p:BaseOutputPath=bin/Phase18aBuild/'` 0 uyarı ve 0 hatayla tamamlandı.
- `dotnet test --no-restore '-p:TargetPlatformMoniker=Windows%2cVersion=7.0' '-p:BaseOutputPath=bin/Phase18a/'` ile tam paket çalıştı. 824 testin 809’u geçti, 15’i başarısız oldu. Başarısız olan 14 HTTP/2 testi ve 1 HTTPS proxy testi ayrı çalıştırıldığında da test sunucusunun PKCS#12 sertifikası yüklenirken aynı `CryptographicException` hatasını verdi.
- Bölüm B için eklenen 41 testin 24’ü ViewModel, 17’si IPC ve native alan doğrulaması testi. 41’i de geçti. IPC, pipe ve Faz 13a testleriyle birlikte ilgili filtrede 172 test geçti.
- Üç uzantı betiği `node --check` denetiminden geçti. MV3 servis çalışanı taklidinde kapalı kip, tek kullanımlık eşzamanlı yakalama, iki dakikalık zaman aşımı ve duraklatma hatası denendi. NativeHost sürecinde üç geçersiz çerçeve senaryosunun değeri yansıtmayan hata yanıtları doğrulandı.
- NativeHost `win-x64` NativeAOT yayını, Visual Studio x64 araç ortamı açıkken tamamlandı. Yayımlanan çalıştırılabilir dosyada geçersiz `refresh`, geçersiz `size`, geçersiz URL ve yetkisiz uzantı kökeni için dört çerçeveli ret yanıtı doğrulandı.

## Doğrulanamayanlar

- Gerçek WPF oturumunda pencere etkileşimleri ve Chrome/Edge ile kayıtlı NativeHost üzerinden uçtan uca yakalama elle denenmedi. Adımlar [kontrol listesinde](../kontrol-listesi.md#faz-18a--adresi-değiştir) yer alıyor.
