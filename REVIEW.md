# REVIEW — Faz 7 (revize 1) — ✅ Kapatıldı (`2a5c2f0`)

İnceleme: REVİZE. Kaynak: çalışma ağacındaki Faz 7 değişiklikleri (commit edilmedi). Genel yapı iyi; aşağıdakiler düzeltilmeden onay yok. Her madde için mümkünse test ekle.

## Önemli
1. **Satır sonları (20 dosya):** Değiştirilen tüm dosyalar LF → CRLF'e çevrilmiş (`git diff --stat` 3970+/3541-, gerçek değişiklik `--ignore-cr-at-eol` ile 528+/99-). Depodaki biçim LF. Tüm değişen ve yeni dosyaları LF'e geri çevir; `git diff --stat` yalnız gerçek satırları göstermeli. Gerekirse `.gitattributes` (`* text=auto eol=lf`) ekle — ama bu dosyanın kendisi de LF olsun ve mevcut dosyaları yeniden normalize etmesin (yalnız `git add --renormalize` sonrası diff boş çıkıyorsa ekle).
2. **ConcurrencyGate.SetUserLimit (~27-40):** Kullanıcı sınırı her çağrıda uyarlamalı sınırı da o değere çekiyor. Düşürmede bu yanlış: 429 nedeniyle `Limit=2` iken kullanıcı 8→6 yaparsa sınır 6'ya fırlar ve sunucu yeniden sınırlar. Kural:
   - Değer düşüyorsa (`clamped < _userLimit`): `_limit = Math.Min(_limit, clamped)`.
   - Değer artıyorsa: açık kullanıcı isteği; `_limit = clamped` kalabilir (429 gelirse denetleyici yeniden düşürür). Bu kararı XML yorumda yaz.
   - Değişmiyorsa (`clamped == _userLimit`): hiçbir şey değişmez (kaydırıcı aynı değeri tekrar gönderirse uyarlamalı düşüş sıfırlanmamalı).
   Test: 429 ile sınır 2'ye düşmüşken `SetConnections(6)` (önceki 8) → `CurrentConnectionLimit` 2 kalır; `SetConnections(8)` tekrarı → değişmez.
3. **Kararsız test:** `DownloadEngineTests.LowMaxSpeed_WithManyWorkers_IsNotMistakenForStall` tam suitte başarısız oldu (incelemede 1/1 tam çalıştırma; tek başına 3/3 geçiyor). Faz 7 öncesinde kararlıydı. Nedenini bul (büyük olasılıkla yeni yük/zaman duyarlı testlerle eşzamanlılık veya yeni kova davranışı: `--max-speed` artık 0 token ile başlıyor, ilk bayt gecikmesi StallTimeout'a yaklaşıyor olabilir). Davranışı düzelt (ör. sınırlı kovaya geçişte ve başlangıçta küçük bir başlangıç patlaması: `MinBurstBytes`) ya da test toleransını gerekçesiyle genişlet. Tam suiti en az 5 kez üst üste yeşil çalıştır ve raporla.
4. **DownloadControl tekil kullanım koruması geç (DownloadEngine.cs ~40 / DownloadControl.Attach):** Aynı control ikinci bir indirmeye verilirse hata `.part`/journal oluştuktan ve `TargetSelected` tetiklendikten sonra geliyor, diskte artık dosya kalıyor. Korumayı `DownloadAsync` girişine al (probe'dan önce, ağa çıkmadan): `control.TryBeginUse()` → değilse `InvalidOperationException`; `finally` içinde bırak. Attach yalnız gate/kova bağlasın. Test: aynı control ile ikinci eşzamanlı `DownloadAsync` → hemen hata, hedef klasörde yeni dosya yok.

## Küçük
5. **README/CLI:** `--max-speed` başlangıç patlamasının kalkması kullanıcıya görünen bir değişiklik; madde 3'teki karara göre davranışı README'de bir cümleyle belirt (değişmediyse gerek yok).
6. **SharedTokenBucket.SetRate (~68):** `_changed` CTS'leri hiç dispose edilmiyor; uzun süreli küresel kovada kaydırıcı çok oynatılırsa birikir. Eski CTS'i, iptal sonrası bekleyenler kendi linked kaynaklarını dispose ettiği için güvenle dispose edebilirsin; ya da yorumdaki gerekçeyi koru ama `CancellationTokenSource` yerine her değişimde yeni `TaskCompletionSource` sinyali kullan (DownloadSession.WorkChanged gibi). Hangisini seçtiğini raporla.
