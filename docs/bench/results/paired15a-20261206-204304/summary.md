# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 280 olculen + 56 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### big1g

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 4.25 | 1.81 | 1.99-7.30 | 1.00 | 252.4 | 85 | 9 | 14 | 1.01 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 2.44 | 0.68 | 2.23-6.97 | 0.57 | 439.9 | 68 | 8 | 14 | 1.01 | 0/0/0/0 | 0.531 |

### perconn2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.69 | 0.22 | 6.61-6.87 | 1.00 | 15.7 | 87 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.71 | 0.06 | 6.62-6.86 | 1.00 | 15.6 | 89 | 8 | 9 | 1.00 | 0/0/0/0 | 1.000 |

### lat150

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 3.73 | 0.09 | 3.64-3.75 | 1.00 | 28.1 | 71 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 3.70 | 0.07 | 3.65-3.94 | 0.99 | 28.3 | 72 | 8 | 9 | 1.00 | 0/0/0/0 | 0.676 |

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 8.31 | 0.02 | 8.28-8.36 | 1.00 | 4.0 | 55 | 8 | 15 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 8.27 | 0.09 | 8.25-8.38 | 1.00 | 4.1 | 38 | 8 | 15 | 1.02 | 0/0/0/0 | 0.531 |

### max2

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.85 | 0.13 | 0.82-0.97 | 1.00 | 61.4 | 59 | 2 | 27 | 1.00 | 0/0/59/0 | - |
| BoltFetchCliBase | 5/5 | 0.87 | 0.12 | 0.41-1.70 | 1.02 | 60.3 | 52 | 2 | 27 | 1.00 | 0/0/62/0 | 1.000 |

### drop2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.31 | 0.05 | 0.24-0.35 | 1.00 | 170.0 | 87 | 8 | 25 | 1.00 | 0/0/0/20 | - |
| BoltFetchCliBase | 5/5 | 0.29 | 0.06 | 0.24-0.34 | 0.94 | 181.6 | 44 | 8 | 25 | 1.00 | 0/0/0/20 | 0.676 |

### tiny

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.06 | 0.01 | 0.05-0.09 | 1.00 | 4.3 | 39 | 1 | 2 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 0.07 | 0.01 | 0.06-0.10 | 1.12 | 3.9 | 43 | 1 | 2 | 1.00 | 0/0/0/0 | 0.296 |

### gofile5

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 9.26 | 0.02 | 9.22-9.41 | 1.00 | 11.3 | 49 | 8 | 24 | 1.00 | 15/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 9.23 | 0.03 | 9.21-9.28 | 1.00 | 11.4 | 48 | 8 | 24 | 1.00 | 15/0/0/0 | 0.295 |

### fast32

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.84 | 0.01 | 6.83-7.18 | 1.00 | 78.5 | 64 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.90 | 0.02 | 6.82-7.67 | 1.01 | 77.8 | 54 | 8 | 9 | 1.00 | 0/0/0/0 | 0.403 |

### norange

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 26.27 | 0.03 | 26.25-26.29 | 1.00 | 4.0 | 62 | 2 | 3 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 26.28 | 0.05 | 26.24-26.69 | 1.00 | 4.0 | 62 | 2 | 3 | 1.00 | 0/0/0/0 | 0.676 |

### line100

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 8.57 | 0.12 | 8.45-8.79 | 1.00 | 12.2 | 128 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 8.49 | 0.05 | 8.44-8.56 | 0.99 | 12.4 | 74 | 8 | 9 | 1.00 | 0/0/0/0 | 0.210 |

### signed

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.69 | 0.03 | 6.60-6.71 | 1.00 | 15.7 | 68 | 8 | 10 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.63 | 0.02 | 6.61-6.79 | 0.99 | 15.8 | 51 | 8 | 10 | 1.00 | 0/0/0/0 | 0.531 |

### max5reject

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.23 | 0.61 | 0.22-1.68 | 1.00 | 447.6 | 57 | 5 | 22 | 1.01 | 0/0/28/0 | - |
| BoltFetchCliBase | 5/5 | 0.30 | 0.01 | 0.26-1.14 | 1.28 | 349.2 | 92 | 5 | 21 | 1.00 | 0/0/22/0 | 0.531 |

### pause

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 7.82 | 0.04 | 7.75-7.83 | 1.00 | 13.4 | 65 | 16 | 18 | 1.17 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 7.75 | 0.02 | 7.68-7.78 | 0.99 | 13.5 | 52 | 16 | 18 | 1.17 | 0/0/0/0 | 0.022 |

