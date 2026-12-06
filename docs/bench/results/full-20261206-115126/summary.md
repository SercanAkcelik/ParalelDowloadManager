# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 630 olculen + 126 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### big1g

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 1.55 | 0.11 | 1.46-5.71 | 1.00 | 693.5 | 70 | 8 | 14 | 1.01 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 1.22 | 0.16 | 1.07-1.39 | 0.79 | 882.7 | 346 | 5 | 9 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 0/5 | - | - | - | - | - | - | - | - | - | 0/0/0/0 | - |
| MdmCli | 5/5 | 1.26 | 0.19 | 1.20-1.50 | 0.81 | 855.5 | 61 | 12 | 28 | 1.02 | 0/0/0/0 | 0.022 |
| MdmApp | 5/5 | 1.26 | 0.09 | 1.23-2.96 | 0.82 | 851.0 | 30 | 12 | 24 | 1.01 | 0/0/0/0 | 0.095 |

### perconn2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.67 | 0.05 | 6.61-6.71 | 1.00 | 15.7 | 96 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 13.45 | 0.03 | 13.44-13.54 | 2.02 | 7.8 | 338 | 4 | 5 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 0/5 | - | - | - | - | - | - | - | - | - | 0/0/0/0 | - |
| MdmCli | 5/5 | 6.64 | 0.05 | 6.62-6.67 | 1.00 | 15.8 | 76 | 8 | 12 | 1.00 | 0/0/0/0 | 0.296 |
| MdmApp | 5/5 | 6.62 | 0.02 | 6.58-6.63 | 0.99 | 15.8 | 44 | 8 | 11 | 1.00 | 0/0/0/0 | 0.060 |

### lat150

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 3.66 | 0.02 | 3.65-3.68 | 1.00 | 28.6 | 59 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 7.21 | 0.02 | 7.18-7.26 | 1.97 | 14.6 | 339 | 4 | 5 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 0/5 | - | - | - | - | - | - | - | - | - | 0/0/0/0 | - |
| MdmCli | 5/5 | 4.00 | 0.09 | 3.94-4.32 | 1.09 | 26.2 | 52 | 15 | 23 | 1.01 | 0/0/0/0 | 0.012 |
| MdmApp | 5/5 | 3.93 | 0.02 | 3.89-3.95 | 1.07 | 26.7 | 29 | 13 | 20 | 1.00 | 0/0/0/0 | 0.012 |

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 8.29 | 0.01 | 8.28-8.32 | 1.00 | 4.0 | 50 | 8 | 15 | 1.02 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 8.59 | 0.02 | 8.57-8.61 | 1.04 | 3.9 | 337 | 4 | 11 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 0/5 | - | - | - | - | - | - | - | - | - | 0/0/0/0 | - |
| MdmCli | 5/5 | 0.26 | 0.02 | 0.22-0.30 | 0.03 | 128.1 | 69 | 12 | 46 | 1.15 | 0/0/0/0 | 0.012 |
| MdmApp | 5/5 | 0.22 | 0.02 | 0.21-0.24 | 0.03 | 152.9 | 33 | 12 | 46 | 1.13 | 0/0/0/0 | 0.012 |

### max2

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.84 | 0.07 | 0.49-0.91 | 1.00 | 62.7 | 102 | 2 | 27 | 1.00 | 0/0/58/0 | - |
| BoltFetchDesktop | 5/5 | 0.51 | 0.01 | 0.50-0.60 | 0.61 | 103.4 | 341 | 2 | 13 | 1.00 | 0/0/10/0 | 0.144 |
| IDM | 0/5 | - | - | - | - | - | - | - | - | - | 0/0/0/0 | - |
| MdmCli | 5/5 | 0.32 | 0.08 | 0.17-0.41 | 0.38 | 163.4 | 71 | 4 | 8 | 1.05 | 0/0/71/0 | 0.012 |
| MdmApp | 5/5 | 0.23 | 0.05 | 0.15-0.36 | 0.28 | 227.8 | 39 | 4 | 11 | 1.06 | 0/0/68/0 | 0.012 |

