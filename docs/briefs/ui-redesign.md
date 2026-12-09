# UI yeniden tasarım — ortak brief

Amaç: `src/BoltFetch.Desktop` arayüzünü sade, ferah, Windows 11'e yakışan bir son kullanıcı arayüzüne çevirmek. **Özellik kaybı yok.** Gelişmiş özellikler menülere / sağ tık menüsüne / ayrıntı paneline / Ayarlar'a taşınır. Değişiklik çoğunlukla XAML ve stil; ViewModel'lere yalnız küçük, eklemeli değişiklik.

## Genel kurallar
- Testler `ViewModels/*.cs` ve bazı `Services/*.cs` dosyalarını derler (bkz. `tests/BoltFetch.Tests/*.csproj`). Bu dosyalarda yalnız **ekleme** yap; mevcut public üye imzasını değiştirme. `IDialogService` arayüzüne dokunma.
- `TreatWarningsAsErrors` açık. Build uyarısız geçmeli.
- `sed -i` kullanma (karışık satır sonu). Dosyaları editörle düzenle.
- Commit atma, push yapma.
- Emoji, gradyan, gölge yığını, kart yığını, "parlak" süs YOK. Sakin, nötr, tek vurgu rengi.
- TextBox, ComboBox, ScrollBar, CheckBox, RadioButton, Slider, MenuItem için **yeniden ControlTemplate yazma**; Fluent temasının kendi görünümü kullanılır (odak görseli, erişilebilirlik bozulmasın).
- Mevcut `x:Name` değerleri korunur. Kaldırılan/değişen tek isim `QueueCompletionChoice` (ComboBox menüye taşınıyor) — başka değişiklik yaparsan notlara yaz.
- Var olan her `{Binding ...}` / `Command=` yolu yeni XAML'de de bir yerde bulunmalı (yeri değişebilir). Kaldırdığın varsa gerekçesini notlara yaz.

