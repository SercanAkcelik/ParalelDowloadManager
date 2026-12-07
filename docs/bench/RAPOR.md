# BoltFetch / IDM / MDM karşılaştırmalı hız testi — Faz 14 raporu (2026-12-06)

## Kısa sonuç
- **IDM'e karşı (aynı koşu, BoltFetch CLI):** 13 senaryonun `default`'ta 7'sinde, `equal8`'de 9'unda CLI önde. Önde olduğu senaryolarda fark %17 ile 5× arası.
  - Geride olduğu senaryolar: `slow1of3` (her iki konfigde ~2×) ve `max2` (yalnız `default`, 1,6×).
  - Geri kalan senaryolar eşit ya da belirsiz.
- **MDM'e karşı:** senaryoların çoğu eşit ya da belirsiz. CLI'nin açıkça geride olduğu iki senaryo var:
  - `slow1of3`: 18–32×.
  - `max2`: 1,8–2,6×.
- **BoltFetch masaüstü:** varsayılan 4 bağlantı yüzünden bağlantı başına hızı sınırlı sunucularda aynı koşudaki CLI'nin **~2 katı** sürüyor (`perconn2m` 13,45'e karşı 6,67 sn). Farklı koşudaki IDM ise 7,78 sn, yani IDM'den de yavaş.
- **IDM'e karşı farkın kaynağı:** CLI'nin IDM'den öne geçtiği yerde fark yalnız açılış gecikmesinden gelmiyor. Aktarım süresinin kendisi de kısa: örneğin `perconn2m`'de 6,51 sn'ye karşı 7,48 sn. Bunun tek istisnası `tiny`.

## Yöntem ve adillik kuralları
- **Makine:** i7-13620H, 15,6 GB RAM, Windows 11 Pro, .NET SDK 10.0.404.
  - IDM 6.43 build 6, **deneme sürümü**.
  - MDM 0.5.2 x64, CLI ve masaüstü uygulaması.
- **Ortam:** loopback (127.0.0.1), sunucu `tools/bench/BenchServer`, senaryolar `tools/bench/scenarios.json`.
  - Her senaryo kendi portunda.
  - Kurallar TCP bağlantısına bağlı, isteğe değil. Böylece çok istek açan istemci cezalandırılmıyor.
- **Tur ve sıra:** 1 ısınma ve 5 ölçüm turu yapıldı; ısınma turu sonuca girmez.
  - İstemci sırası her turda bir kaydırılır: 1. turda A-B-C, 2. turda B-C-A.
  - Senaryolar sabit sırayla koşar: önce tüm `default`, sonra tüm `equal8`.
  - Sıra döndürüldüğü için hiçbir istemci hep ilk ya da hep son koşmadı.
- **Doğruluk:** her başarılı turun dosyası SHA-256 ile sunucunun değerine karşı doğrulandı. Tutmayan tur başarısız sayılır; bu ölçümde tutmayan tur çıkmadı.
- **Süreler:**
  - **Toplam süre:** komut verildiği andan hedef dosyanın tam boyutta ve açılabilir olduğu ana kadar.
  - **Açılış gecikmesi:** komuttan sunucuya ilk isteğin gelmesine kadar.
  - **Aktarım süresi:** sunucunun ilk ve son gövde baytı arası.
- **İstatistik:** tablolarda medyan ve parantez içinde min–maks verildi.
  - Hükümde **oran = diğer istemcinin süresi / CLI'nin süresi**. 1'den büyükse CLI hızlı.
  - Min–maks aralıkları örtüşüyorsa ya da fark %10'dan küçükse hüküm **"belirsiz/eşit"**.
  - "Önde/geride" yalnız aralıklar ayrıksa ve fark ≥%10 ise yazıldı.
  - Aykırı değerler ⚠ ile işaretlendi: medyanın 1,5 katını aşan tur. Bunlar atılmadı, medyana dahil.
- **Karşılaştırmalar aynı koşu içinde:**
  - CLI–IDM karşılaştırması `idm-…` koşusundan.
  - CLI–MDM ve CLI–masaüstü karşılaştırmaları `full-…` koşusundan.
  - Farklı koşular ve konfigürasyonlar birbiriyle kıyaslanmadı.

### Koşular ve dışlanan veri

| koşu | içerik | kullanım |
|---|---|---|
| `results/full-20261206-115126` | 5 istemci × 14 senaryo × default/equal8 + GitHub | MDM, masaüstü ve CLI verisi. **IDM satırları dışlandı.** |
| `results/idm-20261206-165054` | BoltFetch CLI + IDM, düzeltilmiş betik | CLI–IDM karşılaştırmasının tamamı |
| `results/inet-20261206-173205` | gerçek internet, 5 istemci | yalnız not olarak kullanıldı |

- **IDM verisinin dışlanma nedeni (`full` koşusu):** IDM deneme sürümü her indirmede "15 gününüz kaldı, kayıt olmak ister misiniz? (Evet/Hayır)" penceresi açıyor.
  - Pencerenin başlığı `Internet Download Manager 6.43`. Betik bu başlığı tanımadığı için pencere yanıtlanmadı ve IDM bekleyip hiç istek atmadı. Sunucu sayacı bu turlarda 0 istek, 0 bağlantı gösteriyor.
  - Turlar zaman aşımına düştü. Bu bir **düzenek hatası**, IDM'e yazılmadı.
  - Betik düzeltildi: pencere bekleme sırasında `WM_COMMAND IDNO` ("Hayır") ile ≤250 ms içinde yanıtlanıyor; fare ve klavye kullanılmadı. Bu süre IDM'in açılış gecikmesine dahil.
  - IDM yeniden ölçüldü.
