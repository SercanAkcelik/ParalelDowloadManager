# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 120 olculen + 24 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### max2

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.41 | 0.20 | 0.34-1.73 | 1.00 | 129.4 | 64 | 2 | 27 | 1.00 | 0/0/30/0 | - |
| BoltFetchCliBase | 5/5 | 0.86 | 0.02 | 0.81-0.93 | 2.13 | 60.8 | 54 | 2 | 27 | 1.00 | 0/0/60/0 | 0.144 |

### max5reject

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.33 | 0.09 | 0.24-0.45 | 1.00 | 322.2 | 38 | 5 | 22 | 1.01 | 0/0/15/0 | - |
| BoltFetchCliBase | 5/5 | 0.25 | 0.06 | 0.23-0.87 | 0.75 | 427.5 | 55 | 5 | 21 | 1.00 | 0/0/21/0 | 0.531 |

### drop2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.28 | 0.03 | 0.26-0.39 | 1.00 | 188.4 | 69 | 8 | 25 | 1.00 | 0/0/0/20 | - |
| BoltFetchCliBase | 5/5 | 0.37 | 0.09 | 0.29-0.45 | 1.34 | 140.9 | 84 | 8 | 26 | 1.01 | 0/0/0/20 | 0.116 |

### gofile5

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 9.25 | 0.01 | 9.23-9.26 | 1.00 | 11.3 | 52 | 8 | 24 | 1.00 | 15/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 9.27 | 0.05 | 9.23-9.35 | 1.00 | 11.3 | 72 | 8 | 24 | 1.00 | 15/0/0/0 | 0.095 |

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.88 | 0.01 | 0.87-0.90 | 1.00 | 38.0 | 63 | 8 | 23 | 1.02 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 0.87 | 0.03 | 0.85-0.94 | 0.99 | 38.5 | 57 | 8 | 27 | 1.02 | 0/0/0/0 | 0.676 |

### tiny

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.09 | 0.01 | 0.07-0.09 | 1.00 | 3.0 | 50 | 1 | 2 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 0.09 | 0.01 | 0.07-0.10 | 0.98 | 3.0 | 54 | 1 | 2 | 1.00 | 0/0/0/0 | 0.835 |

## Konfigurasyon (b): herkes 8 baglanti

### max2

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.54 | 0.22 | 0.34-0.71 | 1.00 | 96.6 | 68 | 2 | 27 | 1.00 | 0/0/30/0 | - |
| BoltFetchCliBase | 5/5 | 0.85 | 0.08 | 0.48-0.99 | 1.57 | 61.4 | 76 | 2 | 27 | 1.00 | 0/0/58/0 | 0.060 |

### max5reject

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.26 | 0.00 | 0.25-0.29 | 1.00 | 402.2 | 45 | 5 | 21 | 1.00 | 0/0/15/0 | - |
| BoltFetchCliBase | 5/5 | 0.31 | 0.11 | 0.26-0.38 | 1.17 | 342.9 | 106 | 5 | 22 | 1.00 | 0/0/15/0 | 0.210 |

### drop2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.35 | 0.14 | 0.24-0.42 | 1.00 | 148.5 | 58 | 8 | 25 | 1.00 | 0/0/0/20 | - |
| BoltFetchCliBase | 5/5 | 0.37 | 0.16 | 0.26-0.49 | 1.05 | 141.9 | 56 | 8 | 26 | 1.01 | 0/0/0/21 | 0.403 |

### gofile5

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 9.27 | 0.08 | 9.23-9.33 | 1.00 | 11.3 | 73 | 8 | 25 | 1.01 | 15/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 9.26 | 0.05 | 9.24-9.33 | 1.00 | 11.3 | 51 | 8 | 24 | 1.01 | 15/0/0/0 | 0.676 |

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.88 | 0.02 | 0.84-0.91 | 1.00 | 38.0 | 53 | 8 | 23 | 1.02 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 0.87 | 0.06 | 0.83-0.95 | 0.99 | 38.6 | 59 | 8 | 27 | 1.01 | 0/0/0/0 | 0.835 |

### tiny

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.09 | 0.01 | 0.07-0.12 | 1.00 | 2.9 | 69 | 1 | 2 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 0.13 | 0.04 | 0.09-0.15 | 1.46 | 2.0 | 93 | 1 | 2 | 1.00 | 0/0/0/0 | 0.144 |