### drop2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.28 | 0.06 | 0.23-0.39 | 1.00 | 186.1 | 68 | 8 | 25 | 1.00 | 0/0/0/20 | - |
| BoltFetchDesktop | 5/5 | 0.54 | 0.03 | 0.54-0.58 | 1.93 | 96.6 | 333 | 4 | 15 | 1.00 | 0/0/0/10 | 0.012 |
| IDM | 0/5 | - | - | - | - | - | - | - | - | - | 0/0/0/0 | - |
| MdmCli | 5/5 | 0.18 | 0.02 | 0.15-0.24 | 0.64 | 291.4 | 71 | 15 | 36 | 1.12 | 0/0/0/28 | 0.022 |
| MdmApp | 5/5 | 0.15 | 0.00 | 0.15-0.17 | 0.54 | 344.7 | 40 | 15 | 38 | 1.12 | 0/0/0/29 | 0.012 |

### tiny

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.08 | 0.05 | 0.08-0.14 | 1.00 | 3.4 | 63 | 1 | 2 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 0.38 | 0.03 | 0.36-0.47 | 4.96 | 0.7 | 335 | 1 | 2 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 0/5 | - | - | - | - | - | - | - | - | - | 0/0/0/0 | - |
| MdmCli | 5/5 | 0.09 | 0.01 | 0.08-0.11 | 1.23 | 2.8 | 78 | 4 | 4 | 2.00 | 0/0/0/0 | 0.675 |
| MdmApp | 5/5 | 0.06 | 0.01 | 0.05-0.08 | 0.82 | 4.2 | 24 | 2 | 3 | 1.75 | 0/0/0/0 | 0.012 |

### gofile5

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 9.25 | 0.04 | 9.24-9.30 | 1.00 | 11.3 | 52 | 8 | 24 | 1.00 | 15/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 10.84 | 0.02 | 10.82-10.86 | 1.17 | 9.7 | 344 | 4 | 5 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 0/5 | - | - | - | - | - | - | - | - | - | 0/0/0/0 | - |
| MdmCli | 5/5 | 8.86 | 0.14 | 8.64-9.06 | 0.96 | 11.8 | 62 | 12 | 39 | 1.00 | 102/0/0/0 | 0.012 |
| MdmApp | 5/5 | 8.79 | 0.21 | 8.42-8.83 | 0.95 | 11.9 | 32 | 10 | 20 | 1.00 | 8/0/0/0 | 0.012 |

### fast32

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.90 | 0.07 | 6.84-6.96 | 1.00 | 77.8 | 49 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 13.83 | 0.01 | 13.78-13.89 | 2.01 | 38.8 | 357 | 4 | 5 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 0/5 | - | - | - | - | - | - | - | - | - | 0/0/0/0 | - |
| MdmCli | 5/5 | 6.87 | 0.10 | 6.82-6.95 | 1.00 | 78.2 | 79 | 8 | 8 | 1.00 | 0/0/0/0 | 0.296 |
| MdmApp | 5/5 | 10.77 | 3.90 | 6.79-10.79 | 1.56 | 49.8 | 24 | 11 | 24 | 1.00 | 0/0/0/0 | 0.531 |

### norange

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 26.29 | 0.05 | 26.26-26.36 | 1.00 | 4.0 | 46 | 2 | 3 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 26.58 | 0.03 | 26.55-26.60 | 1.01 | 3.9 | 367 | 2 | 3 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 0/5 | - | - | - | - | - | - | - | - | - | 0/0/0/0 | - |
| MdmCli | 5/5 | 26.30 | 0.02 | 26.25-26.31 | 1.00 | 4.0 | 95 | 8 | 8 | 1.01 | 0/0/0/0 | 1.000 |
| MdmApp | 5/5 | 26.27 | 0.01 | 26.24-26.28 | 1.00 | 4.0 | 38 | 8 | 8 | 1.01 | 0/0/0/0 | 0.144 |

### line100

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 8.57 | 0.02 | 8.55-8.61 | 1.00 | 12.2 | 105 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 9.15 | 0.11 | 8.72-9.27 | 1.07 | 11.5 | 697 | 4 | 5 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 0/5 | - | - | - | - | - | - | - | - | - | 0/0/0/0 | - |
| MdmCli | 5/5 | 8.60 | 0.05 | 8.58-8.66 | 1.00 | 12.2 | 134 | 17 | 21 | 1.00 | 0/0/0/0 | 0.060 |
| MdmApp | 5/5 | 8.56 | 0.01 | 8.55-8.58 | 1.00 | 12.3 | 71 | 16 | 25 | 1.00 | 0/0/0/0 | 0.296 |

