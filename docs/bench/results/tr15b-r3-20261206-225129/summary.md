# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 14 olculen + 0 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 1.33 | 0.00 | 1.33-1.33 | 1.00 | 25.2 | 71 | 8 | 23 | 1.06 | 0/0/0/0 | - |

### lat150

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 3.66 | 0.00 | 3.66-3.66 | 1.00 | 28.7 | 41 | 8 | 9 | 1.00 | 0/0/0/0 | - |

### signed

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 6.60 | 0.00 | 6.60-6.60 | 1.00 | 15.9 | 50 | 8 | 10 | 1.00 | 0/0/0/0 | - |

### fast32

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 6.90 | 0.00 | 6.90-6.90 | 1.00 | 77.8 | 43 | 8 | 9 | 1.00 | 0/0/0/0 | - |

### max2

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 0.88 | 0.00 | 0.88-0.88 | 1.00 | 59.6 | 63 | 2 | 27 | 1.00 | 0/0/12/0 | - |

### max5reject

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 0.25 | 0.00 | 0.25-0.25 | 1.00 | 412.5 | 56 | 5 | 21 | 1.00 | 0/0/3/0 | - |

### perconn2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 6.63 | 0.00 | 6.63-6.63 | 1.00 | 15.8 | 44 | 8 | 9 | 1.00 | 0/0/0/0 | - |

## Konfigurasyon (b): herkes 8 baglanti

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 0.91 | 0.00 | 0.91-0.91 | 1.00 | 36.8 | 98 | 8 | 27 | 1.00 | 0/0/0/0 | - |

### lat150

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 3.65 | 0.00 | 3.65-3.65 | 1.00 | 28.8 | 52 | 8 | 9 | 1.00 | 0/0/0/0 | - |

### signed

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 6.66 | 0.00 | 6.66-6.66 | 1.00 | 15.8 | 63 | 8 | 10 | 1.00 | 0/0/0/0 | - |

### fast32

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 6.97 | 0.00 | 6.97-6.97 | 1.00 | 77.0 | 81 | 8 | 9 | 1.00 | 0/0/0/0 | - |

### max2

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 0.85 | 0.00 | 0.85-0.85 | 1.00 | 61.6 | 58 | 2 | 27 | 1.00 | 0/0/12/0 | - |

### max5reject

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 0.28 | 0.00 | 0.28-0.28 | 1.00 | 376.6 | 70 | 5 | 22 | 1.01 | 0/0/3/0 | - |

### perconn2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 1/1 | 6.64 | 0.00 | 6.64-6.64 | 1.00 | 15.8 | 47 | 8 | 9 | 1.00 | 0/0/0/0 | - |