## Konfigurasyon (b): herkes 8 baglanti

### big1g

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.59 | 2.23 | 4.61-7.74 | 1.00 | 162.9 | 157 | 8 | 13 | 1.01 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 4.83 | 2.40 | 1.28-6.31 | 0.73 | 222.3 | 118 | 8 | 13 | 1.01 | 0/0/0/0 | 0.144 |

### perconn2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.62 | 0.04 | 6.59-6.74 | 1.00 | 15.8 | 45 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.67 | 0.05 | 6.61-6.86 | 1.01 | 15.7 | 88 | 8 | 9 | 1.00 | 0/0/0/0 | 0.296 |

### lat150

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 3.69 | 0.12 | 3.67-3.92 | 1.00 | 28.4 | 71 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 3.72 | 0.15 | 3.64-3.94 | 1.01 | 28.2 | 69 | 8 | 9 | 1.00 | 0/0/0/0 | 1.000 |

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 8.36 | 0.05 | 8.34-8.41 | 1.00 | 4.0 | 47 | 8 | 14 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 8.29 | 0.09 | 8.28-8.38 | 0.99 | 4.1 | 47 | 8 | 15 | 1.00 | 0/0/0/0 | 0.210 |

### max2

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.88 | 0.15 | 0.83-1.66 | 1.00 | 59.5 | 58 | 2 | 27 | 1.00 | 0/0/60/0 | - |
| BoltFetchCliBase | 5/5 | 0.91 | 0.34 | 0.82-1.58 | 1.04 | 57.5 | 52 | 2 | 27 | 1.00 | 0/0/58/0 | 0.835 |

### drop2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.68 | 0.17 | 0.28-0.96 | 1.00 | 77.2 | 39 | 8 | 26 | 1.01 | 0/0/0/20 | - |
| BoltFetchCliBase | 5/5 | 0.37 | 0.09 | 0.28-0.84 | 0.54 | 142.2 | 51 | 8 | 26 | 1.01 | 0/0/0/20 | 0.296 |

### tiny

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.09 | 0.04 | 0.08-0.18 | 1.00 | 2.9 | 46 | 1 | 2 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 0.09 | 0.08 | 0.07-0.24 | 1.02 | 2.9 | 56 | 1 | 2 | 1.00 | 0/0/0/0 | 1.000 |

### gofile5

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 9.27 | 0.06 | 9.24-9.39 | 1.00 | 11.3 | 56 | 8 | 24 | 1.00 | 15/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 9.26 | 0.05 | 9.22-9.31 | 1.00 | 11.3 | 46 | 8 | 25 | 1.01 | 15/0/0/0 | 0.403 |

### fast32

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.91 | 0.23 | 6.81-7.35 | 1.00 | 77.7 | 54 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 7.42 | 0.34 | 6.98-8.62 | 1.08 | 72.3 | 47 | 8 | 9 | 1.00 | 0/0/0/0 | 0.060 |

### norange

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 26.27 | 0.03 | 26.25-26.98 | 1.00 | 4.0 | 57 | 2 | 3 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 26.29 | 0.03 | 26.28-26.37 | 1.00 | 4.0 | 61 | 2 | 3 | 1.00 | 0/0/0/0 | 0.296 |

### line100

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 8.58 | 0.07 | 8.48-8.73 | 1.00 | 12.2 | 70 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 8.54 | 0.11 | 8.45-8.62 | 1.00 | 12.3 | 68 | 8 | 9 | 1.00 | 0/0/0/0 | 0.531 |

### signed

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.69 | 0.07 | 6.64-6.76 | 1.00 | 15.7 | 67 | 8 | 10 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.73 | 0.04 | 6.70-6.78 | 1.01 | 15.6 | 121 | 8 | 10 | 1.00 | 0/0/0/0 | 0.210 |

### max5reject

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.53 | 0.22 | 0.29-0.58 | 1.00 | 197.5 | 119 | 5 | 21 | 1.00 | 0/0/25/0 | - |
| BoltFetchCliBase | 5/5 | 0.52 | 0.06 | 0.32-1.10 | 0.98 | 202.3 | 122 | 5 | 21 | 1.00 | 0/0/24/0 | 1.000 |

### pause

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.94 | 0.93 | 6.85-7.91 | 1.00 | 15.1 | 104 | 16 | 18 | 1.03 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 7.78 | 0.85 | 6.88-7.95 | 1.12 | 13.5 | 83 | 16 | 18 | 1.16 | 0/0/0/0 | 0.531 |

