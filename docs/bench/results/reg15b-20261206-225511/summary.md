# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 260 olculen + 52 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### perconn2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.66 | 0.02 | 6.62-6.71 | 1.00 | 15.7 | 68 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.62 | 0.01 | 6.59-6.67 | 0.99 | 15.8 | 47 | 8 | 9 | 1.00 | 0/0/0/0 | 0.144 |

### lat150

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 3.67 | 0.04 | 3.65-3.72 | 1.00 | 28.6 | 57 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 3.66 | 0.06 | 3.64-3.83 | 1.00 | 28.7 | 40 | 8 | 9 | 1.00 | 0/0/0/0 | 0.835 |

### signed

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.64 | 0.05 | 6.60-6.68 | 1.00 | 15.8 | 46 | 8 | 10 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.65 | 0.03 | 6.61-6.69 | 1.00 | 15.8 | 55 | 8 | 10 | 1.00 | 0/0/0/0 | 0.403 |

### fast32

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.89 | 0.04 | 6.80-6.91 | 1.00 | 78.0 | 52 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.91 | 0.02 | 6.85-6.92 | 1.00 | 77.7 | 55 | 8 | 9 | 1.00 | 0/0/0/0 | 0.144 |

### drop2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.29 | 0.03 | 0.26-0.33 | 1.00 | 183.4 | 62 | 9 | 27 | 1.01 | 0/0/0/20 | - |
| BoltFetchCliBase | 5/5 | 0.32 | 0.08 | 0.24-0.40 | 1.10 | 166.2 | 81 | 8 | 25 | 1.00 | 0/0/0/20 | 0.676 |

### max5reject

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.29 | 0.02 | 0.26-0.38 | 1.00 | 359.7 | 63 | 6 | 22 | 1.00 | 0/0/15/0 | - |
| BoltFetchCliBase | 5/5 | 0.26 | 0.02 | 0.24-0.30 | 0.90 | 401.6 | 56 | 5 | 22 | 1.00 | 0/0/15/0 | 0.095 |

### gofile5

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 9.26 | 0.01 | 9.25-9.28 | 1.00 | 11.3 | 49 | 8 | 24 | 1.00 | 15/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 9.25 | 0.01 | 9.23-9.29 | 1.00 | 11.3 | 55 | 8 | 24 | 1.00 | 15/0/0/0 | 0.296 |

### tiny

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.09 | 0.04 | 0.07-0.15 | 1.00 | 2.9 | 70 | 1 | 2 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 0.10 | 0.03 | 0.07-0.18 | 1.15 | 2.5 | 66 | 1 | 2 | 1.00 | 0/0/0/0 | 0.835 |

### big1g

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 2.83 | 1.42 | 1.24-5.63 | 1.00 | 379.3 | 40 | 8 | 14 | 1.01 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 2.45 | 1.53 | 1.85-6.70 | 0.87 | 437.5 | 49 | 8 | 14 | 1.00 | 0/0/0/0 | 1.000 |

### norange

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 26.27 | 0.00 | 26.26-26.29 | 1.00 | 4.0 | 45 | 2 | 3 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 26.29 | 0.03 | 26.28-26.34 | 1.00 | 4.0 | 67 | 2 | 3 | 1.00 | 0/0/0/0 | 0.060 |

### line100

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 8.45 | 0.01 | 8.42-8.46 | 1.00 | 12.4 | 44 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 8.44 | 0.00 | 8.43-8.52 | 1.00 | 12.4 | 47 | 8 | 9 | 1.00 | 0/0/0/0 | 0.676 |

### pause

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 7.72 | 0.12 | 6.90-7.89 | 1.00 | 13.6 | 57 | 16 | 18 | 1.16 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 7.72 | 0.20 | 7.61-7.85 | 1.00 | 13.6 | 57 | 16 | 18 | 1.16 | 0/0/0/0 | 1.000 |

### max2

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.84 | 0.02 | 0.45-0.94 | 1.00 | 62.5 | 55 | 2 | 27 | 1.00 | 0/0/56/0 | - |
| BoltFetchCliBase | 5/5 | 0.84 | 0.01 | 0.45-0.87 | 1.00 | 62.5 | 56 | 2 | 27 | 1.00 | 0/0/56/0 | 0.835 |

