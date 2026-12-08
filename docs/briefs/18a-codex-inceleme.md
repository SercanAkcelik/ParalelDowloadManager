**REVISE**

1. `DownloadManager.ChangeUrl.cs:296` — Journal kilidi ile `_lock` arasına `Resume` veya `Retry` girerse motor `DownloadInProgress` alabilir ya da `(1)` hedefine kayabilir. Journal kilidini almadan önce başlatmayla eşgüdüm kurun. Probe sonrası öğe sürümünü ve `FinalPath`’i de doğrulayın. Arada başlayıp yeniden `Paused` veya `Failed` olan öğe mevcut kontrolden geçiyor.
2. `DownloadManager.ChangeUrl.cs:355` — `Rewrite` sonucu yok sayılıyor. İkinci okumada `Missing` veya `Corrupt` dönerse kuyruk yine `Applied` ile yeni URL’ye geçiyor. Sahiplik ve uyum denetimini aynı okuma üzerinden yapın ve yalnız başarılı atomik yazımdan sonra kuyruğu güncelleyin.
3. `DownloadManager.ChangeUrl.cs:383` — `DiscardFiles` silme hatalarını yutuyor. Eski journal kalırsa `AppliedRestart` dönmesine rağmen motor aynı hedefi atlayıp `(1)` seçer. Silmeyi doğrulamadan URL’yi değiştirmeyin.
4. `ChangeUrlModels.cs:76`, `DownloadManager.ChangeUrl.cs:247` — Yakalanan kimlik bilgilerinin kaynak kökeni API’de taşınmıyor. Bölüm B notu denetimi çağırana bırakıyor, dolayısıyla Core farklı kökene ait bir Cookie’yi kabul edip gönderebiliyor. Kaynak kökeni Core’da doğrulayın.
5. `Phase18aTests.cs:190`, `:238`, `:445` — `FlushAsync` senkron kuyruk yazımının eksikliğini maskeleyebilir. Ayna testi HTTP 206’yı ölçmüyor. Yarış testi zaman aşımından dönen probe’u ve yalnız `Remove` yolunu kapsıyor. Kuyruğu flush öncesi okuyun, yanıt durumunu doğrulayın ve başarılı probe sırasında `Resume`/`Retry` yarışını denetimli bir testle sınayın.

Uyum tablosunun sırası ve probe hata iletileri brief’e uygun. İnceleme statikti, testleri çalıştırmadım.