### signed

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.71 | 0.03 | 6.69-6.80 | 1.00 | 15.6 | 113 | 8 | 10 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 13.90 | 0.02 | 13.88-13.93 | 2.07 | 7.5 | 728 | 4 | 6 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 0/5 | - | - | - | - | - | - | - | - | - | 0/0/0/0 | - |
| MdmCli | 5/5 | 6.78 | 0.00 | 6.75-6.83 | 1.01 | 15.5 | 144 | 8 | 14 | 1.00 | 0/11/0/0 | 0.095 |
| MdmApp | 5/5 | 6.71 | 0.08 | 6.68-6.84 | 1.00 | 15.6 | 69 | 9 | 18 | 1.00 | 0/12/0/0 | 1.000 |

### max5reject

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.65 | 0.13 | 0.33-0.95 | 1.00 | 162.1 | 111 | 5 | 21 | 1.00 | 0/0/18/0 | - |
| BoltFetchDesktop | 5/5 | 1.13 | 0.04 | 1.04-1.29 | 1.75 | 92.6 | 845 | 4 | 6 | 1.01 | 0/0/0/0 | 0.012 |
| IDM | 0/5 | - | - | - | - | - | - | - | - | - | 0/0/0/0 | - |
| MdmCli | 5/5 | 0.57 | 0.01 | 0.46-0.94 | 0.88 | 183.5 | 138 | 11 | 18 | 1.09 | 0/0/53/0 | 0.835 |
| MdmApp | 5/5 | 0.52 | 0.22 | 0.35-1.28 | 0.80 | 203.1 | 77 | 11 | 17 | 1.12 | 0/0/56/0 | 1.000 |

### pause

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 7.87 | 0.12 | 7.76-7.98 | 1.00 | 13.3 | 108 | 16 | 18 | 1.15 | 0/0/0/0 | - |
| MdmCli | 5/5 | 8.00 | 0.07 | 7.88-8.08 | 1.02 | 13.1 | 125 | 16 | 18 | 1.17 | 0/0/0/0 | 0.060 |

## Konfigurasyon (b): herkes 8 baglanti

### big1g

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 3.00 | 0.32 | 2.47-9.61 | 1.00 | 357.9 | 132 | 8 | 14 | 1.01 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 3.23 | 0.41 | 2.74-3.51 | 1.08 | 332.6 | 695 | 9 | 14 | 1.00 | 0/0/0/0 | 0.676 |
| IDM | 0/5 | - | - | - | - | - | - | - | - | - | 0/0/0/0 | - |
| MdmCli | 5/5 | 2.97 | 0.02 | 2.91-3.24 | 0.99 | 361.6 | 144 | 11 | 21 | 1.01 | 0/0/0/0 | 1.000 |

### perconn2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.73 | 0.02 | 6.70-6.74 | 1.00 | 15.6 | 102 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 7.41 | 0.06 | 7.33-7.46 | 1.10 | 14.1 | 796 | 8 | 9 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 0/5 | - | - | - | - | - | - | - | - | - | 0/0/0/0 | - |
| MdmCli | 5/5 | 6.75 | 0.01 | 6.72-6.80 | 1.00 | 15.5 | 124 | 9 | 15 | 1.00 | 0/0/0/0 | 0.060 |

### lat150

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 3.77 | 0.03 | 3.74-3.82 | 1.00 | 27.8 | 103 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 4.42 | 0.03 | 4.33-4.44 | 1.17 | 23.7 | 753 | 8 | 9 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 0/5 | - | - | - | - | - | - | - | - | - | 0/0/0/0 | - |
| MdmCli | 5/5 | 4.14 | 0.05 | 4.05-4.20 | 1.10 | 25.3 | 140 | 15 | 19 | 1.00 | 0/0/0/0 | 0.012 |

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 8.41 | 0.01 | 8.40-8.42 | 1.00 | 4.0 | 118 | 8 | 15 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 9.12 | 0.10 | 9.01-9.21 | 1.08 | 3.7 | 827 | 8 | 15 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 0/5 | - | - | - | - | - | - | - | - | - | 0/0/0/0 | - |
| MdmCli | 5/5 | 0.47 | 0.02 | 0.39-0.55 | 0.06 | 72.0 | 137 | 11 | 42 | 1.11 | 0/0/0/0 | 0.012 |

