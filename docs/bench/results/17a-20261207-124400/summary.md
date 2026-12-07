# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 90 olculen + 18 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### gofile5

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 8.95 | 0.01 | 8.94-9.57 | 1.00 | 11.7 | 68 | 8 | 27 | 1.00 | 20/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 9.28 | 0.06 | 9.25-10.15 | 1.04 | 11.3 | 65 | 8 | 24 | 1.01 | 15/0/0/0 | 0.095 |

### perconn2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.64 | 0.02 | 6.62-6.65 | 1.00 | 15.8 | 55 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.68 | 0.02 | 6.65-6.74 | 1.01 | 15.7 | 94 | 8 | 9 | 1.00 | 0/0/0/0 | 0.012 |

### signed

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.63 | 0.03 | 6.61-6.72 | 1.00 | 15.8 | 62 | 8 | 10 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.66 | 0.08 | 6.63-6.72 | 1.01 | 15.7 | 80 | 8 | 10 | 1.00 | 0/0/0/0 | 0.403 |

### fast32

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.94 | 0.05 | 6.91-7.65 | 1.00 | 77.3 | 69 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.90 | 0.04 | 6.89-6.97 | 0.99 | 77.8 | 55 | 8 | 9 | 1.00 | 0/0/0/0 | 0.144 |

### max5reject

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.26 | 0.12 | 0.25-0.37 | 1.00 | 399.4 | 49 | 5 | 21 | 1.00 | 0/0/15/0 | - |
| BoltFetchCliBase | 5/5 | 0.34 | 0.14 | 0.24-0.51 | 1.29 | 309.5 | 70 | 5 | 21 | 1.00 | 0/0/15/0 | 0.531 |

### max2

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.99 | 0.48 | 0.23-1.73 | 1.00 | 53.0 | 65 | 2 | 27 | 1.00 | 0/0/30/0 | - |
| BoltFetchCliBase | 5/5 | 0.35 | 0.07 | 0.33-0.53 | 0.36 | 148.6 | 119 | 2 | 23 | 1.00 | 0/0/31/0 | 0.144 |

### drop2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.29 | 0.03 | 0.26-0.36 | 1.00 | 179.1 | 67 | 8 | 25 | 1.00 | 0/0/0/20 | - |
| BoltFetchCliBase | 5/5 | 0.39 | 0.08 | 0.34-0.45 | 1.35 | 133.2 | 118 | 8 | 25 | 1.00 | 0/0/0/20 | 0.037 |

### tiny

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.11 | 0.06 | 0.07-0.18 | 1.00 | 2.5 | 66 | 1 | 2 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 0.11 | 0.08 | 0.09-0.19 | 0.99 | 2.5 | 70 | 1 | 2 | 1.00 | 0/0/0/0 | 0.676 |

### lat150

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 3.71 | 0.01 | 3.66-3.72 | 1.00 | 28.3 | 105 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 3.69 | 0.03 | 3.66-3.69 | 0.99 | 28.4 | 64 | 8 | 9 | 1.00 | 0/0/0/0 | 0.095 |