- **Hata diğer istemcileri etkiledi mi:** takılan IDM ağ ve CPU kullanmadan bekliyordu. `full` ve `idm` koşularındaki CLI medyanları karşılaştırıldı:
  - Gürültülü olanlar dışındaki 11 senaryoda CLI medyanları iki koşuda %2 içinde aynı; örneğin `perconn2m` 6,67 ve 6,63 sn, `slow1of3` 8,29 ve 8,28 sn.
  - Gürültülü olanlar: `big1g` (her iki koşuda ⚠), `max5reject` (0,65 ve 0,25 sn) ve `max2`'nin `equal8` yarısı (1,03 ve 0,91 sn).
  - Bu senaryolarda doğrudan bir etki görülmedi, ama yayılım geniş.
- **Başarısız turlar (düzeltilmiş koşu):** IDM'in 140 turundan 2'si başarısız (`default/perconn2m`, `default/fast32`).
  - Neden: IDM'in gizli `Internet Explorer_Hidden` penceresiyle birlikte görünen, başlıksız bir pencere.
  - İndirme tamamlandı ve hash tuttu. Ancak betik tanımadığı pencereyi kural gereği başarısız saydı.
  - Bu da bir **düzenek sınıflandırması**; IDM'in indirme hatası değil. Medyan geri kalan 4 tura dayanıyor.
  - Diğer istemcilerin tüm turları başarılı.
- **Ortam yükü:** kullanıcı ölçüm sırasında bilgisayarda başka işler yapıyordu (oyun dahil).
  - `full` koşusunda ~13:40'tan sonra masaüstü açılış gecikmesi ~340 ms'den ~700–850 ms'ye çıktı (`line100`, `signed`, `max5reject` ve tüm `equal8`). Diğer istemcilerde de ~2 katına çıktı.
  - Bu nedenle `full` koşusunun `equal8` yarısı daha gürültülü. Örneğin `big1g` CLI 3,00 sn, aynı ayarla `idm` koşusunda 1,23 sn.
  - Etkilenen aykırı turlar tablolarda ⚠ ile işaretli.

## Sonuçlar — `default` (her program kendi varsayılanında: CLI 8, masaüstü 4, IDM 8, MDM 8 bağlantı)
Hücre: medyan toplam süre (sn), parantez içinde min–maks, ardından başarılı tur / ölçülen tur.

