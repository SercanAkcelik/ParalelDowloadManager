# Faz 15 — gelişim planı taslağı (tartışma için)

**Dayanak:** `docs/bench/DEGERLENDIRME.md` ve `docs/bench/RAPOR.md`. Faz 15 motor değiştiren ilk faz.

**Başarı ölçütü:**
- MDM CLI'ye karşı belirgin geride kaldığımız iki senaryoda (`slow1of3`, `max2`) farkı azaltmak.
- IDM'e karşı mevcut kazanımları korumak.

## Koddan çıkan teşhis (Opus, kod okuması)

### `slow1of3`
- Yavaşlık algılama zaten var: `WorkerWatchdog`.
  - Ayarlar: `SlowRatio` 0,10, `SlowDuration` 5 sn, `SlowRuleMinWorkers` 3.
  - Engel 1: Hızlı bağlantılar işlerini bitirince ortada en fazla 1–2 aktif bağlantı kalıyor ve `activePeers < 3` koşulu yüzünden yavaş bağlantı hiç işaretlenmiyor.
  - Engel 2: 5 saniyelik süre bu dosya için zaten çok uzun.
- Bölme (`SegmentManager.TryAcquire`, satır ~197–235):
  - Eşik `max(1 MiB, 2 × bağlantı maliyeti)`.
  - Kalanı bu eşiğin altında kalan parça bölünemiyor.
- Simetrik yarıya bölme:
  - Yavaş parça bölünse bile ilk yarı yavaş bağlantıda kalıyor (`victim.End = mid`).
  - Her bölmede yavaş bağlantının işi yalnızca yarıya iniyor, yani kuyruk asimptotik olarak uzuyor.
  - Bu yüzden yalnızca eşiği küçültmek yetmez.

### `max2`
- Reddedilen TCP bağlantısı geçici hata (`TransientFailure`) sayılıyor ve `RetryBaseDelay` ile üstel beklemeye giriyor (`SegmentWorker`, ~258).
- `ConcurrencyController` yalnızca 429 ve sessiz sınırla besleniyor; bağlantı reddinde sınır düşmüyor.
- Sonuç: 2 bağlantılı sunucuda 8 worker sırayla deniyor, reddediliyor ve bekliyor. Tur medyanında 27 istek ve 12 ret var.
- Bu bir hipotez; zaman çizelgesi kaydıyla doğrulanacak.

## Alt adımlar
Her alt adım ayrı commit ve güvenli bir durma noktası.

### 15a — Teşhis kaydı ve düzenek (davranış değişmez)
- Motora isteğe bağlı olay kaydı ekle: CLI'de `--trace dosya.jsonl`, kapalıyken sıfır maliyet. Kaydedilecek olaylar:
  - bağlantı açma, ilk bayt, kapanma ve nedeni;
  - Range başlangıç/bitiş;
  - yeniden deneme ve bekleme süresi;
  - bölme kararı (kurban parça, kalan bayt, eşik, yavaş işareti);
  - watchdog kararları ve worker hızı.
- Bench düzeneğine iki ekleme:
  - turlar arasında güvenli durdurma (durdurma dosyası);
  - internet senaryosundan önce kısa bir ranged GET ön kontrolü (sunucu kısıtlıyorsa senaryoyu atla).
- `slow1of3` ve `max2`'yi kayıtla koş ve `docs/bench/FAZ15-TESHIS.md` dosyasını yaz: hipotezler doğrulandı mı, çürütüldü mü.
- **Kabul:** kayıt kapalıyken bench süreleri değişmiyor (±%3); testler geçiyor.

### 15b — Yavaş bağlantı kuyruğu (`slow1of3`)
15a sonucuna göre, en ucuz değişiklikten başla:
1. **Kuyruk modunda yavaşlık algılama:**
   - Boşta bir worker varken, bir parçanın tahmini bitiş süresi hızlı bir worker'a göre k kat uzunsa (örn. 4×) o parçayı ≤1 sn içinde yavaş say.
   - `SlowRuleMinWorkers` şartını bu durumda devre dışı bırak; hızlı worker'ların son ölçülen hızını kullan.
2. **Yavaş parçada asimetrik bölme:** Yavaş bağlantı yalnızca kendi hızıyla ~0,5 sn'de bitirebileceği kadarını tutar, kalanın tamamı yeni worker'a geçer.
3. **Kuyruk eşiği:** Yavaş parça varsa ve boşta bir worker bekliyorsa bölme eşiğini 1 MiB'tan ~64 KiB'a indir.
4. **Gerekirse Range yarıştırma:**
   - Yalnızca 1–3 hedefi tutturamazsa uygulanır.
   - Son parçanın kalanını ikinci bir bağlantı da çeker; ilk biten yazar, diğeri iptal edilir.
   - Fazladan indirme ≤ %15.
   - Yazım çakışması olmamalı: tek yazar kuralı.
- **Kabul:**
  - `slow1of3` (CLI) ≤ 1 sn, default ve equal8.
  - SHA-256 tutuyor.
  - Diğer 12 senaryoda fazladan indirme ≤ %2 ve süre gerilemesi ≤ %5.
  - Birim testleri: asimetrik bölme, kuyruk algılama, `SlowRuleMinWorkers` istisnası.

