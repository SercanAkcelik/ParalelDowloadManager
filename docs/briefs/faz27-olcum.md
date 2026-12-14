# Faz 27 — proof.ovh.net ölçümü (Opus, 2026-12-14 03:11 yerel)

- 02:59–03:10 arası sunucu bu IP'den TCP kabul etmedi (443/80 zaman aşımı); harici bir istemciden ECONNREFUSED. 03:11'de geri geldi.
- `curl -I`: `HTTP/1.1 200`, `Server: nginx`, `Content-Length: 1073741824`, `ETag: "6ab3e31f-40000000"`, `Last-Modified`, `Accept-Ranges: bytes`.
- `curl -r 0-0 -I`: `206 Partial Content`, `Content-Length: 1`. Orta aralık: `206`, `Content-Range: bytes 500000000-500000009/1073741824`.
- **İstek hız sınırı:** 5 sn arayla tekrarlanan küçük Range GET'ler sırayla `206`, `429 Too Many Requests` + `Retry-After: 10`, `206`, `429`, ...
  Yani IP başına yaklaşık **10 sn'de 1 yeni istek**. İkinci bir bağlantının ilk isteği 10 sn içinde gelirse 429 alır.
- Yorum: Range desteği tam (güçlü ETag, 206). "Tek bağlantı" sunucunun istek sınırından: 8 worker aynı anda istek atınca 7'si 429 alır.
  Kullanıcının testinde ~9 sn sonra sunucu IP'yi tümden düşürmeye geçti (TCP'yi kabul etmedi, ~10+ dk). Büyük olasılıkla 429'a rağmen
  tekrarlanan istekler (7 worker × yeniden deneme + devamdaki probe) nginx/anti-DDoS katmanında geçici engel tetikledi. Devamdaki
  `ProbeTimeout` bu engelin sonucu.
- Sonuç: Çoklu bağlantı bu sunucuda ancak `Retry-After`'a uyan, host düzeyinde tek tek açılan bağlantılarla mümkün
  (ör. her 10 sn'de bir worker ekleyip uzun ömürlü bağlantıyı tutmak). Asıl düzeltilecek: 429/Retry-After'da host genelinde geri çekilme
  (worker'lar ayrı ayrı yeniden denemesin), devamda bağlanamayan probe için geri çekilmeli yeniden deneme ve anlaşılır durum.