| senaryo | CLI (idm koşusu) | IDM | **CLI vs IDM** | CLI (full koşusu) | masaüstü (4) | MDM CLI | MDM uygulama | **CLI vs MDM CLI** |
|---|---|---|---|---|---|---|---|---|
| big1g 1 GiB sınırsız | 2,17 (1,35–4,22) 5/5 ⚠ | 5,14 (3,50–12,41) 5/5 ⚠ | belirsiz (2,37) | 1,55 (1,46–5,71) 5/5 ⚠ | 1,22 (1,07–1,39) 5/5 | 1,26 (1,20–1,50) 5/5 | 1,26 (1,23–2,96) 5/5 ⚠ | belirsiz (0,81) |
| perconn2m bağl. başı 2 MB/s | 6,63 (6,62–6,69) 5/5 | 7,78 (7,76–7,91) 4/5† | **önde 1,17×** | 6,67 (6,61–6,71) 5/5 | 13,45 (13,44–13,54) 5/5 | 6,64 (6,62–6,67) 5/5 | 6,62 (6,58–6,63) 5/5 | eşit |
| lat150 150 ms + 4 MB/s | 3,67 (3,65–3,73) 5/5 | 4,86 (4,82–4,91) 5/5 | **önde 1,32×** | 3,66 (3,65–3,68) 5/5 | 7,21 (7,18–7,26) 5/5 | 4,00 (3,94–4,32) 5/5 | 3,93 (3,89–3,95) 5/5 | eşit (1,09) |
| slow1of3 3 bağl.'dan 1'i 128 KB/s | 8,28 (8,27–8,32) 5/5 | 3,63 (2,40–3,83) 5/5 | **geride 2,28×** | 8,29 (8,28–8,32) 5/5 | 8,59 (8,57–8,61) 5/5 | 0,26 (0,22–0,30) 5/5 | 0,22 (0,21–0,24) 5/5 | **geride 31,6×** |
| max2 en fazla 2 TCP | 0,84 (0,81–0,87) 5/5 | 0,54 (0,49–0,59) 5/5 | **geride 1,57×** | 0,84 (0,49–0,91) 5/5 | 0,51 (0,50–0,60) 5/5 | 0,32 (0,17–0,41) 5/5 | 0,23 (0,15–0,36) 5/5 ⚠ | **geride 2,61×** |
| drop2m her 2. bağl. 2 MiB'de kesilir | 0,30 (0,25–0,44) 5/5 | 0,54 (0,48–0,59) 5/5 | **önde 1,81×** | 0,28 (0,23–0,39) 5/5 | 0,54 (0,54–0,58) 5/5 | 0,18 (0,15–0,24) 5/5 | 0,15 (0,15–0,17) 5/5 | belirsiz (0,64) |
| tiny 256 KiB | 0,08 (0,07–0,11) 5/5 | 0,31 (0,28–0,34) 5/5 | **önde 4,04×** | 0,08 (0,08–0,14) 5/5 ⚠ | 0,38 (0,36–0,47) 5/5 | 0,09 (0,08–0,11) 5/5 | 0,06 (0,05–0,08) 5/5 | belirsiz (1,23) |
| gofile5 en fazla 5 istek, 429 | 9,28 (9,25–9,30) 5/5 | 9,07 (8,99–9,25) 5/5 | eşit (0,98) | 9,25 (9,24–9,30) 5/5 | 10,84 (10,82–10,86) 5/5 | 8,86 (8,64–9,06) 5/5 | 8,79 (8,42–8,83) 5/5 | eşit (0,96) |
| fast32 512 MiB, bağl. başı 10 MB/s | 6,94 (6,91–7,06) 5/5 | 8,10 (7,94–8,21) 4/5† | **önde 1,17×** | 6,90 (6,84–6,96) 5/5 | 13,83 (13,78–13,89) 5/5 | 6,87 (6,82–6,95) 5/5 | 10,77 (6,79–10,79) 5/5 | eşit |
| norange Range yok, 4 MB/s | 26,28 (26,24–26,29) 5/5 | 26,44 (26,41–26,48) 5/5 | eşit | 26,29 (26,26–26,36) 5/5 | 26,58 (26,55–26,60) 5/5 | 26,30 (26,25–26,31) 5/5 | 26,27 (26,24–26,28) 5/5 | eşit |
| line100 toplam 12,5 MB/s | 8,47 (8,45–8,50) 5/5 | 8,77 (8,74–8,84) 5/5 | eşit (1,04) | 8,57 (8,55–8,61) 5/5 | 9,15 (8,72–9,27) 5/5 | 8,60 (8,58–8,66) 5/5 | 8,56 (8,55–8,58) 5/5 | eşit |
| signed imzalı URL, TTL 5 sn | 6,63 (6,62–6,64) 5/5 | 7,81 (7,64–7,88) 5/5 | **önde 1,18×** | 6,71 (6,69–6,80) 5/5 | 13,90 (13,88–13,93) 5/5 | 6,78 (6,75–6,83) 5/5 | 6,71 (6,68–6,84) 5/5 | eşit |
| max5reject en fazla 5 TCP | 0,25 (0,23–0,28) 5/5 | 0,55 (0,52–0,62) 5/5 | **önde 2,20×** | 0,65 (0,33–0,95) 5/5 | 1,13 (1,04–1,29) 5/5 | 0,57 (0,46–0,94) 5/5 ⚠ | 0,52 (0,35–1,28) 5/5 ⚠ | belirsiz (0,88) |
| pause %40'ta öldür + devam | 6,95 (6,78–7,83) 5/5 | – | – | 7,87 (7,76–7,98) 5/5 | – | 8,00 (7,88–8,07) 5/5 | – | eşit (1,02) |

† Başarısız sayılan tur bir düzenek sınıflandırması: indirme tamamlandı ve hash tuttu, ama betik tanımadığı başlıksız IDM penceresi yüzünden turu başarısız saydı. IDM'in indirme hatası değil.

## Sonuçlar — `equal8` (herkes 8 bağlantı; MDM uygulaması ayarlanamadığı için yok)