### max2

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 1.03 | 0.03 | 1.00-1.10 | 1.00 | 50.8 | 117 | 2 | 27 | 1.00 | 0/0/58/0 | - |
| BoltFetchDesktop | 5/5 | 1.65 | 0.03 | 1.60-1.78 | 1.60 | 31.9 | 699 | 2 | 27 | 1.00 | 0/0/60/0 | 0.012 |
| IDM | 0/5 | - | - | - | - | - | - | - | - | - | 0/0/0/0 | - |
| MdmCli | 5/5 | 0.57 | 0.06 | 0.49-0.74 | 0.55 | 91.7 | 155 | 4 | 11 | 1.05 | 0/0/72/0 | 0.012 |

### drop2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.47 | 0.07 | 0.42-0.66 | 1.00 | 111.0 | 116 | 8 | 25 | 1.00 | 0/0/0/20 | - |
| BoltFetchDesktop | 5/5 | 1.12 | 0.11 | 1.05-1.26 | 2.38 | 46.7 | 769 | 8 | 25 | 1.00 | 0/0/0/21 | 0.012 |
| IDM | 0/5 | - | - | - | - | - | - | - | - | - | 0/0/0/0 | - |
| MdmCli | 5/5 | 0.38 | 0.05 | 0.32-0.43 | 0.80 | 138.5 | 122 | 15 | 36 | 1.14 | 0/0/0/32 | 0.022 |

### tiny

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.18 | 0.02 | 0.17-0.28 | 1.00 | 1.4 | 122 | 1 | 2 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 0.81 | 0.05 | 0.73-0.92 | 4.38 | 0.3 | 729 | 1 | 2 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 0/5 | - | - | - | - | - | - | - | - | - | 0/0/0/0 | - |
| MdmCli | 5/5 | 0.18 | 0.03 | 0.15-0.22 | 0.96 | 1.5 | 131 | 3 | 4 | 1.91 | 0/0/0/0 | 0.531 |

### gofile5

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 9.36 | 0.05 | 9.31-10.33 | 1.00 | 11.2 | 95 | 8 | 24 | 1.00 | 16/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 10.00 | 0.06 | 9.98-10.05 | 1.07 | 10.5 | 736 | 8 | 22 | 1.00 | 15/0/0/0 | 0.144 |
| IDM | 0/5 | - | - | - | - | - | - | - | - | - | 0/0/0/0 | - |
| MdmCli | 5/5 | 9.21 | 0.17 | 9.07-9.36 | 0.98 | 11.4 | 141 | 11 | 38 | 1.00 | 107/0/0/0 | 0.060 |

### fast32

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 7.37 | 0.31 | 7.13-7.96 | 1.00 | 72.9 | 137 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 7.74 | 0.05 | 7.71-7.80 | 1.05 | 69.4 | 797 | 8 | 9 | 1.00 | 0/0/0/0 | 0.144 |
| IDM | 0/5 | - | - | - | - | - | - | - | - | - | 0/0/0/0 | - |
| MdmCli | 5/5 | 7.10 | 0.13 | 6.90-7.55 | 0.96 | 75.6 | 140 | 9 | 13 | 1.00 | 0/0/0/0 | 0.210 |

### norange

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 26.36 | 0.03 | 26.33-26.39 | 1.00 | 4.0 | 113 | 2 | 3 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 27.02 | 0.06 | 26.97-27.15 | 1.03 | 3.9 | 745 | 2 | 3 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 0/5 | - | - | - | - | - | - | - | - | - | 0/0/0/0 | - |
| MdmCli | 5/5 | 26.39 | 0.03 | 26.34-26.42 | 1.00 | 4.0 | 138 | 8 | 8 | 1.01 | 0/0/0/0 | 0.095 |

### line100

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 8.60 | 0.08 | 8.57-8.74 | 1.00 | 12.2 | 120 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 9.16 | 0.10 | 9.13-9.42 | 1.07 | 11.4 | 680 | 8 | 9 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 4/5 | 9.45 | 0.46 | 9.32-10.59 | 1.10 | 11.1 | 710 | 12 | 12 | 1.01 | 0/0/0/0 | 0.020 |
| MdmCli | 5/5 | 8.63 | 0.02 | 8.59-8.69 | 1.00 | 12.1 | 160 | 12 | 13 | 1.01 | 0/0/0/0 | 0.835 |

