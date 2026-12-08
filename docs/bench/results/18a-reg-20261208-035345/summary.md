# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 60 olculen + 12 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### perconn2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.65 | 0.06 | 6.63-6.71 | 1.00 | 15.8 | 58 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.68 | 0.04 | 6.64-6.71 | 1.01 | 15.7 | 95 | 8 | 9 | 1.00 | 0/0/0/0 | 0.835 |
| BoltFetchDesktop | 5/5 | 6.73 | 0.00 | 6.73-6.76 | 1.01 | 15.6 | 167 | 8 | 9 | 1.00 | 0/0/0/0 | 0.012 |

### tiny

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.09 | 0.03 | 0.07-0.10 | 1.00 | 3.0 | 56 | 1 | 2 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 0.11 | 0.06 | 0.07-0.17 | 1.29 | 2.3 | 70 | 1 | 2 | 1.00 | 0/0/0/0 | 0.296 |
| BoltFetchDesktop | 5/5 | 0.20 | 0.02 | 0.19-0.23 | 2.29 | 1.3 | 161 | 1 | 2 | 1.00 | 0/0/0/0 | 0.012 |

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.20 | 0.08 | 0.18-0.28 | 1.00 | 167.3 | 53 | 8 | 18 | 1.03 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 0.20 | 0.00 | 0.18-0.21 | 0.99 | 168.4 | 56 | 8 | 18 | 1.00 | 0/0/0/0 | 0.676 |
| BoltFetchDesktop | 5/5 | 0.32 | 0.05 | 0.31-0.40 | 1.61 | 104.2 | 212 | 8 | 18 | 1.01 | 0/0/0/0 | 0.012 |

### max2

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.24 | 0.05 | 0.21-0.28 | 1.00 | 219.6 | 67 | 2 | 12 | 1.00 | 0/0/30/0 | - |
| BoltFetchCliBase | 5/5 | 0.25 | 0.04 | 0.22-0.29 | 1.05 | 209.2 | 80 | 2 | 12 | 1.00 | 0/0/30/0 | 0.835 |
| BoltFetchDesktop | 5/5 | 0.39 | 0.17 | 0.36-0.56 | 1.62 | 135.7 | 164 | 2 | 10 | 1.00 | 0/0/40/0 | 0.012 |

