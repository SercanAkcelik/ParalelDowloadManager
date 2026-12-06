# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 14 olculen + 0 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 1.20 | 0.00 | 1.20-1.20 | 1.00 | 28.1 | 170 | 8 | 23 | 1.06 | 0/0/0/0 | - |

### lat150

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 3.68 | 0.00 | 3.68-3.68 | 1.00 | 28.5 | 58 | 8 | 9 | 1.00 | 0/0/0/0 | - |

### signed

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 6.62 | 0.00 | 6.62-6.62 | 1.00 | 15.8 | 49 | 8 | 10 | 1.00 | 0/0/0/0 | - |

### fast32

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 7.06 | 0.00 | 7.06-7.06 | 1.00 | 76.1 | 138 | 8 | 9 | 1.00 | 0/0/0/0 | - |

### max2

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 0.85 | 0.00 | 0.85-0.85 | 1.00 | 61.7 | 53 | 2 | 27 | 1.00 | 0/0/12/0 | - |

### max5reject

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 0.26 | 0.00 | 0.26-0.26 | 1.00 | 400.9 | 59 | 5 | 21 | 1.00 | 0/0/3/0 | - |

### perconn2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 6.65 | 0.00 | 6.65-6.65 | 1.00 | 15.8 | 49 | 8 | 9 | 1.00 | 0/0/0/0 | - |

## Konfigurasyon (b): herkes 8 baglanti

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 0.86 | 0.00 | 0.86-0.86 | 1.00 | 39.1 | 67 | 8 | 27 | 1.00 | 0/0/0/0 | - |

### lat150

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 3.69 | 0.00 | 3.69-3.69 | 1.00 | 28.4 | 62 | 8 | 9 | 1.00 | 0/0/0/0 | - |

### signed

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 6.79 | 0.00 | 6.79-6.79 | 1.00 | 15.4 | 65 | 8 | 10 | 1.00 | 0/0/0/0 | - |

### fast32

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 8.38 | 0.00 | 8.38-8.38 | 1.00 | 64.1 | 72 | 8 | 9 | 1.00 | 0/0/0/0 | - |

### max2

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 0.88 | 0.00 | 0.88-0.88 | 1.00 | 59.6 | 80 | 2 | 27 | 1.00 | 0/0/12/0 | - |

### max5reject

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 0.44 | 0.00 | 0.44-0.44 | 1.00 | 239.0 | 74 | 5 | 22 | 1.00 | 0/0/4/0 | - |

### perconn2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 6.66 | 0.00 | 6.66-6.66 | 1.00 | 15.7 | 76 | 8 | 9 | 1.00 | 0/0/0/0 | - |