| senaryo | CLI (idm koşusu) | IDM | **CLI vs IDM** | CLI (full koşusu) | masaüstü (8) | MDM CLI | **CLI vs MDM CLI** |
|---|---|---|---|---|---|---|---|
| big1g | 1,23 (1,18–1,45) 5/5 | 2,83 (2,41–3,73) 5/5 | **önde 2,30×** | 3,00 (2,47–9,61) 5/5 ⚠ | 3,23 (2,74–3,51) 5/5 | 2,97 (2,91–3,24) 5/5 | belirsiz |
| perconn2m | 6,64 (6,59–6,70) 5/5 | 7,85 (7,83–7,89) 5/5 | **önde 1,18×** | 6,73 (6,70–6,74) 5/5 | 7,41 (7,33–7,46) 5/5 | 6,75 (6,72–6,80) 5/5 | eşit |
| lat150 | 3,68 (3,64–3,75) 5/5 | 4,89 (4,82–7,60) 5/5 ⚠ | **önde 1,33×** | 3,77 (3,74–3,82) 5/5 | 4,42 (4,33–4,44) 5/5 | 4,14 (4,04–4,20) 5/5 | belirsiz (1,10 — eşik altı: 1,098) |
| slow1of3 | 8,38 (8,34–8,39) 5/5 | 4,27 (3,70–4,68) 5/5 | **geride 1,96×** | 8,41 (8,40–8,42) 5/5 | 9,12 (9,01–9,21) 5/5 | 0,47 (0,39–0,55) 5/5 | **geride 18,1×** |
| max2 | 0,91 (0,53–1,01) 5/5 | 1,36 (1,31–1,39) 5/5 | **önde 1,50×** | 1,03 (1,00–1,10) 5/5 | 1,65 (1,60–1,78) 5/5 | 0,57 (0,49–0,74) 5/5 | **geride 1,80×** |
| drop2m | 0,39 (0,34–0,48) 5/5 | 1,42 (1,37–1,57) 5/5 | **önde 3,61×** | 0,47 (0,42–0,66) 5/5 | 1,12 (1,05–1,26) 5/5 | 0,38 (0,32–0,43) 5/5 | belirsiz (0,80) |
| tiny | 0,15 (0,13–0,21) 5/5 | 0,79 (0,70–0,81) 5/5 | **önde 5,10×** | 0,18 (0,17–0,28) 5/5 ⚠ | 0,81 (0,73–0,92) 5/5 | 0,18 (0,15–0,22) 5/5 | eşit |
| gofile5 | 9,37 (9,31–10,30) 5/5 | 9,80 (9,67–10,03) 5/5 | eşit (1,05) | 9,36 (9,31–10,33) 5/5 | 10,00 (9,98–10,05) 5/5 | 9,21 (9,07–9,36) 5/5 | eşit |
| fast32 | 7,10 (7,06–7,15) 5/5 | 9,61 (9,43–10,10) 5/5 | **önde 1,35×** | 7,37 (7,13–7,96) 5/5 | 7,74 (7,71–7,80) 5/5 | 7,10 (6,90–7,55) 5/5 | eşit |
| norange | 26,33 (26,24–26,35) 5/5 | 26,76 (26,46–26,76) 5/5 | eşit | 26,36 (26,33–26,39) 5/5 | 27,02 (26,97–27,15) 5/5 | 26,39 (26,34–26,42) 5/5 | eşit |
| line100 | 8,54 (8,45–9,00) 5/5 | 8,90 (8,74–10,79) 5/5 | eşit (1,04) | 8,60 (8,57–8,74) 5/5 | 9,16 (9,13–9,42) 5/5 | 8,63 (8,59–8,69) 5/5 | eşit |
| signed | 6,61 (6,59–6,75) 5/5 | 7,88 (7,81–7,89) 5/5 | **önde 1,19×** | 6,71 (6,70–6,73) 5/5 | 7,27 (7,22–7,34) 5/5 | 6,76 (6,72–6,79) 5/5 | eşit |
| max5reject | 0,25 (0,22–0,31) 5/5 | 0,55 (0,54–0,63) 5/5 | **önde 2,18×** | 0,50 (0,45–0,72) 5/5 | 1,08 (1,04–1,29) 5/5 | 0,56 (0,49–0,64) 5/5 | belirsiz (1,13) |
| pause | 7,70 (6,91–7,82) 5/5 | – | – | 7,93 (7,86–7,98) 5/5 | – | 8,05 (8,02–8,09) 5/5 | eşit |

## Fark bağlantı sayısından mı, motordan mı?
- **Eşzamanlılık doğrulaması:** sunucudaki en yüksek açık bağlantı sayısının medyanı (`maxOpenConn`) şöyle:
  - CLI ve IDM, Range'li ve sınırsız senaryolarda iki konfigde de **8**.
  - MDM CLI ve MDM uygulama **8–9**; fazlası muhtemelen ilk probe bağlantısı.
  - Masaüstü `default`'ta 4, `equal8`'de 8.
  - Sınırlı senaryolarda sunucu sınırı geçerli: `max2`'de herkes 2, `max5reject`'te 4–5.
  - Yani `equal8` gerçekten eşit havuzla koşuldu. MDM'in `slow1of3`/`max2` üstünlüğü daha büyük havuzdan değil, stratejiden geliyor.
- **IDM:** iki konfigde de 8 bağlantı kullanıyor, yani CLI–IDM farkı motordan geliyor. İki tablo çoğunlukla aynı sonucu veriyor.
  - Tek ayrışma `max2`: `default`'ta CLI 1,57× geride, `equal8`'de 1,50× önde.
  - CLI'nin aynı ayardaki iki koşusu 0,84 ve 0,91 sn; IDM ise 0,54 ve 1,36 sn.
  - Yani değişen IDM'in kendi davranışı. Bu senaryoda sonuç **kararsız** sayılmalı.
- **MDM:** `default`'ta da 8 bağlantı kullanıyor. Farklar (`slow1of3`, `max2`) iki konfigde de sürüyor, dolayısıyla **motor stratejisinden** geliyor.
- **Masaüstü:** motor CLI ile aynı. Aynı koşu ve aynı konfigde masaüstü/CLI oranı `perconn2m`'de `default`'ta (4 bağlantı) 2,02×, `equal8`'de (8 bağlantı) 1,10×. Gerilik **4 bağlantıdan** geliyor; `equal8`'de fark %5–17'ye iniyor.
  - Bu kalan farkın kaynağı sabit açılış gecikmesi ve yüklü makine.
  - Aşağıdaki tablo iki konfigi yan yana koyuyor; bu yüzden kendi "aynı koşu içi" kuralımızın istisnası. `equal8` yarısı yüklü makinede koştu, yani 8 bağlantı tarafı **aleyhine** ölçüldü; gerçek kazanç en az bu kadar.
  - IDM sütunu ayrı koşudan (`idm-…`), yalnız fikir vermek için.
  - Bağlantı başına sınırlı senaryolar:

| senaryo | masaüstü 4 bağl. (`default`) | masaüstü 8 bağl. (`equal8`) | IDM (8) |
|---|---|---|---|
| perconn2m | 13,45 | 7,41 | 7,78 |
| signed | 13,90 | 7,27 | 7,81 |
| fast32 | 13,83 | 7,74 | 8,10 |
| lat150 | 7,21 | 4,42 | 4,86 |

  - Kuru denemede de aynı sonuç çıktı: 4 bağlantıyla 13,9 sn, 8 bağlantıyla 7,4 sn.
  - Sınırsız ya da hat sınırlı senaryolarda (`big1g`, `line100`, `norange`) 4 bağlantı zarar vermiyor.

