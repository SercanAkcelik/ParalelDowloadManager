# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 40 olculen + 8 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### perconn2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.63 | 0.02 | 6.62-6.65 | 1.00 | 15.8 | 53 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.64 | 0.01 | 6.60-6.65 | 1.00 | 15.8 | 62 | 8 | 9 | 1.00 | 0/0/0/0 | 1.000 |

### tiny

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.10 | 0.08 | 0.09-0.17 | 1.00 | 2.5 | 71 | 1 | 2 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 0.10 | 0.02 | 0.09-0.20 | 0.98 | 2.6 | 61 | 1 | 2 | 1.00 | 0/0/0/0 | 1.000 |

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.21 | 0.01 | 0.17-0.62 | 1.00 | 156.6 | 68 | 8 | 18 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 0.22 | 0.07 | 0.19-0.34 | 1.01 | 154.6 | 53 | 8 | 18 | 1.04 | 0/0/0/0 | 1.000 |

### max2

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.24 | 0.05 | 0.23-0.34 | 1.00 | 215.8 | 55 | 2 | 12 | 1.00 | 0/0/30/0 | - |
| BoltFetchCliBase | 5/5 | 0.26 | 0.01 | 0.25-0.95 | 1.08 | 200.2 | 69 | 2 | 11 | 1.00 | 0/0/30/0 | 0.403 |