### 15c — Bağlantı reddi ve istek fırtınası (`max2`)
- İlk HTTP yanıtından önce kapanan bağlantıyı sınıflandır: TCP reddi, sıfırlama ya da bağlantı hatası, ama yalnızca diğer worker'lar ilerlerken.
- Bu durum `ConcurrencyController` için bir "sunucu bağlantı sınırı" sinyali olsun:
  - kapı (gate) o anki başarılı bağlantı sayısına düşer;
  - düşen worker'lar üstel beklemeye girmez, sırada beklemeye geçer;
  - kapı sonradan 429 mekanizmasındaki gibi kademeli artar.
- Tek başına çalışan bağlantının reddi (ağ gerçekten kopmuşsa) eskisi gibi geçici hata olarak kalır.
- **Kabul:**
  - `max2` ≤ 0,4 sn ve medyan istek sayısı ≤ 12.
  - `drop2m`, `max5reject` ve `gofile5`'te gerileme ≤ %5.
  - 429 testleri geçiyor.
- Hetzner `-c 8` 429 sorunu: aynı kökten mi, ayrı bir el denemesiyle bakılacak (kullanıcı ağı).

### 15d — Masaüstü varsayılanı (ölçüm sonrası karar)
- Aynı oturumda 4 ve 8 bağlantıyı dönüşümlü koş (`perconn2m`, `signed`, `fast32`, `gofile5`).
- Aynı sunucudan iki eşzamanlı indirme yap: host bütçesi 8 iken ikinci indirme aç kalıyor mu?
- Karar seçenekleri:
  - (a) Varsayılan 8, host bütçesi 16.
  - (b) Varsayılan 8, bütçe 8 + adil paylaşım.
  - (c) 4'te kal.
- **Kabul:** karar tablosu `DEGERLENDIRME.md`'de; değişiklik yapılırsa testleri yazıldı.

### 15e — Yeniden ölçüm ve rapor eki
- Etkilenen senaryolar: `slow1of3`, `max2`, `drop2m`, `max5reject`, `gofile5`, `perconn2m`, `big1g`, `tiny`.
- İstemciler: BoltFetch CLI, BoltFetch masaüstü, MDM CLI ve IDM; hepsi aynı koşuda.
- Konfigürasyonlar: default ve equal8, 5 tur.
- `RAPOR.md`'ye "Faz 15 sonrası" eki: önce/sonra tablosu.
- IDM/MDM ayar koruma ve geri yükleme kuralları aynen geçerli.

## Kapsam dışı (sonraya)
- `tiny` / `--add` açılış gecikmesi profili (öneri 4).
- `drop2m` ince ayarı (15b ve 15c'den sonra yeniden ölç).
- `big1g` araştırması.
- Çoklu ayna (multi-mirror) desteği: "açık ara" farkı gerçek hatta asıl buradan çıkar, ama ayrı bir faz konusu.

## Riskler
- Asimetrik bölme ve yarıştırma, resume journal ile parça kaydının tutarlılığını bozabilir. Journal testleri genişletilmeli.
- Bağlantı reddini sınır sinyali saymak, kararsız ağda bağlantı sayısını gereksiz düşürebilir. Bu yüzden "diğer worker'lar ilerlerken" şartı var.
- Watchdog kuyruk modu, gerçek dünyada kısa süreli hız dalgalanmalarında gereksiz bölme üretebilir. Bunu histerezis ve en az parça boyutu sınırlar.

---

## Codex incelemesi (2026-12-06) — sonuç
Codex taslağı kodla karşılaştırarak inceledi. Yedi önerinin hepsi kodla doğrulandı ve PLAN.md'deki Faz 15 planına işlendi:
1. **15a:** Kayıt iki hipoteze odaklandı; imzalı URL ve kimlik bilgileri kayda yazılmayacak. Düzenek değişiklikleri ayrı commit olarak 15a2'ye taşındı.
2. **15b:** Önce yalnızca dinamik bölmede son parça eşiği düşürülecek. `MinSplitBytes` ilk parça sayısını da belirlediği için ilk bölmeye dokunulmayacak. Asimetrik bölme ancak gerekirse yapılacak.
3. **Range yarıştırma** ayrı bir karar noktası oldu. Öncesinde bölme sırasında yazım ve öldür-devam et testleri yazılacak.
4. **15c:** Önce `-c 2` kontrol koşusu yapılacak. Sınır kalıcı olarak değil, süreli düşürülecek ve tek yoklama yapılacak. "TCP reddi" yerine daha doğru olan "HTTP öncesi kapanma" ifadesi kullanılacak.
5. **15d** motor adımlarından sonraya alındı. 8 bağlantıya geçmek ile adil paylaşım ayrı değişiklikler olarak ele alınacak.
6. **Ortak ölçüm protokolü:**
   - Eski ve yeni sürüm aynı oturumda, eşleştirilmiş koşulacak.
   - 1 saniyenin altındaki senaryolar için mutlak tolerans tanımlandı.
   - Fazladan indirmenin tanımı netleştirildi.
7. **Gerileme matrisi** adlandırıldı: `lat150`, `signed`, `fast32` ve `pause` eklendi.

Alınmayan öneri yok.
