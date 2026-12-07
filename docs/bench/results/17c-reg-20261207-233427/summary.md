# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 90 olculen + 18 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### perconn2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.70 | 0.04 | 6.64-6.74 | 1.00 | 15.7 | 91 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.69 | 0.01 | 6.67-6.71 | 1.00 | 15.7 | 88 | 8 | 9 | 1.00 | 0/0/0/0 | 0.676 |

### signed

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.69 | 0.04 | 6.62-6.76 | 1.00 | 15.7 | 74 | 8 | 10 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.69 | 0.02 | 6.69-6.75 | 1.00 | 15.7 | 94 | 8 | 10 | 1.00 | 0/0/0/0 | 0.835 |

### fast32

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.92 | 0.04 | 6.91-7.65 | 1.00 | 77.6 | 100 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 6.95 | 0.08 | 6.94-7.05 | 1.01 | 77.2 | 77 | 8 | 9 | 1.00 | 0/0/0/0 | 0.403 |

### big1g

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 1.78 | 0.55 | 1.27-2.11 | 1.00 | 602.8 | 121 | 9 | 14 | 1.01 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 1.70 | 0.26 | 1.29-2.15 | 0.96 | 630.9 | 102 | 9 | 15 | 1.00 | 0/0/0/0 | 1.000 |

### lat150

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 3.74 | 0.02 | 3.70-3.77 | 1.00 | 28.0 | 75 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 3.73 | 0.02 | 3.71-3.79 | 1.00 | 28.1 | 82 | 8 | 9 | 1.00 | 0/0/0/0 | 0.835 |

### tiny

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.13 | 0.06 | 0.11-0.20 | 1.00 | 2.0 | 94 | 1 | 2 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 0.15 | 0.01 | 0.13-0.15 | 1.13 | 1.8 | 94 | 1 | 2 | 1.00 | 0/0/0/0 | 0.676 |

### max5reject

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.31 | 0.02 | 0.29-0.36 | 1.00 | 336.0 | 102 | 5 | 15 | 1.01 | 0/0/15/0 | - |
| BoltFetchCliBase | 5/5 | 0.42 | 0.07 | 0.30-0.46 | 1.34 | 250.8 | 97 | 5 | 21 | 1.00 | 0/0/15/0 | 0.095 |

### max2

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.30 | 0.01 | 0.25-0.33 | 1.00 | 173.0 | 103 | 2 | 12 | 1.00 | 0/0/30/0 | - |
| BoltFetchCliBase | 5/5 | 0.96 | 0.38 | 0.54-1.78 | 3.15 | 54.9 | 89 | 2 | 27 | 1.00 | 0/0/30/0 | 0.012 |

### gofile5

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 8.70 | 0.05 | 8.66-8.95 | 1.00 | 12.1 | 101 | 8 | 18 | 1.00 | 19/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 9.31 | 0.05 | 9.24-9.41 | 1.07 | 11.3 | 86 | 8 | 24 | 1.00 | 15/0/0/0 | 0.012 |

