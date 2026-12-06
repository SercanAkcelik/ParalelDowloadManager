# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 160 olculen + 32 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### max2

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.54 | 0.18 | 0.44-1.77 | 1.00 | 96.9 | 66 | 2 | 27 | 1.00 | 0/0/46/0 | - |
| BoltFetchCliBase | 5/5 | 0.85 | 0.03 | 0.80-0.88 | 1.57 | 61.8 | 68 | 2 | 27 | 1.00 | 0/0/59/0 | 0.144 |

### max5reject

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.34 | 0.01 | 0.23-1.17 | 1.00 | 306.3 | 61 | 5 | 21 | 1.00 | 0/0/15/0 | - |
| BoltFetchCliBase | 5/5 | 0.31 | 0.01 | 0.24-0.48 | 0.91 | 337.4 | 78 | 6 | 23 | 1.00 | 0/0/18/0 | 0.403 |

### drop2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.62 | 0.32 | 0.29-0.83 | 1.00 | 84.3 | 99 | 8 | 25 | 1.00 | 0/0/0/20 | - |
| BoltFetchCliBase | 5/5 | 0.26 | 0.22 | 0.26-0.83 | 0.42 | 201.1 | 56 | 9 | 26 | 1.01 | 0/0/0/20 | 0.210 |

### gofile5

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 9.26 | 0.04 | 9.22-9.29 | 1.00 | 11.3 | 63 | 8 | 25 | 1.01 | 15/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 9.27 | 0.02 | 9.25-9.32 | 1.00 | 11.3 | 64 | 8 | 24 | 1.00 | 15/0/0/0 | 0.403 |

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.91 | 0.07 | 0.84-1.20 | 1.00 | 37.0 | 57 | 8 | 27 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 0.86 | 0.04 | 0.85-1.09 | 0.95 | 39.0 | 61 | 8 | 27 | 1.00 | 0/0/0/0 | 1.000 |

### perconn2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.63 | 0.04 | 6.61-6.71 | 1.00 | 15.8 | 53 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.65 | 0.08 | 6.61-6.71 | 1.00 | 15.8 | 60 | 8 | 9 | 1.00 | 0/0/0/0 | 1.000 |

### tiny

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.13 | 0.06 | 0.08-0.16 | 1.00 | 2.0 | 94 | 1 | 2 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 0.09 | 0.07 | 0.07-0.15 | 0.66 | 3.0 | 63 | 1 | 2 | 1.00 | 0/0/0/0 | 0.296 |

### lat150

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 3.68 | 0.01 | 3.67-3.70 | 1.00 | 28.5 | 56 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 3.69 | 0.02 | 3.67-3.79 | 1.00 | 28.4 | 62 | 8 | 9 | 1.00 | 0/0/0/0 | 0.403 |

## Konfigurasyon (b): herkes 8 baglanti

### max2

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.54 | 0.44 | 0.45-0.98 | 1.00 | 96.4 | 69 | 2 | 27 | 1.00 | 0/0/37/0 | - |
| BoltFetchCliBase | 5/5 | 0.86 | 0.03 | 0.83-0.88 | 1.57 | 61.3 | 52 | 2 | 27 | 1.00 | 0/0/58/0 | 0.676 |

### max5reject

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.43 | 0.69 | 0.31-1.23 | 1.00 | 242.8 | 91 | 5 | 21 | 1.00 | 0/0/15/0 | - |
| BoltFetchCliBase | 5/5 | 0.25 | 0.02 | 0.23-0.29 | 0.57 | 423.6 | 47 | 5 | 23 | 1.01 | 0/0/15/0 | 0.012 |

### drop2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.34 | 0.07 | 0.25-0.38 | 1.00 | 154.9 | 71 | 8 | 25 | 1.00 | 0/0/0/20 | - |
| BoltFetchCliBase | 5/5 | 0.29 | 0.08 | 0.28-0.40 | 0.87 | 178.8 | 58 | 8 | 25 | 1.00 | 0/0/0/20 | 1.000 |

### gofile5

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 9.29 | 0.03 | 9.23-9.34 | 1.00 | 11.3 | 67 | 8 | 24 | 1.01 | 15/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 9.30 | 0.05 | 9.25-10.23 | 1.00 | 11.3 | 62 | 8 | 24 | 1.00 | 16/0/0/0 | 0.531 |

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.88 | 0.05 | 0.84-1.18 | 1.00 | 38.2 | 60 | 8 | 27 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 0.87 | 0.05 | 0.85-0.95 | 0.99 | 38.6 | 51 | 8 | 23 | 1.00 | 0/0/0/0 | 0.835 |

### perconn2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.65 | 0.05 | 6.61-6.67 | 1.00 | 15.8 | 68 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.68 | 0.06 | 6.63-6.72 | 1.00 | 15.7 | 88 | 8 | 9 | 1.00 | 0/0/0/0 | 0.210 |

### tiny

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.12 | 0.08 | 0.07-0.18 | 1.00 | 2.2 | 81 | 1 | 2 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 0.09 | 0.05 | 0.07-0.15 | 0.74 | 3.0 | 59 | 1 | 2 | 1.00 | 0/0/0/0 | 0.531 |

### lat150

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 3.70 | 0.01 | 3.69-3.72 | 1.00 | 28.4 | 46 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 3.68 | 0.01 | 3.66-3.70 | 1.00 | 28.5 | 44 | 8 | 9 | 1.00 | 0/0/0/0 | 0.060 |

