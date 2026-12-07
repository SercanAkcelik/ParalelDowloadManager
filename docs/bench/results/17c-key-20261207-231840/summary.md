# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 20 olculen + 4 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.46 | 0.09 | 0.39-0.50 | 1.00 | 73.5 | 93 | 8 | 17 | 1.02 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 0.93 | 0.10 | 0.87-1.27 | 2.03 | 36.2 | 84 | 8 | 27 | 1.00 | 0/0/0/0 | 0.012 |

### drop2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.24 | 0.08 | 0.20-0.88 | 1.00 | 214.7 | 90 | 8 | 25 | 1.00 | 0/0/0/20 | - |
| BoltFetchCliBase | 5/5 | 0.37 | 0.56 | 0.36-1.04 | 1.50 | 142.8 | 108 | 8 | 25 | 1.00 | 0/0/0/20 | 0.060 |