## Sabit açılış gecikmesi ve aktarım (`default`, medyan)
Açılış gecikmesi = komuttan sunucudaki ilk isteğe kadar geçen süre.

| istemci | açılış gecikmesi (tipik) | not |
|---|---|---|
| BoltFetch CLI | 45–75 ms | süreç + probe |
| MDM CLI | 60–145 ms | |
| MDM uygulama | 25–75 ms | zaten açık, komut iletiliyor |
| IDM | 230–280 ms | zaten açık. Deneme penceresini "Hayır" ile kapatma süresi buna dahil (≤250 ms). |
| BoltFetch masaüstü | ~340 ms; yüklü dönemde 700–850 ms | `--add` yardımcı süreci + pipe devri |

Aktarım süresi, yani sunucunun ilk ve son baytı arası, toplam süreden ayrı olarak şöyle:

| senaryo | CLI | IDM | masaüstü (4) | MDM CLI | MDM uygulama |
|---|---|---|---|---|---|
| perconn2m | 6,51 | 7,48 | 13,07 | 6,53 | 6,54 |
| lat150 | 3,23 | 4,35 | 6,51 | 3,71 | 3,71 |
| slow1of3 | 8,20 | 3,34 | 8,21 | 0,14 | 0,16 |
| max2 | 0,73 | 0,20 | 0,11 | 0,19 | 0,13 |
| fast32 | 6,67 | 7,39 | 13,38 | 6,68 | 10,67 |
| tiny | ~0 | 0,02 | ~0 | ~0 | 0,02 |

- **`tiny`:** fark tamamen açılış gecikmesinden geliyor; aktarım tüm istemcilerde ~0. IDM'e karşı 4× ve masaüstüne karşı 5× fark aktarım hızı değil.
- **Diğer senaryolar:** CLI'nin IDM'e karşı üstünlüğü aktarımın kendisinde de var (`perconn2m`, `lat150`, `fast32`). Gerilikler de aktarımda: `slow1of3`, `max2`.
- **`max2`:** CLI'nin aktarımı 0,73 sn, diğerleri 0,11–0,20 sn. CLI tur medyanında 27 HTTP isteği açtı, TCP reddi medyanı 12; IDM 9 istek ve 8 ret, MDM 8–11 istek ve 14 ret (düzeltme 2026-12-06: önceki "56 ret" beş turun toplamıydı, tur medyanıyla karıştırılmıştı). MDM daha çok ret aldığı halde hızlı, yani darboğaz retlerin sayısı değil, CLI'nin 2 bağlantı üzerinde açtığı fazla istek.

## BoltFetch'in geride kaldığı yerler (tam liste)
1. **`slow1of3`** — bir bağlantı 128 KB/s'e düşünce CLI, o bağlantının kalan parçasının bitmesini bekliyor.
   - CLI 8,28 sn; IDM 3,63 sn (`default`) ve 4,27 sn (`equal8`).
   - MDM CLI 0,26 / 0,47 sn; MDM uygulama 0,22 sn.
   - MDM'in fazla indirme oranı 1,13–1,15: yavaş parçayı başka bir bağlantıyla yeniden çekip yarıştırıyor. CLI'nin oranı 1,02–1,03.
2. **`max2`** — sunucu en fazla 2 TCP bağlantısı kabul ediyor.
   - MDM'e karşı iki konfigde de geride: 2,61× ve 1,80×.
   - IDM'e karşı `default`'ta geride (1,57×), `equal8`'de önde; IDM'in sonucu kararsız.
3. **`drop2m`** — MDM'e karşı medyanda geride (0,28'e karşı 0,18 sn) ama aralıklar örtüşüyor, yani **belirsiz**. IDM'e karşı önde.
4. **Masaüstü varsayılanı** — bağlantı başına sınırlı sunucularda IDM'den ~1,7× yavaş; nedeni 4 bağlantı.
5. **Masaüstü açılış gecikmesi** — küçük dosyalarda baskın: `tiny`'de 0,38 sn, CLI'de 0,08 sn.
6. **`big1g`** (`full` koşusu, `default`) — CLI 1,55 sn; 4 bağlantılı masaüstü ve MDM 1,22–1,26 sn.
   - CLI aralığı aykırı tur yüzünden geniş, `equal8`'de fark yok. Bu gerilik **zayıf ve belirsiz**.
   - Loopback'te sınırsız hızda bağlantı sayısı ya da disk yazımı etkiliyor olabilir; neden ölçülmedi.

## Gerçek internet (yalnız not)
Bu bölümden **hüküm çıkarılmadı**. Sonuçlar yalnız kayıt amaçlı.

**Hetzner** (`fsn1-speed.hetzner.com`, 100 MB):
- 5 istemcinin 25 ölçüm turunun hepsi başarısız. Turlar ağ hatası ya da 300 sn zaman aşımıyla bitti.
- Aynı anda curl ile 1 MB'lık parça 206 dönüyordu ama ~2 MB/s'te kaldı.
- Sunucu bu IP'yi kısıtlıyor gibi görünüyor; istemcilerle ilgili bir sonuç değil. **Ölçülemedi.**
- Ayrıca sunucu HEAD isteğine yanıt vermiyor. Betik artık ranged GET'e düşüyor.

