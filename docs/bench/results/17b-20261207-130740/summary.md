# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 90 olculen + 18 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### gofile5

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 8.69 | 0.32 | 8.63-8.96 | 1.00 | 12.1 | 79 | 8 | 20 | 1.00 | 20/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 9.28 | 0.03 | 9.25-10.21 | 1.07 | 11.3 | 77 | 8 | 24 | 1.00 | 16/0/0/0 | 0.012 |

### max2

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.29 | 0.06 | 0.21-0.36 | 1.00 | 180.9 | 67 | 2 | 12 | 1.00 | 0/0/33/0 | - |
| BoltFetchCliBase | 5/5 | 0.92 | 0.37 | 0.40-0.93 | 3.16 | 57.2 | 62 | 2 | 27 | 1.00 | 0/0/30/0 | 0.012 |

### perconn2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.69 | 0.06 | 6.65-6.73 | 1.00 | 15.7 | 91 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.64 | 0.14 | 6.59-6.81 | 0.99 | 15.8 | 54 | 8 | 9 | 1.00 | 0/0/0/0 | 0.676 |

### signed

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.66 | 0.02 | 6.64-6.69 | 1.00 | 15.8 | 66 | 8 | 10 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.66 | 0.00 | 6.64-6.70 | 1.00 | 15.7 | 82 | 8 | 10 | 1.00 | 0/0/0/0 | 0.676 |

### fast32

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.93 | 0.01 | 6.93-7.78 | 1.00 | 77.4 | 70 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.97 | 0.08 | 6.86-7.00 | 1.00 | 77.1 | 110 | 8 | 9 | 1.00 | 0/0/0/0 | 1.000 |

### max5reject

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.28 | 0.02 | 0.27-0.39 | 1.00 | 374.3 | 64 | 5 | 15 | 1.01 | 0/0/15/0 | - |
| BoltFetchCliBase | 5/5 | 0.41 | 0.03 | 0.35-0.45 | 1.47 | 253.9 | 109 | 5 | 22 | 1.00 | 0/0/15/0 | 0.022 |

### drop2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.28 | 0.01 | 0.26-0.37 | 1.00 | 190.1 | 62 | 8 | 25 | 1.00 | 0/0/0/20 | - |
| BoltFetchCliBase | 5/5 | 0.38 | 0.06 | 0.32-0.39 | 1.39 | 136.7 | 99 | 9 | 25 | 1.01 | 0/0/0/21 | 0.037 |

### tiny

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.09 | 0.02 | 0.09-0.11 | 1.00 | 2.9 | 62 | 1 | 2 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 0.09 | 0.01 | 0.09-0.11 | 1.01 | 2.9 | 64 | 1 | 2 | 1.00 | 0/0/0/0 | 0.600 |

### lat150

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 3.68 | 0.06 | 3.67-3.74 | 1.00 | 28.5 | 76 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 3.70 | 0.03 | 3.69-3.73 | 1.01 | 28.3 | 69 | 8 | 9 | 1.00 | 0/0/0/0 | 0.676 |

