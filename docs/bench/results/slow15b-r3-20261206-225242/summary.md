# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 20 olculen + 4 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.86 | 0.02 | 0.85-0.89 | 1.00 | 38.9 | 51 | 8 | 27 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 8.29 | 0.01 | 8.28-8.30 | 9.61 | 4.0 | 47 | 8 | 15 | 1.01 | 0/0/0/0 | 0.012 |

## Konfigurasyon (b): herkes 8 baglanti

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.86 | 0.02 | 0.85-0.87 | 1.00 | 38.8 | 46 | 8 | 27 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 8.30 | 0.02 | 8.28-8.31 | 9.60 | 4.0 | 56 | 8 | 15 | 1.00 | 0/0/0/0 | 0.012 |