IDM: bu senaryoda kapatilan deneme surumu penceresi sayisi: 4.


### signed

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.71 | 0.01 | 6.70-6.73 | 1.00 | 15.6 | 94 | 8 | 10 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 7.27 | 0.03 | 7.22-7.34 | 1.08 | 14.4 | 663 | 8 | 10 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 4/5 | 8.49 | 0.19 | 8.22-8.77 | 1.27 | 12.4 | 750 | 10 | 10 | 1.01 | 0/0/0/0 | 0.020 |
| MdmCli | 5/5 | 6.76 | 0.03 | 6.72-6.79 | 1.01 | 15.5 | 119 | 8 | 15 | 1.00 | 0/6/0/0 | 0.022 |

### max5reject

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.50 | 0.02 | 0.45-0.72 | 1.00 | 209.6 | 99 | 5 | 21 | 1.00 | 0/0/18/0 | - |
| BoltFetchDesktop | 5/5 | 1.08 | 0.08 | 1.04-1.29 | 2.17 | 96.7 | 680 | 5 | 21 | 1.00 | 0/0/15/0 | 0.012 |
| IDM | 3/5 | 1.92 | 0.19 | 1.80-2.17 | 3.83 | 54.8 | 799 | 5 | 5 | 1.02 | 0/0/0/0 | 0.037 |
| MdmCli | 5/5 | 0.56 | 0.03 | 0.49-0.64 | 1.13 | 186.0 | 121 | 12 | 21 | 1.12 | 0/0/57/0 | 0.403 |

### pause

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 7.93 | 0.05 | 7.86-7.98 | 1.00 | 13.2 | 90 | 16 | 18 | 1.16 | 0/0/0/0 | - |
| MdmCli | 5/5 | 8.05 | 0.04 | 8.02-8.09 | 1.02 | 13.0 | 129 | 16 | 17 | 1.18 | 0/0/0/0 | 0.012 |

## Gercek internet (sunucu sayaci yok; yalniz uctan uca; hat sinirina dayanir)

### inet-github

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 12.55 | 1.05 | 12.49-13.66 | 1.00 | 8.9 | - | - | - | - | -/-/-/- | - |
| BoltFetchDesktop | 5/5 | 14.51 | 1.34 | 13.46-18.70 | 1.16 | 7.7 | - | - | - | - | -/-/-/- | 0.095 |
| IDM | 0/5 | - | - | - | - | - | - | - | - | - | -/-/-/- | - |
| MdmCli | 5/5 | 10.37 | 0.42 | 10.10-10.73 | 0.83 | 10.7 | - | - | - | - | -/-/-/- | 0.012 |
| MdmApp | 5/5 | 10.45 | 0.58 | 9.76-10.78 | 0.83 | 10.6 | - | - | - | - | -/-/-/- | 0.012 |

## Atlananlar / notlar

- inet-hetzner HEAD basarisiz: atlandi
- MdmApp baglanti sayisi ayarlanamiyor: equal8 konfiginde atlandi.

## Basarisiz turlar