## Tema (Adım 1 — App.xaml + Themes/Theme.xaml)
- `App.xaml`: `ThemeMode="Light"` (.NET 10'da uyarısız derlendiği doğrulandı). `Themes/Theme.xaml` ResourceDictionary olarak merge edilir. Mevcut `BoolToVis` ve `ToolButton` anahtarları kalır (ToolButton artık kullanılmasa da silinebilir; kimse kullanmıyorsa sil).
- Yazı tipi: `Segoe UI Variable Text, Segoe UI`. İkon fontu: `Segoe Fluent Icons, Segoe MDL2 Assets`.
- Boyutlar: 12 (caption), 14 (gövde), 20 (başlık). Aralık 4/8/12/16/24. Köşe yarıçapı 4.

### Sabit anahtar sözleşmesi (diğer işçiler bunları kullanır; adlar değişmez)
Fırçalar (SolidColorBrush):
| Anahtar | Renk |
|---|---|
| `TextPrimaryBrush` | #1B1B1B |
| `TextSecondaryBrush` | #5C5C5C |
| `TextTertiaryBrush` | #8A8A8A |
| `SurfaceBrush` | #FFFFFF |
| `SurfaceAltBrush` | #F9F9F9 |
| `DividerBrush` | #E5E5E5 |
| `HoverBrush` | #F3F3F3 |
| `SelectedBrush` | #E8F1FB |
| `AccentBrush` | #005FB8 |
| `AccentHoverBrush` | #0A6CC8 |
| `AccentPressedBrush` | #004C93 |
| `SuccessBrush` | #0F7B0F |
| `WarningBrush` | #9D5D00 |
| `WarningBackgroundBrush` | #FFF4CE |
| `DangerBrush` | #C42B1C |
| `DangerBackgroundBrush` | #FDE7E9 |

Diğer:
- `IconFont` (FontFamily) — `Segoe Fluent Icons, Segoe MDL2 Assets`.
- `AppFont` (FontFamily) — `Segoe UI Variable Text, Segoe UI`.
- Metin stilleri (TextBlock): `TitleText` (20, SemiBold), `SubtitleText` (16, SemiBold), `BodyText` (14), `BodyStrongText` (14, SemiBold), `CaptionText` (12, TextSecondaryBrush), `SectionHeaderText` (14 SemiBold, üst boşluk 16, alt 8), `HintText` (12, TextSecondaryBrush, Wrap).
- Düğmeler: `PrimaryButton` (AccentBrush zemin, beyaz yazı, hover/pressed/disabled durumları, Padding 16,6, MinHeight 32), `SecondaryButton` (Fluent varsayılan Button'a BasedOn; Padding 16,6, MinHeight 32), `SubtleButton` (şeffaf zemin, hover HoverBrush, kenarlıksız, Padding 10,6; içerik ikon+metin olabilir), `IconButton` (SubtleButton tabanlı, 32x32, IconFont, FontSize 16), `SubtleToggleButton` (ToggleButton, SubtleButton görünümü, IsChecked'te SelectedBrush zemin).
- `ThinProgressBar` (ProgressBar): Height 4, yuvarlak, zemin DividerBrush, dolgu AccentBrush. IsIndeterminate çalışmalı (Fluent'in kendi şablonunu BasedOn ile kullanıp yalnız yükseklik/renk ayarlamak tercih).
- `ErrorBanner` / `WarningBanner` (Border): ilgili *BackgroundBrush zemin, sol 3px kenar (DangerBrush / WarningBrush), Padding 12,8, CornerRadius 4.
- `DialogWindow` (Window stili): Background SurfaceBrush, FontFamily AppFont, FontSize 14, Foreground TextPrimaryBrush. Fluent'in Window stiline BasedOn ol (`{StaticResource {x:Type Window}}`) ki tema bozulmasın. Pencereler `Style="{StaticResource DialogWindow}"` ile kullanır.
- `DialogFooter` (Border): üst 1px DividerBrush, zemin SurfaceAltBrush, Padding 24,16 — diyaloglarda Kaydet/İptal satırı.
- `DownloadGrid` (DataGrid), `DownloadGridRow` (DataGridRow), `DownloadGridCell` (DataGridCell), `DownloadGridHeader` (DataGridColumnHeader): ızgara çizgisi yok, satır alt kenarı yok ya da çok hafif, hover HoverBrush, seçili SelectedBrush (yazı rengi TextPrimary kalır, mavi tersine çevirme yok), hücrede odak kenarı yok, başlık 12px TextSecondaryBrush, sola yaslı, Padding 12,8, alt 1px DividerBrush.
- `ContextMenu`/`MenuItem` Fluent varsayılanı kalır.

## Ana pencere (MainWindow.xaml / .xaml.cs / QueueAutomationViewModel)
Kod-arkası bağları — BOZMA:
- `Grid` adı **DataGrid** olarak kalır (code-behind `SelectedItems`, `ScrollIntoView` kullanır). `SelectionMode=Extended`, `SelectionChanged`, `MouseDoubleClick` (dosyayı açar), `PreviewKeyDown` (Delete → listeden kaldır) kalır.
- Drag/drop işleyicileri (`DragEnter/DragOver/Drop`) hem Window hem DataGrid üzerinde kalır.
- `DetailsExpander`, `DetailsScroll` (Height ile boyutlanır, `OnDetailsMouseWheel`), `DetailsSplitter` (`OnSplitterDrag`, görünürlüğü expander'ın IsExpanded'ına bağlı) kalır.
- `IsClosing` kaplaması kalır. `DockPanel IsEnabled="{Binding IsInteractive}"` kalır.

Yerleşim (yukarıdan aşağı):
1. **Araç çubuğu** (Padding 16,12; altında 1px DividerBrush):
   - Sol: `Ekle` (PrimaryButton, ikon E710 + "Ekle", AddUrlCommand). 12px boşluk. `Devam` (SubtleButton ikon E768 + metin, StartCommand), `Duraklat` (E769, PauseCommand), `Kaldır` (E74D, RemoveFromListCommand, ToolTip "Seçilenleri listeden kaldırır; dosyalar silinmez").
   - Sağ: `Ayrıntılar` SubtleToggleButton (ikon E946 + metin, IsChecked ↔ DetailsExpander.IsExpanded TwoWay), `Ayarlar` IconButton (E713, OpenSettingsCommand, ToolTip/AutomationProperties.Name "Ayarlar"), `Diğer` IconButton (E712, AutomationProperties.Name "Diğer", tıklayınca menü açar).
   - **Diğer menüsü**: Hepsini başlat (StartAllCommand), Hepsini duraklat (PauseAllCommand), ayırıcı, **Kuyruk bitince ▸** alt menü (QueueAutomation.CompletionActions'tan 4 öğe: Hiçbiri/Çık/Uyku/Kapat; seçili olan işaretli), **Küresel hız sınırı** (IsCheckable, IsChecked ↔ GlobalLimitEnabled, Header GlobalLimitText), **Zamanlayıcı…** (Ayarlar'ı Zamanlayıcı bölümünde açar — aşağıya bak), ayırıcı, Ayarlar… (OpenSettingsCommand).
   - Kuyruk bitince için `QueueAutomationViewModel`'e ekle: `[RelayCommand] void SetCompletionAction(QueueCompletionAction value) => CompletionAction = value;` ve `public string? CompletionStatusText` (None → null, diğerleri "Bitince: {Label}"; CompletionAction değişince bildir). İşaret için değer-eşitliği converter'ı (MultiBinding ya da mevcut converter deseni) kullan.
   - Zamanlayıcı… : `SettingsWindow` sınıfında `public static string? RequestedSection { get; set; }` olacak (diğer işçi yazar). MainWindow click handler'ı `SettingsWindow.RequestedSection = "Zamanlayıcı";` yapıp `OpenSettingsCommand`'ı çalıştırır.
2. **Hata bandı** (listenin üstünde, Margin 16,12,16,0): `Details.HasError` true iken görünür (Details null ise gizli — FallbackValue Collapsed). `ErrorBanner` stili; ErrorMessage (BodyStrong, DangerBrush), ErrorDetail (Caption), sağda eylem düğmesi (`Details.ErrorActionCommand`, içerik `Details.ActionLabel`, görünürlük `Details.HasAction`, SecondaryButton). RawErrorText yalnız ayrıntı panelinde.
3. **Liste** (DataGrid, stil DownloadGrid, RowHeight ~56, Margin 8,4):
   - **Ad** (Width *, MinWidth 200): iki satır — `Name` (BodyText, CharacterEllipsis, ToolTip `Tooltip`) ve altında `SizeText` (CaptionText).
   - **İlerleme** (Width 200): `ThinProgressBar` (Percent, IsIndeterminate) + yanında/altında `PercentText` (Caption). Renk: IsFailed→DangerBrush, IsPaused→TextTertiaryBrush, IsCompleted→SuccessBrush, aksi AccentBrush.
   - **Durum** (Width 140): `StatusText` (ToolTip `StatusTooltip`), IsFailed→DangerBrush, aksi TextSecondaryBrush.
   - **Hız** (Width 120, sağa yaslı): `SpeedText` (Body) ve altında `EtaText` (Caption).
   - Akış rozeti (`StreamBadge`) ve `ConnectionsText` satırdan kalkar → ayrıntı paneline.
   - **Sağ tık menüsü**: Devam, Duraklat, ayırıcı, Dosyayı aç, Klasörde göster, ayırıcı, Ayrıntılar (code-behind: `DetailsExpander.IsExpanded = true` — ContextMenu görsel ağaçta olmadığı için ElementName kullanma), Adresi değiştir…, Kimlik bilgisi…, ayırıcı, Listeden kaldır, Dosyayla birlikte sil….
   - Boş durum: ortada iki satır — "Henüz indirme yok" (SubtitleText) ve "Başlamak için Ekle'ye tıklayın ya da bir bağlantıyı buraya sürükleyin." (CaptionText).
4. **Ayrıntılar paneli** (alt; DetailsExpander **varsayılan kapalı**; başlığı sade ya da gizli — toggle araç çubuğunda; splitter ince, DividerBrush): mevcut tüm Details bağları korunur, sadece düzen: Üstte Name (SubtitleText) + yanında akış rozeti (IsStream; nötr küçük etiket: SurfaceAltBrush zemin, DividerBrush kenar, Caption yazı, ToolTip StreamBadgeTooltip) — rozet item'dan gelir; Details'ta yoksa `Details` içinde eşdeğer var mı bak, yoksa rozet için ItemDetailsViewModel'e ekleme yap (eklemeli). Sonra bölümler (`SectionHeaderText`): "Hata" (HasError iken; ErrorMessage/ErrorDetail/RawErrorText + eylem düğmesi), "Segmentler" (SegmentMapControl + SegmentCaption), "Bağlantılar ve hız" (ConnectionsSummary, ShowExcessConnectionsHint, Slider RequestedConnections, hız sınırı satırı, IsEnabled CanEditLimits), "Kaynak" (Kaynak URL, Nihai URL, Doğrulayıcı/CanResume, Sayaçlar), "Bütünlük" (Beklenen/sonuç/hesaplanan özet), en altta Adresi değiştir… / Kimlik bilgisi… (SecondaryButton). Hiç seçim yoksa DetailsHint. İki sütunlu yerleşim istersen kullan; etiket sütunu TextSecondaryBrush.
5. **Durum çubuğu** (alt, Padding 16,8, üst 1px DividerBrush, CaptionText): sol `TotalSpeedText` ("Toplam hız: {0}") · `CountsText`. Sağ, yalnız etkinken görünen göstergeler: `QueueAutomation.CompletionStatusText` (WarningBrush, ToolTip CompletionWarning), küresel sınır etkinse `GlobalLimitText`, zamanlayıcı etkinse "Zamanlayıcı açık" (VM'de karşılık var mı bak; yoksa QueueAutomationViewModel'e eklemeli `public bool ScheduleEnabled` / bildirim ekle), `PersistWarning` (DangerBrush, boşsa gizli). `CompletionWarning` (Uyku/Kapat güvenlik uyarısı) menüde saklı kalmamalı — durum çubuğunda WarningBrush ile görünür.
- Pencere: `Style="{StaticResource DialogWindow}"` ya da eşdeğeri; MinWidth 760, MinHeight 420; zemin SurfaceBrush.

## Ayarlar ve diyaloglar (SettingsWindow, AddUrlWindow, CredentialsWindow, ChangeUrlWindow, CompletionWindow, PowerCountdownWindow, ToolInstallWindow)
- Hepsi `DialogWindow` stilini kullanır; iç Margin 24; düğme satırı `DialogFooter` içinde sağa yaslı; birincil eylem `PrimaryButton`, iptal `SecondaryButton`. Sabit renk kodlarını (#B45309, #B91C1C, #6B7280, #DBEAFE...) tema fırçalarıyla değiştir.
- **SettingsWindow**: TabControl yerine sol gezinmeli düzen (TabControl `TabStripPlacement="Left"` + yerel sade sekme stili kabul: seçili sekmede sol 3px AccentBrush çizgisi ve SelectedBrush zemin; ya da ListBox+içerik). Bölümler:
  1. **Genel**: Varsayılan klasör (+Gözat), "Kategorilere göre klasörle" onay kutusu + "Kategori klasörleri" Expander (kapalı; tablo içinde), Windows ile başlat, Pano yakalama, İndirme bitince pencere göster (+ ipucu).
  2. **Bağlantı**: "Yeni indirmeler için" alt başlığı: Bağlantı sayısı, HTTP sürümü, User-Agent (+ipucu), SHA-256 onay kutusu. "Hemen uygulanır" alt başlığı: Eşzamanlı indirme, Host bütçesi, Küresel hız sınırı. "Proxy" alt başlığı: mevcut proxy bölümü (ProxyPasswordBox adı korunur, CredentialsWarning).
  3. **Medya araçları**: ffmpeg ve yt-dlp grupları (tüm düğmeler ve durum metinleri).
  4. **Zamanlayıcı**: mevcut içerik, `DataContext="{Binding Schedule}"`, `ScheduleStartBox`, `ScheduleStopBox` adları korunur.
  5. **Tarayıcı**: Visibility `HasBrowserIntegration`.
  - İpuçları ve "mevcut indirmeleri etkilemez / çalışan indirmeleri de etkiler" bilgisi HintText olarak korunur.
  - `ErrorText` alt satırda DangerBrush; Kaydet (PrimaryButton, IsDefault) / İptal.
  - `public static string? RequestedSection { get; set; }` ekle (SettingsWindow.xaml.cs): ctor/Loaded'da değer başlığı eşleşen sekmeyi seç, sonra null yap.
  - Pencere yüksekliği: SizeToContent yerine sabit makul boyut (ör. 760x560, MinHeight 420) — sol gezinmeli düzende içerik ScrollViewer ile kayar.
- **AddUrlWindow**: Üstte URL kutusu (UrlBox, büyük, etiket "Bağlantılar", ipucu "Her satıra bir bağlantı"), InputWarning; Hedef klasör + Gözat; Ön izleme alanı (kenarlıklı kart değil, SurfaceAltBrush zeminli sade alan; YouTube/HLS rozetleri nötr etiket, kalite seçimleri, yt-dlp/ffmpeg kur düğmeleri, YouTubeNotice, CredentialError, CategorySuggestion, ResumeWarning hepsi görünür kalır); "Gelişmiş seçenekler" Expander (kapalı): Dosya adı, SHA-256, kimlik bilgisi/başlık alanları (adlar korunur). `HashWarning` Expander'ın DIŞINDA da görünmeli (ör. ön izleme altında) ya da uyarı varken Expander açık olmalı. Hemen başlat / Kuyruğa ekle radyo düğmeleri; footer'da Ekle (PrimaryButton, **IsDefault="False" kalır** — URL kutusu çok satırlı) / İptal.
- **Credentials/ChangeUrl/Completion/PowerCountdown/ToolInstall**: yapı aynı kalır, yalnız stil, boşluk, tipografi, renkler. Adlar korunur. Completion `WindowStyle="ToolWindow"` vb. pencere davranışları değişmez.
