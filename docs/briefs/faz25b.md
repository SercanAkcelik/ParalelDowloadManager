# Brief: Faz 25b — eşzamanlı ad seçiminde `.part.lock` paylaşım hatası

Görünen ad PDM; kod adı BoltFetch. Commit atma.

## Sorun
Aynı klasörde iki indirme hedef adını aynı anda seçerse, ikincisi `data.bin.part.lock` üzerinde `IOException`
(paylaşım ihlali) ile **Failed** düşüyor. Beklenen: kilit başkasındaysa motor o adayı dolu sayıp sıradaki adaya
("ad (1).ext") geçmeli; aynı URL'nin journal'ıysa bugünkü gibi `DownloadInProgress`. Faz 25 öncesinden beri var.
İlgili: `src/BoltFetch.Core/Engine/DownloadEngine.cs` ~:756–840 (aday döngüsü, `ResumeJournal.Acquire` ve
`catch (BoltFetchException) when DownloadInProgress`), `ResumeJournal.Acquire` (Core/Storage altında).
Ayrıca Faz 25 testi `Two_overwrites_of_the_same_file_only_one_replaces_it` (tests/BoltFetch.Tests/Phase25Tests.cs)
bu yarışı önlemek için ikinci öğeyi geç başlatıyor; düzeltmeden sonra bu geçici önlemi kaldırıp eşzamanlı başlatmayı dene.

## İstek
1. Kilit alma sırasında oluşan paylaşım ihlali (HRESULT 0x80070020 / 0x80070021 ya da `Acquire` içindeki eşdeğeri)
   `DownloadInProgress` olarak sınıflansın — tek bir yerde (`ResumeJournal.Acquire`), motorun aday döngüsü değişmeden
   doğru dala düşsün. Kilit dosyası başka bir sebeple açılamıyorsa (izin, yol) bugünkü hata korunsun.
2. Kilit alındıktan sonra yanlış hata yok: "kilitli adayın journal'ı farklı URL'yse sıradaki aday" davranışı aynı kalsın.
3. Test (yeni `tests/BoltFetch.Tests/Phase25bTests.cs`): aynı klasör + aynı dosya adı, farklı URL'li iki indirme aynı anda
   (Task'larla, bir kapıyla senkron) başlar → ikisi de tamamlanır, biri `ad.ext`, öteki `ad (1).ext`, hash'ler doğru.
   Aynı URL + aynı klasör iki `DownloadEngine` çağrısı → ikincisi `DownloadInProgress`, `.part`'a dokunmaz. Testi
   en az 20 tekrarla (döngü) çalıştırıp kararlılığını göster. Phase25 testindeki geçici önlemi kaldır, test geçsin.
- Dokunulabilecek dosyalar: Core/Storage/ResumeJournal*.cs, gerekirse Core/Engine/DownloadEngine.cs (yalnız aday döngüsü),
  tests/BoltFetch.Tests/Phase25bTests.cs, tests/BoltFetch.Tests/Phase25Tests.cs (yalnız o geçici önlem).
- Testler WPF/exe başlatmaz, arka planda yakalanmamış istisna bırakmaz.
- Sonunda `dotnet build` (0 uyarı) + `dotnet test --filter "FullyQualifiedName~Phase25|FullyQualifiedName~ResumeJournal|FullyQualifiedName~Resume"`;
  özet satırları. Değişen dosyalar + kısa not.
