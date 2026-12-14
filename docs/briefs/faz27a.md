# Faz 27a — seçili metin koyu temada görünmüyor (Codex, yazma)

## Hata
Yakalama onay penceresi (`CaptureConfirmWindow`) açılınca "Dosya adı" kutusu `NameBox.SelectAll()` ile seçili geliyor. Koyu temada
koyu mavi bir blok görünüyor, yazı görünmüyor; bir yere tıklayınca ad görünüyor. `ChangeUrlWindow` da açılışta `SelectAll` yapıyor.

## Kök neden
`src/BoltFetch.Desktop/Themes/Theme.xaml` (~212-215) TextBox stilinde `SelectionTextBrush` ve `SelectionOpacity=1` var.
WPF `SelectionTextBrush`'ı yalnız AppContext anahtarı `System.Windows.Controls.UseAdornerForTextboxSelectionRendering` **false** iken kullanır.
Varsayılanda seçim, metnin ÜSTÜNE adorner olarak `SelectionBrush` ile çizilir; opaklık 1 olunca (Colors.Dark: `TextControlSelectionHighlightColor` #1F3A56)
yazıyı tamamen örten opak blok olur. Açık temada da aynı şekilde örter.

## Yapılacak
1. `src/BoltFetch.Desktop/BoltFetch.Desktop.csproj`'a:
   `<ItemGroup><RuntimeHostConfigurationOption Include="System.Windows.Controls.UseAdornerForTextboxSelectionRendering" Value="false" Trimmable="false" /></ItemGroup>`
   Bunun derlenen `BoltFetch.runtimeconfig.json` `configProperties`'e düştüğünü doğrula; ayrıca
   `dotnet publish src/BoltFetch.Desktop -c Release -p:PublishProfile=win-x64 -o <scratch klasörü>` çıktısında da (tek dosya ise exe içine
   gömülü runtimeconfig) etkin olduğunu doğrula. Tek dosya yayında doğrulayamazsan, aynı anahtarı `App` sınıfının statik kurucusunda /
   `OnStartup`'ın ilk satırında `AppContext.SetSwitch(..., false)` ile de ayarla (ilk TextBox oluşmadan önce olmalı). İkisini birlikte koymak serbest.
2. Theme.xaml TextBox stilinde `SelectionBrush`'ı açıkça `{DynamicResource TextControlSelectionHighlightColor}` yap (Fluent stili başka bir şey
   veriyorsa ezilsin); `SelectionTextBrush` = `TextPrimaryBrush` kalsın; opaklık 1 kalsın. Böylece koyu: açık yazı / koyu mavi zemin,
   açık: koyu yazı / açık mavi zemin. Kontrastı kontrol et (#F2F2F2 üzerinde #1F3A56, #1B1B1B üzerinde #E8F1FB — ikisi de okunur).
3. PasswordBox (CredentialsWindow vb.) ve düzenlenebilir ComboBox için de aynı seçim görünümünü sağla (PasswordBox için stil yoksa
   `SelectionBrush`/`SelectionTextBrush`/`SelectionOpacity` setter'lı örtük stil ekle, BasedOn mevcut Fluent stiline).
4. Görsel doğrulama: ÇALIŞAN PDM'İ AÇMA/KAPATMA (kullanıcınınki çalışıyor, tek kopya). Bunun yerine geçici bir WPF spike projesi
   (scratch klasöründe, depoya ekleme) Theme.xaml + Colors.Dark/Light'ı yüklesin, içinde metin olan TextBox'ı `SelectAll` + odakla göstersin ve
   `RenderTargetBitmap` ile her tema için PNG kaydetsin; ya da bunu yapamazsan nedenini yaz. PNG'leri `docs/briefs/faz27a-koyu.png` ve
   `docs/briefs/faz27a-acik.png` olarak kaydet. Aynı AppContext anahtarını spike'ta da kullan.
5. `dotnet build` geçmeli. Commit atma.

Dokunabileceğin dosyalar: `src/BoltFetch.Desktop/BoltFetch.Desktop.csproj`, `src/BoltFetch.Desktop/Themes/Theme.xaml`,
`src/BoltFetch.Desktop/App.xaml.cs` (yalnız SetSwitch gerekirse), `docs/briefs/faz27a-*`. Başka dosyaya dokunma (`src/BoltFetch.Core`, `tests` başka işçide).
Sonunda kısa rapor: ne değişti, runtimeconfig/publish doğrulaması, PNG'ler.