| konfig | senaryo | istemci | tur | neden |
|---|---|---|---|---|
| default | big1g | IDM | 2 | zaman asimi (53 sn) |
| default | big1g | IDM | 3 | zaman asimi (53 sn) |
| default | big1g | IDM | 4 | zaman asimi (53 sn) |
| default | big1g | IDM | 5 | zaman asimi (53 sn) |
| default | big1g | IDM | 6 | zaman asimi (53 sn) |
| default | perconn2m | IDM | 2 | zaman asimi (99 sn) |
| default | perconn2m | IDM | 3 | zaman asimi (99 sn) |
| default | perconn2m | IDM | 4 | zaman asimi (99 sn) |
| default | perconn2m | IDM | 5 | zaman asimi (99 sn) |
| default | perconn2m | IDM | 6 | zaman asimi (99 sn) |
| default | lat150 | IDM | 2 | zaman asimi (90 sn) |
| default | lat150 | IDM | 3 | zaman asimi (90 sn) |
| default | lat150 | IDM | 4 | zaman asimi (90 sn) |
| default | lat150 | IDM | 5 | zaman asimi (90 sn) |
| default | lat150 | IDM | 6 | zaman asimi (90 sn) |
| default | slow1of3 | IDM | 2 | zaman asimi (132 sn) |
| default | slow1of3 | IDM | 3 | zaman asimi (132 sn) |
| default | slow1of3 | IDM | 4 | zaman asimi (132 sn) |
| default | slow1of3 | IDM | 5 | zaman asimi (132 sn) |
| default | slow1of3 | IDM | 6 | zaman asimi (132 sn) |
| default | max2 | IDM | 2 | zaman asimi (30 sn) |
| default | max2 | IDM | 3 | zaman asimi (30 sn) |
| default | max2 | IDM | 4 | zaman asimi (30 sn) |
| default | max2 | IDM | 5 | zaman asimi (30 sn) |
| default | max2 | IDM | 6 | zaman asimi (30 sn) |
| default | drop2m | IDM | 2 | zaman asimi (30 sn) |
| default | drop2m | IDM | 3 | zaman asimi (30 sn) |
| default | drop2m | IDM | 4 | zaman asimi (30 sn) |
| default | drop2m | IDM | 5 | zaman asimi (30 sn) |
| default | drop2m | IDM | 6 | zaman asimi (30 sn) |
| default | tiny | IDM | 2 | zaman asimi (30 sn) |
| default | tiny | IDM | 3 | zaman asimi (30 sn) |
| default | tiny | IDM | 4 | zaman asimi (30 sn) |
| default | tiny | IDM | 5 | zaman asimi (30 sn) |
| default | tiny | IDM | 6 | zaman asimi (30 sn) |
| default | gofile5 | IDM | 2 | zaman asimi (83 sn) |
| default | gofile5 | IDM | 3 | zaman asimi (83 sn) |
| default | gofile5 | IDM | 4 | zaman asimi (83 sn) |
| default | gofile5 | IDM | 5 | zaman asimi (83 sn) |
| default | gofile5 | IDM | 6 | zaman asimi (83 sn) |
| default | fast32 | IDM | 2 | zaman asimi (101 sn) |
| default | fast32 | IDM | 3 | zaman asimi (101 sn) |
| default | fast32 | IDM | 4 | zaman asimi (101 sn) |
| default | fast32 | IDM | 5 | zaman asimi (101 sn) |
| default | fast32 | IDM | 6 | zaman asimi (101 sn) |
| default | norange | IDM | 2 | zaman asimi (60 sn) |
| default | norange | IDM | 3 | zaman asimi (60 sn) |
| default | norange | IDM | 4 | zaman asimi (60 sn) |
| default | norange | IDM | 5 | zaman asimi (60 sn) |
| default | norange | IDM | 6 | zaman asimi (60 sn) |
| default | line100 | IDM | 2 | zaman asimi (46 sn) |
| default | line100 | IDM | 3 | zaman asimi (46 sn) |
| default | line100 | IDM | 4 | zaman asimi (46 sn) |
| default | line100 | IDM | 5 | zaman asimi (46 sn) |
| default | line100 | IDM | 6 | zaman asimi (46 sn) |
| default | signed | IDM | 2 | zaman asimi (99 sn) |
| default | signed | IDM | 3 | zaman asimi (99 sn) |
| default | signed | IDM | 4 | zaman asimi (99 sn) |
| default | signed | IDM | 5 | zaman asimi (99 sn) |
| default | signed | IDM | 6 | zaman asimi (99 sn) |
| default | max5reject | IDM | 2 | zaman asimi (30 sn) |
| default | max5reject | IDM | 3 | zaman asimi (30 sn) |
| default | max5reject | IDM | 4 | zaman asimi (30 sn) |
| default | max5reject | IDM | 5 | zaman asimi (30 sn) |
| default | max5reject | IDM | 6 | zaman asimi (30 sn) |
| equal8 | big1g | IDM | 2 | zaman asimi (53 sn) |
| equal8 | big1g | IDM | 3 | zaman asimi (53 sn) |
| equal8 | big1g | IDM | 4 | zaman asimi (53 sn) |
| equal8 | big1g | IDM | 5 | zaman asimi (53 sn) |
| equal8 | big1g | IDM | 6 | zaman asimi (53 sn) |
| equal8 | perconn2m | IDM | 2 | zaman asimi (99 sn) |
| equal8 | perconn2m | IDM | 3 | zaman asimi (99 sn) |
| equal8 | perconn2m | IDM | 4 | zaman asimi (99 sn) |
| equal8 | perconn2m | IDM | 5 | zaman asimi (99 sn) |
| equal8 | perconn2m | IDM | 6 | zaman asimi (99 sn) |
| equal8 | lat150 | IDM | 2 | zaman asimi (90 sn) |
| equal8 | lat150 | IDM | 3 | zaman asimi (90 sn) |
| equal8 | lat150 | IDM | 4 | zaman asimi (90 sn) |
| equal8 | lat150 | IDM | 5 | zaman asimi (90 sn) |
| equal8 | lat150 | IDM | 6 | zaman asimi (90 sn) |
| equal8 | slow1of3 | IDM | 2 | zaman asimi (132 sn) |
| equal8 | slow1of3 | IDM | 3 | zaman asimi (132 sn) |
| equal8 | slow1of3 | IDM | 4 | zaman asimi (132 sn) |
| equal8 | slow1of3 | IDM | 5 | zaman asimi (132 sn) |
| equal8 | slow1of3 | IDM | 6 | zaman asimi (132 sn) |
| equal8 | max2 | IDM | 2 | zaman asimi (30 sn) |
| equal8 | max2 | IDM | 3 | zaman asimi (30 sn) |
| equal8 | max2 | IDM | 4 | zaman asimi (30 sn) |
| equal8 | max2 | IDM | 5 | zaman asimi (30 sn) |
| equal8 | max2 | IDM | 6 | zaman asimi (30 sn) |
| equal8 | drop2m | IDM | 2 | zaman asimi (30 sn) |
| equal8 | drop2m | IDM | 3 | zaman asimi (30 sn) |
| equal8 | drop2m | IDM | 4 | zaman asimi (30 sn) |
| equal8 | drop2m | IDM | 5 | zaman asimi (30 sn) |
| equal8 | drop2m | IDM | 6 | zaman asimi (30 sn) |
| equal8 | tiny | IDM | 2 | zaman asimi (30 sn) |
| equal8 | tiny | IDM | 3 | zaman asimi (30 sn) |
| equal8 | tiny | IDM | 4 | zaman asimi (30 sn) |
| equal8 | tiny | IDM | 5 | zaman asimi (30 sn) |
| equal8 | tiny | IDM | 6 | zaman asimi (30 sn) |
| equal8 | gofile5 | IDM | 2 | zaman asimi (83 sn) |
| equal8 | gofile5 | IDM | 3 | zaman asimi (83 sn) |
| equal8 | gofile5 | IDM | 4 | zaman asimi (83 sn) |
| equal8 | gofile5 | IDM | 5 | zaman asimi (83 sn) |
| equal8 | gofile5 | IDM | 6 | zaman asimi (83 sn) |
| equal8 | fast32 | IDM | 2 | zaman asimi (101 sn) |
| equal8 | fast32 | IDM | 3 | zaman asimi (101 sn) |
| equal8 | fast32 | IDM | 4 | zaman asimi (101 sn) |
| equal8 | fast32 | IDM | 5 | zaman asimi (101 sn) |
| equal8 | fast32 | IDM | 6 | zaman asimi (101 sn) |
| equal8 | norange | IDM | 2 | zaman asimi (60 sn) |
| equal8 | norange | IDM | 3 | zaman asimi (60 sn) |
| equal8 | norange | IDM | 4 | zaman asimi (60 sn) |
| equal8 | norange | IDM | 5 | zaman asimi (60 sn) |
| equal8 | norange | IDM | 6 | zaman asimi (60 sn) |
| equal8 | line100 | IDM | 2 | zaman asimi (46 sn) |
| equal8 | signed | IDM | 4 | beklenmeyen IDM penceresi: #32770/; Internet Explorer_Hidden/ |
| equal8 | max5reject | IDM | 5 | zaman asimi (30 sn) |
| equal8 | max5reject | IDM | 6 | zaman asimi (30 sn) |
| internet | inet-github | IDM | 2 | zaman asimi (300 sn) |
| internet | inet-github | IDM | 3 | zaman asimi (300 sn) |
| internet | inet-github | IDM | 4 | zaman asimi (300 sn) |
| internet | inet-github | IDM | 5 | zaman asimi (300 sn) |
| internet | inet-github | IDM | 6 | zaman asimi (300 sn) |

