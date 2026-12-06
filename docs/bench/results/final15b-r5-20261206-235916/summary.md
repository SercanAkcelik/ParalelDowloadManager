# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 40 olculen + 8 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.87 | 0.01 | 0.85-0.92 | 1.00 | 38.4 | 70 | 8 | 28 | 1.03 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 8.34 | 0.03 | 8.31-8.35 | 9.54 | 4.0 | 66 | 8 | 15 | 1.02 | 0/0/0/0 | 0.012 |

### big1g

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.26 | 0.66 | 1.92-7.17 | 1.00 | 171.6 | 64 | 8 | 13 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 2.97 | 2.62 | 1.44-4.73 | 0.48 | 361.1 | 63 | 8 | 15 | 1.01 | 0/0/0/0 | 0.060 |

## Konfigurasyon (b): herkes 8 baglanti

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.90 | 0.01 | 0.89-0.93 | 1.00 | 37.1 | 69 | 8 | 27 | 1.05 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 8.34 | 0.08 | 8.28-8.64 | 9.23 | 4.0 | 48 | 8 | 15 | 1.03 | 0/0/0/0 | 0.012 |

### big1g

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 2.80 | 1.20 | 1.38-3.37 | 1.00 | 383.3 | 74 | 8 | 14 | 1.01 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 3.46 | 2.83 | 1.19-6.05 | 1.23 | 310.7 | 60 | 8 | 14 | 1.00 | 0/0/0/0 | 0.296 |

