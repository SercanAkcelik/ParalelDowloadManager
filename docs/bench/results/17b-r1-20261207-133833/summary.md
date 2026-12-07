# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 90 olculen + 18 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### gofile5

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 8.93 | 0.30 | 8.61-10.12 | 1.00 | 11.7 | 75 | 8 | 20 | 1.00 | 21/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 9.28 | 0.03 | 9.27-10.21 | 1.04 | 11.3 | 76 | 8 | 25 | 1.01 | 16/0/0/0 | 0.095 |

### max2

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.26 | 0.01 | 0.25-0.26 | 1.00 | 203.4 | 71 | 2 | 11 | 1.00 | 0/0/30/0 | - |
| BoltFetchCliBase | 5/5 | 0.42 | 0.02 | 0.35-0.57 | 1.64 | 124.4 | 118 | 2 | 27 | 1.00 | 0/0/30/0 | 0.012 |

### perconn2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.66 | 0.02 | 6.62-6.70 | 1.00 | 15.8 | 66 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.65 | 0.05 | 6.64-6.70 | 1.00 | 15.8 | 72 | 8 | 9 | 1.00 | 0/0/0/0 | 0.676 |

### signed

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.65 | 0.04 | 6.61-6.70 | 1.00 | 15.8 | 75 | 8 | 10 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.69 | 0.07 | 6.64-6.72 | 1.01 | 15.7 | 116 | 8 | 10 | 1.00 | 0/0/0/0 | 0.210 |

### fast32

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.97 | 0.06 | 6.92-7.02 | 1.00 | 77.1 | 69 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.93 | 0.02 | 6.90-8.39 | 0.99 | 77.5 | 65 | 8 | 9 | 1.00 | 0/0/0/0 | 0.296 |

### max5reject

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.29 | 0.03 | 0.25-0.37 | 1.00 | 361.1 | 62 | 5 | 15 | 1.01 | 0/0/15/0 | - |
| BoltFetchCliBase | 5/5 | 0.40 | 0.01 | 0.36-0.44 | 1.39 | 260.0 | 64 | 5 | 22 | 1.00 | 0/0/15/0 | 0.022 |

### drop2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.38 | 0.13 | 0.27-0.53 | 1.00 | 139.5 | 69 | 8 | 26 | 1.01 | 0/0/0/21 | - |
| BoltFetchCliBase | 5/5 | 0.36 | 0.08 | 0.26-0.45 | 0.95 | 147.6 | 83 | 8 | 25 | 1.00 | 0/0/0/20 | 0.835 |

### tiny

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.09 | 0.01 | 0.09-0.14 | 1.00 | 2.8 | 64 | 1 | 2 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 0.10 | 0.00 | 0.09-0.18 | 1.12 | 2.5 | 64 | 1 | 2 | 1.00 | 0/0/0/0 | 0.835 |

### lat150

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 3.69 | 0.01 | 3.68-3.70 | 1.00 | 28.4 | 65 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 3.70 | 0.04 | 3.67-3.76 | 1.00 | 28.3 | 74 | 8 | 9 | 1.00 | 0/0/0/0 | 0.531 |

