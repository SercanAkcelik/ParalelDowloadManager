# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 40 olculen + 8 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 2.36 | 1.32 | 0.85-2.38 | 1.00 | 14.2 | 83 | 8 | 24 | 1.02 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 8.34 | 0.04 | 8.33-8.39 | 3.54 | 4.0 | 68 | 8 | 17 | 1.04 | 0/0/0/0 | 0.012 |

### big1g

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 5.67 | 1.09 | 1.75-8.00 | 1.00 | 189.4 | 73 | 9 | 15 | 1.01 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 4.57 | 3.61 | 1.63-8.16 | 0.81 | 235.1 | 62 | 9 | 15 | 1.01 | 0/0/0/0 | 0.676 |

## Konfigurasyon (b): herkes 8 baglanti

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 2.34 | 1.45 | 0.87-2.44 | 1.00 | 14.3 | 62 | 8 | 23 | 1.03 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 8.35 | 0.04 | 8.33-8.40 | 3.57 | 4.0 | 71 | 8 | 15 | 1.00 | 0/0/0/0 | 0.012 |

### big1g

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 2.44 | 1.69 | 1.55-6.19 | 1.00 | 439.2 | 86 | 9 | 15 | 1.01 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 2.25 | 3.78 | 1.11-5.98 | 0.92 | 476.3 | 55 | 9 | 15 | 1.01 | 0/0/0/0 | 0.676 |