**GitHub release** (PowerShell 7.4.6 zip, ~100 MB, hat ~12,5 MB/s), `inet-…` koşusu:

| istemci | başarılı tur | medyan (min–maks) sn |
|---|---|---|
| BoltFetch CLI | 5/5 | 12,69 (11,45–16,17) |
| BoltFetch masaüstü | 5/5 | 12,91 (11,93–16,25) |
| IDM | 4/5† | 13,32 (10,61–15,25) |
| MDM CLI | 5/5 | 14,43 (10,16–15,98) |
| MDM uygulama | 5/5 | 9,94 (9,40–11,90) |

- **Tüm aralıklar örtüşüyor**, yani fark yok ya da belirsiz.
- Sıralama koşudan koşuya değişiyor. `full` koşusunda MDM CLI 10,37 sn ile en hızlıydı, CLI 12,55 sn'deydi; bu koşuda MDM CLI en yavaş.
- Hat sınırı ve CDN dalgalanması istemci farkından büyük.
- IDM'in başarısız turu yine başlıksız pencere yüzünden (düzenek sınıflandırması); indirme tamamlandı.

## Sınırlamalar
- **Sentetik loopback ne kadar temsil ediyor?**
  - Gerçek RTT, paket kaybı, TCP yavaş başlangıcı, TLS ve CDN davranışı yok. `lat150` yalnız sabit bir yanıt gecikmesi ekler.
  - Senaryolar gerçek sunucu davranışlarının **yalın** hali: bağlantı başına hız sınırı, en fazla N bağlantı, 429, kesilen bağlantı, imzalı URL, yavaş ayna. Her biri tek bir mekanizmayı izole eder.
  - Sonuçlar "hangi mekanizmada hangi istemci nasıl davranıyor" sorusunu yanıtlar. "Gerçek bir sitede kaç saniye sürer" sorusunu yanıtlamaz.
  - Gerçek sitelerde birden çok mekanizma birlikte bulunur ve hat hızı (~12,5 MB/s) çoğu farkı örter (`line100`'de herkes eşit).
- **IDM deneme sürümü:** deneme pencereleri açılış gecikmesine ≤250 ms ekliyor. En çok `tiny`'yi etkiler; diğer senaryolardaki farklar aktarım süresinde de var. Kayıtlı IDM'de bu pencereler yok.
- **Örneklem:** n=5. Aralıklar örtüşen farklara hüküm verilmedi. p değerleri ham özetlerde (`summary.md`) var; yaklaşıktır.
- **Ortam yükü:** makinede ölçüm dışı yük vardı (bkz. "Ortam yükü").
- **Kapsam:** MDM uygulaması yalnız `default`'ta ölçüldü. `pause` senaryosu yalnız CLI'lerle koşuldu.
- **Temizlik:** her koşudan sonra IDM kayıt defteri ve kuyruğu, `%APPDATA%\IDM`, MDM verisi, BoltFetch `%LOCALAPPDATA%` ve Run anahtarı test öncesiyle **aynı** çıktı (`cleanup-verify.txt`). Ayrıca elle alınan yedekle `CstmHdrs` ve dat dosyaları doğrulandı.


---

## Ek: Faz 15 sonrası (2026-12-07)

**Koşu:** `results/final15e-20261207-030046` — BoltFetch CLI, BoltFetch masaüstü, IDM, MDM CLI, MDM uygulaması aynı koşuda; `default` (herkes kendi varsayılanı; masaüstü artık **8** bağlantı), 1 ısınma + 5 tur, loopback, internet yok (Hetzner bu sırada IP'yi 429 ile kısıtlıyordu; bkz. `FAZ15C.md`). Değer: uçtan uca medyan (sn). "Önce" sütunu Faz 14 (`results/full-20261206-115126`, IDM için `results/idm-20261206-165054`) — farklı oturum, yaklaşık karşılaştırma.

**Faz 15'te değişenler:** 15a `--trace` teşhis kaydı; 15b dinamik bölmede kuyruk kuralı (yavaş bağlantının kalan parçası 64 KiB'a kadar bölünür); 15c başlık öncesi tekrarlanan kapanışta sınır gözlenen kapasiteye iner; 15d masaüstü varsayılan 4 → 8 + aynı sunucuda adil paylaşım.

### Önce → sonra (sn, medyan)
| senaryo | CLI | Masaüstü | IDM | MDM CLI | MDM uyg. |
|---|---|---|---|---|---|
| perconn2m | 6,67 → **6,64** | 13,45 → **6,90** | 7,78 → **7,77** | 6,64 → **6,64** | 6,62 → **6,62** |
| lat150 | 3,66 → **3,68** | 7,21 → **3,94** | 4,86 → **5,01** | 4,00 → **3,98** | 3,93 → **3,97** |
| signed | 6,71 → **6,68** | 13,90 → **6,89** | 7,81 → **7,80** | 6,78 → **6,63** | 6,71 → **6,60** |
| fast32 | 6,90 → **6,89** | 13,83 → **7,08** | 8,10 → **8,33** | 6,87 → **6,88** | 10,77 → **10,78** |
| gofile5 | 9,25 → **9,26** | 10,84 → **9,51** | 9,07 → **9,06** | 8,86 → **8,94** | 8,79 → **8,61** |
| line100 | 8,57 → **8,49** | 9,15 → **8,71** | 8,77 → **8,84** | 8,60 → **8,55** | 8,56 → **8,48** |
| big1g | 1,55 → **2,51** | 1,22 → **2,81** | 5,14 → **4,69** | 1,26 → **2,74** | 1,26 → **3,17** |
| slow1of3 | 8,29 → **0,87** | 8,59 → **1,12** | 3,63 → **3,87** | 0,26 → **0,24** | 0,22 → **0,23** |
| max2 | 0,84 → **0,51** | 0,51 → **0,80** | 0,54 → **0,51** | 0,32 → **0,23** | 0,23 → **0,17** |
| max5reject | 0,65 → **0,39** | 1,13 → **0,57** | 0,55 → **0,61** | 0,57 → **0,23** | 0,52 → **0,22** |
| drop2m | 0,28 → **0,31** | 0,54 → **0,52** | 0,54 → **0,58** | 0,18 → **0,20** | 0,15 → **0,18** |
| tiny | 0,08 → **0,07** | 0,38 → **0,35** | 0,31 → **0,36** | 0,09 → **0,11** | 0,06 → **0,08** |
| norange | 26,29 → **26,29** | 26,58 → **26,53** | 26,44 → **26,48** | 26,30 → **26,31** | 26,27 → **26,22** |
| pause | 7,87 → **7,66** | — | — | 8,00 → **7,86** | — |

### Sıralama (Faz 15 sonrası, 5 istemci)
| senaryo | en hızlı (sn) | CLI sırası | Masaüstü sırası |
|---|---|---|---|
| perconn2m | MDM uyg. (6,62) | 3/5 | 4/5 |
| lat150 | CLI (3,68) | 1/5 | 2/5 |
| signed | MDM uyg. (6,60) | 3/5 | 4/5 |
| fast32 | MDM CLI (6,88) | 2/5 | 3/5 |
| gofile5 | MDM uyg. (8,61) | 4/5 | 5/5 |
| line100 | MDM uyg. (8,48) | 2/5 | 4/5 |
| big1g | CLI (2,51) | 1/5 | 3/5 |
| slow1of3 | MDM uyg. (0,23) | 3/5 | 4/5 |
| max2 | MDM uyg. (0,17) | 3/5 | 5/5 |
| max5reject | MDM uyg. (0,22) | 3/5 | 4/5 |
| drop2m | MDM uyg. (0,18) | 3/5 | 4/5 |
| tiny | CLI (0,07) | 1/5 | 4/5 |
| norange | MDM uyg. (26,22) | 2/5 | 5/5 |
| pause | CLI (7,66) | 1/2 | —/2 |

### Özet
- **Masaüstü** en büyük kazancı aldı: `perconn2m` 13,45 → 6,90, `signed` 13,90 → 6,89, `fast32` 13,83 → 7,08, `lat150` 7,21 → 3,94, `max5reject` 1,13 → 0,57, `slow1of3` 8,59 → 1,12 sn. Artık bu senaryoların hepsinde **IDM'den hızlı** (IDM 7,77 / 7,80 / 8,33 / 5,01 / 0,61 / 3,87).
- **CLI:** `slow1of3` 8,29 → 0,87 (IDM'in ~4,5× önünde), `max2` 0,84 → 0,51, `max5reject` 0,65 → 0,39. Diğerleri aynı.
- **MDM hâlâ önde:** `slow1of3` (0,23), `max2` (0,17–0,23), `max5reject` (0,22), `drop2m` (0,18–0,20). Kalan fark: yavaş parçayı ikinci bağlantıyla yarıştırma (15b adım 4, uygulanmadı) ve parça başına ayrı istek (15c istek hedefi tutmadı).
- **Gerileme:** masaüstü `max2` 0,51 → 0,80 (4 yerine 8 bağlantı açınca daha çok ret; 15c sınırı düşürse de 4'te başlamak daha ucuzdu). `big1g` tüm istemcilerde yavaşladı (MDM de 1,26 → 2,74): disk durumu; A/A ile ±%40 gürültü (Faz 15a/15b).
- **Masaüstü `tiny`** 0,35 sn: `--add` yardımcı sürecinin açılışı (bkz. Faz dışı not, PLAN).
- **Başarı:** 70 istemci×senaryodan 68'i 5/5; IDM `big1g` ve `signed`'da 4/5 (IDM'in beklenmeyen boş diyalog penceresi, bench turu başarısız saydı).
- **Temizlik doğrulaması:** BoltFetch verisi, MDM, Run anahtarı ve süreçler birebir aynı. IDM kayıt defterinde 2 değer ve `%APPDATA%\IDM`'de 2 dosya (`defextmap.dat`, `urlexclist.dat`, boyut aynı) farklı: ikisi de bench IDM'i `/onboot` ile yeniden başlattığı 03:48'de yazılmış; IDM bu koşuya tarayıcıdan `-Embedding` olarak açık girmişti ve temiz açılışta kendi dosyalarını yeniden yazdı. İçerik kanıtı yok (yedek, geri yükleme doğrulandıktan sonra silindi).

## Ek: Faz 17 sonrası (2026-12-08)

**Koşu:** `results/final17e-20261208-015815` — 5 istemci aynı koşuda, `default`, 1 ısınma + 5 tur, loopback (Faz 15 ekiyle aynı protokol). Değer: uçtan uca medyan (sn). "Önce" = Faz 15 eki (`final15e-20261207-030046`), farklı oturum.

**Faz 17'de değişenler:** 17a 429'da sınır gözlenen kapasiteye (akan + başlık bekleyen) iner; 17b kapasite sinyalinde worker parçayı havuza bırakır; 17d2 soğuk açılışta ilk istek öne çekildi (NativeHost hemen başlatır, pencere gösterilmeden motor başlar, ReadyToRun); 17c yavaş bağlantının kalanını hızlı bağlantı devralır (bölme noktası kurbanın ofseti + küçük pay), gövde ortası kopmada ilk yeniden deneme beklemesiz.

### Sonuçlar ve sıralama (sn, medyan)
| senaryo | CLI (önce → sonra) | Masaüstü (önce → sonra) | IDM | MDM CLI | MDM uyg. | en hızlı | CLI / Masaüstü sırası |
|---|---|---|---|---|---|---|---|
| perconn2m | 6,64 → **6,68** | 6,90 → **6,77** | 7,65 | 6,66 | 6,63 | MDM uyg. | 3 / 4 |
| lat150 | 3,68 → **3,67** | 3,94 → **3,80** | 5,00 | 4,05 | 3,97 | CLI | 1 / 2 |
| signed | 6,68 → **6,64** | 6,89 → **6,73** | 7,69 | 6,66 | 10,51 | CLI | 1 / 3 |
| fast32 | 6,89 → **6,93** | 7,08 → **6,94** | 8,51 | 6,98 | 10,80 | CLI | 1 / 2 |
| gofile5 | 9,26 → **8,59** | 9,51 → **8,71** | 9,09 | 8,85 | 8,62 | CLI | 1 / 3 |
| line100 | 8,49 → **8,49** | 8,71 → **8,57** | 8,82 | 8,52 | 8,48 | MDM uyg. | 2 / 4 |
| big1g | 2,51 → **2,53** | 2,81 → **1,78** | 5,63 | 1,97 | 2,08 | Masaüstü | 4 / 1 |
| slow1of3 | 0,87 → **0,22** | 1,12 → **0,30** | 3,32 | 0,28 | 0,24 | CLI | 1 / 4 |
| max2 | 0,51 → **0,24** | 0,80 → **0,37** | 0,56 | 0,26 | 0,23 | MDM uyg. | 2 / 4 |
| max5reject | 0,39 → **0,28** | 0,57 → **0,37** | 0,61 | 0,23 | 0,19 | MDM uyg. | 3 / 4 |
| drop2m | 0,31 → **0,17** | 0,52 → **0,26** | 0,61 | 0,18 | 0,17 | CLI = MDM uyg. | 1 / 4 |
| tiny | 0,07 → **0,09** | 0,35 → **0,23** | 0,35 | 0,11 | 0,06 | MDM uyg. | 2 / 4 |
| norange | 26,29 → **26,29** | 26,53 → **26,39** | 26,53 | 26,28 | 26,26 | MDM uyg. | 3 / 4 |
| pause | 7,66 → **7,79** | — | — | 7,94 | — | CLI | 1/2 |

### Özet
- **IDM** her senaryoda iki BoltFetch istemcisinin de gerisinde (en büyük farklar: slow1of3 3,32 vs 0,22; big1g 5,63 vs 1,78–2,53; lat150 5,00 vs 3,67).
- **MDM'e karşı:** CLI 7 senaryoda birinci (lat150, signed, fast32, gofile5, slow1of3, drop2m=, pause). Faz 15'te MDM'in önde olduğu slow1of3, max2, drop2m kapandı (CLI 0,22 / 0,24 / 0,17 vs MDM 0,24–0,28 / 0,23–0,26 / 0,17–0,18).
- **Hâlâ geride:** `max5reject` (CLI 0,28, masaüstü 0,37 vs MDM uyg. 0,19 — sunucunun 5 üstü bağlantıyı reddetmesine uyum), `tiny` (CLI 0,09 vs MDM uyg. 0,06; işlem açılışı). `perconn2m`, `line100`, `norange` farkları ≤ %1 (gürültü düzeyi).
- **Masaüstü** kısa senaryolarda CLI'dan ~0,08–0,13 sn geride (slow1of3 0,30, max2 0,37, drop2m 0,26, tiny 0,23): `--add` devri + uygulama içi akış sabit gecikmesi. Uzun senaryolarda CLI ile aynı; big1g'de birinci (disk gürültüsü ±%40).
- **17c fazla aktarım:** slow1of3 CLI 1,03, masaüstü 1,00; drop2m CLI 1,01 → hedef ≤ 1,25 **tuttu** (MDM 1,08–1,17).
- **Başarı:** 67 istemci×senaryonun 64'ü 5/5; IDM perconn2m, norange, max5reject'te 4/5 (IDM'in beklenmeyen boş diyalog penceresi). BoltFetch ve MDM tümü 5/5.
- **Temizlik doğrulaması:** BoltFetch verisi, MDM, Run anahtarı, süreçler, IDM indirme verisi aynı. IDM kayıt defterinde 3 değer (`radxcnt`, `Status`, varsayılan sayaç) ve `%APPDATA%\IDM`'de `defextmap.dat`/`urlexclist.dat` farklı — Faz 15 ekindekiyle aynı desen: IDM'in `/onboot` yeniden açılışında kendi sayaç/listelerini yeniden yazması.