## Konfigurasyon (b): herkes 8 baglanti

### perconn2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.62 | 0.01 | 6.62-6.64 | 1.00 | 15.8 | 47 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.65 | 0.05 | 6.59-6.71 | 1.00 | 15.8 | 55 | 8 | 9 | 1.00 | 0/0/0/0 | 0.296 |

### lat150

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 3.72 | 0.07 | 3.68-3.75 | 1.00 | 28.2 | 103 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 3.67 | 0.03 | 3.64-3.69 | 0.99 | 28.6 | 60 | 8 | 9 | 1.00 | 0/0/0/0 | 0.095 |

### signed

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.67 | 0.07 | 6.59-6.71 | 1.00 | 15.7 | 98 | 8 | 10 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.63 | 0.03 | 6.61-6.67 | 0.99 | 15.8 | 60 | 8 | 10 | 1.00 | 0/0/0/0 | 0.835 |

### fast32

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.92 | 0.04 | 6.89-6.96 | 1.00 | 77.6 | 53 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.91 | 0.05 | 6.81-6.93 | 1.00 | 77.7 | 50 | 8 | 9 | 1.00 | 0/0/0/0 | 0.210 |

### drop2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.26 | 0.01 | 0.22-0.36 | 1.00 | 202.0 | 49 | 8 | 26 | 1.01 | 0/0/0/20 | - |
| BoltFetchCliBase | 5/5 | 0.36 | 0.16 | 0.28-0.67 | 1.37 | 147.1 | 105 | 8 | 25 | 1.00 | 0/0/0/21 | 0.060 |

### max5reject

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.27 | 0.05 | 0.21-0.29 | 1.00 | 383.0 | 53 | 5 | 22 | 1.01 | 0/0/15/0 | - |
| BoltFetchCliBase | 5/5 | 0.31 | 0.04 | 0.27-0.32 | 1.13 | 339.0 | 83 | 5 | 21 | 1.00 | 0/0/15/0 | 0.095 |

### gofile5

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 9.33 | 0.03 | 9.30-10.30 | 1.00 | 11.2 | 121 | 8 | 23 | 1.01 | 16/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 9.27 | 0.03 | 9.24-10.22 | 0.99 | 11.3 | 63 | 8 | 24 | 1.00 | 16/0/0/0 | 0.144 |

### tiny

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.09 | 0.01 | 0.08-0.16 | 1.00 | 2.8 | 55 | 1 | 2 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 0.09 | 0.06 | 0.04-0.17 | 0.98 | 2.9 | 55 | 1 | 2 | 1.00 | 0/0/0/0 | 0.835 |

### big1g

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 1.71 | 0.21 | 0.98-2.78 | 1.00 | 629.3 | 59 | 9 | 15 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 2.78 | 3.18 | 2.01-6.99 | 1.63 | 386.3 | 49 | 9 | 14 | 1.00 | 0/0/0/0 | 0.037 |

### norange

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 26.28 | 0.05 | 26.26-26.34 | 1.00 | 4.0 | 55 | 2 | 3 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 26.30 | 0.04 | 26.25-26.34 | 1.00 | 4.0 | 56 | 2 | 3 | 1.00 | 0/0/0/0 | 1.000 |

### line100

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 8.46 | 0.04 | 8.45-8.62 | 1.00 | 12.4 | 54 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 8.46 | 0.04 | 8.43-8.56 | 1.00 | 12.4 | 53 | 8 | 9 | 1.00 | 0/0/0/0 | 0.403 |

### pause

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 7.02 | 0.74 | 6.91-7.86 | 1.00 | 14.9 | 88 | 16 | 18 | 1.04 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 7.79 | 0.80 | 6.83-7.81 | 1.11 | 13.5 | 64 | 16 | 18 | 1.17 | 0/0/0/0 | 1.000 |

### max2

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.85 | 0.02 | 0.42-1.70 | 1.00 | 61.4 | 56 | 2 | 27 | 1.00 | 0/0/61/0 | - |
| BoltFetchCliBase | 5/5 | 0.85 | 0.10 | 0.46-1.70 | 0.99 | 61.8 | 61 | 2 | 27 | 1.00 | 0/0/59/0 | 1.000 |

