# REVIEW — Faz 8 (revize 1) — ✅ Kapatıldı (`82f59e4`)

İnceleme: REVİZE. Kaynak: çalışma ağacındaki Faz 8 (Queue/*, QueueTests.cs; commit edilmedi), `inceleyici` raporu + Opus kontrolü. Build temiz, 378 test 3/3 yeşil. Kilit sırası, olayların kilit dışı teslimi, bütçe iadesi, Pausing semantiği, DPAPI interop ve AOT uyumu doğru bulundu. Aşağıdakiler düzeltilmeden onay yok; her madde için test ekle (aksi belirtilmedikçe).

## Önemli
1. **Aynı URL + aynı klasör → iki öğe tek .part'ı paylaşıyor (veri kaybı).** `DownloadManager.cs:195-256` (Add), `Run.cs:64-66`, `Run.cs:236-259` (DeleteItemFiles), `Run.cs:81-99` (DiscardCorruptJournal). Senaryo: A Paused (`FinalPath=X`, journal Url=U); aynı U aynı klasöre B eklenir → motor `AcquireTarget` X'i kabul eder, B A'nın .part'ını devralır → ikisi aynı FinalPath; `RemoveAsync(A, true)` B'nin verisini siler; ikisi aynı anda çalışırsa `DownloadInProgress`; B bitince A `X (1)`'e kayar.
   Düzeltme:
   - `Add`: terminal olmayan (Completed/Cancelled dışı) öğede aynı `Url.AbsoluteUri` + aynı `Path.GetFullPath(TargetFolder)` (OrdinalIgnoreCase) varsa **mevcut öğeyi döndür** (yeni öğe oluşturma; çağıran bunun mevcut öğe olduğunu anlayabilsin, ör. `AddResult` ya da belgelenmiş "aynı Id döner").
   - Yüklemede/zamanlayıcıda: aynı `FinalPath`'i (GetFullPath, OrdinalIgnoreCase) paylaşan iki öğe aynı anda başlatılmaz.
   - `DeleteItemFiles` ve `DiscardCorruptJournal`: başka bir öğe aynı `FinalPath`'e başvuruyorsa silme. Ayrıca `deleteFiles` yalnız kilit altında journal `Ok` ve `meta.Url == item.Url.AbsoluteUri` iken ya da journal yokken siler; başka URL'nin journal'ı varsa dokunmaz.
   - Test: A Paused + aynı URL tekrar Add → aynı öğe; elle aynı FinalPath'li iki öğe içeren kuyruk dosyası → biri dosyayla silinince diğerinin .part'ı kalıyor.
2. **`PauseAsync` NRE (Remove penceresi).** `DownloadManager.cs:301-307` + `Run.cs:201-202`: Remove niyetiyle Finish sonrası durum `Pausing`, `e.Run=null`; o arada `PauseAsync` → `e.Run!` NRE. Düzeltme: `case Pausing when e.Run is { } r`, aksi `InvalidState`; tercihen Remove niyetli öğe "kaldırılıyor" diye işaretlenip tüm public çağrılarda filtrelensin.
3. **`Finish` tamamlanmayı garanti etmiyor.** `Run.cs:171-230`: `e.Run=null`, `Cts.Dispose()`, `Done.TrySetResult()` `try/finally` dışında; arada istisna → Pause/Cancel/Remove/Dispose sonsuza kadar bekler, yuva dolu kalır. `finally` içine al.
4. **Kuyruk dosyası rename öncesi diske flush edilmiyor.** `Persistence.cs:111-112`: elektrik kesintisinde `queue.json` 0 bayt → açılışta `.bad-` → tüm kuyruk kaybı. tmp'yi `FileStream` ile yaz, `Flush(flushToDisk: true)`, sonra `File.Move`. (Test gerekmez.)
5. **`queue.json` içinde null öğe kurucuyu çökertiyor.** `Persistence.cs:187-193`: `{"FormatVersion":1,"Items":[null]}` → NRE. `persisted is null` → `FormatException`; bad-item testine `[null]` ekle. Genel kural: yüklemede IOException dışındaki her beklenmeyen istisna bozuk dosya yoluna düşsün.

## Küçük (hepsi yapılacak)
6. **`FinalPath` doğrulanmıyor** (`Persistence.cs:222`): yüklemede `GetFullPath(FinalPath)` `GetFullPath(TargetFolder)` altında değilse `null`. Test: dışarıyı gösteren FinalPath → null, silme dışarıya dokunmuyor.
7. **`Redact` dar** (`Run.cs:233-234`): `ErrorMessage` saklanmadan önce `SecretPayload`'daki tüm boş olmayan değerler (başlık değerleri, cookie, proxy kullanıcı/parola) maskelensin.
8. **URL userinfo saklanıyor ama kullanılmıyor** (`DownloadManager.cs:208-218`). Karar: `Add`'de **reddet** (`ArgumentException`: "URL içinde kullanıcı adı/parola desteklenmiyor; Authorization başlığı kullanın"). Saklama kodunu kaldır. Test.
9. **İptal/kaldırma niyeti + motor hatası = Failed** (`Run.cs:194-221`): niyet Cancel/Remove ise sonuç her durumda Cancelled/kaldırıldı; niyet Pause ise `RemoteFileChanged` ve `HashMismatch` Failed kalır, diğer hatalar Paused (ErrorMessage öğede görünsün).
10. **Dispose sonrası değiştiriciler çalışıyor** (Add, Resume, Retry, Move, SetConnections, SetMaxSpeed, SetCredentials, CancelAsync): `_disposing` sonrası `ObjectDisposedException`. İkinci eşzamanlı `DisposeAsync` aynı dispose görevini beklesin (`DownloadManager.cs:660-666`).
11. **Düz metin tamponlar** (`Persistence.cs:39`, `260`): `ApplySecrets`/`Restore`'daki düz JSON byte dizileri kullanım sonrası `CryptographicOperations.ZeroMemory`. (`Entry.Secrets` bellekte düz kalabilir.) Test gerekmez.
12. **`ItemProgress` sıralı kuyruğun dışında** (`Run.cs:168`): XML yorumda belgele ("terminal/Paused ItemChanged sonrası geç ItemProgress gelebilir; tüketici aktif olmayan öğenin ilerlemesini yok saymalı"). İsteğe bağlı: `ItemProgressEventArgs`'a çalıştırma sayacı.
13. **`Add` null `Headers`** (`DownloadManager.cs:213`): null → boş liste; test.

## Testler
14. **Hızlı duraklat/devam testi** (`QueueTests.cs:~310`): indirme 20 turdan önce bitebiliyor, duraklatmaların çoğu probe/Starting'e denk geliyor. Öğeye düşük hız sınırı ver (20 tur bitmeden tamamlanamasın), en az 5 turun `Downloading` durumundayken duraklatıldığını sayaçla doğrula; sonra sınırı kaldırıp tamamlanmayı bekle. Toplam test süresini artırma, mümkünse azalt (Queue testleri şu an ~2 dk).

## Plan notuna (Opus yazacak; uygulayıcıda iş yok)
- Host bütçesi çalışırken düşürülürse uçuştaki bağlantılar kesilmez (geçici aşım); HTTP/2'de bütçe TCP bağlantısı değil akış sayısını sınırlar.
