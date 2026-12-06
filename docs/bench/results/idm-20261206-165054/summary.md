# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 270 olculen + 54 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### big1g

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 2.17 | 1.28 | 1.35-4.22 | 1.00 | 495.4 | 67 | 8 | 14 | 1.00 | 0/0/0/0 | - |
| IDM | 5/5 | 5.14 | 2.27 | 3.50-12.41 | 2.37 | 208.8 | 237 | 12 | 12 | 1.01 | 0/0/0/0 | 0.022 |

IDM: bu senaryoda kapatilan deneme surumu penceresi sayisi: 4.


### perconn2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.63 | 0.02 | 6.62-6.69 | 1.00 | 15.8 | 58 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| IDM | 4/5 | 7.78 | 0.07 | 7.76-7.91 | 1.17 | 13.5 | 230 | 9 | 9 | 1.00 | 0/0/0/0 | 0.020 |

### lat150

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 3.67 | 0.04 | 3.65-3.73 | 1.00 | 28.6 | 54 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| IDM | 5/5 | 4.86 | 0.02 | 4.82-4.91 | 1.32 | 21.6 | 247 | 14 | 14 | 1.00 | 0/0/0/0 | 0.012 |

IDM: bu senaryoda kapatilan deneme surumu penceresi sayisi: 1.


### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 8.28 | 0.02 | 8.27-8.32 | 1.00 | 4.1 | 44 | 8 | 15 | 1.03 | 0/0/0/0 | - |
| IDM | 5/5 | 3.63 | 0.61 | 2.40-3.83 | 0.44 | 9.3 | 259 | 19 | 19 | 1.04 | 0/0/0/0 | 0.012 |

### max2

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.84 | 0.03 | 0.81-0.87 | 1.00 | 62.5 | 55 | 2 | 27 | 1.00 | 0/0/56/0 | - |
| IDM | 5/5 | 0.54 | 0.04 | 0.49-0.59 | 0.64 | 97.9 | 248 | 9 | 9 | 1.06 | 0/0/49/0 | 0.012 |

### drop2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.30 | 0.03 | 0.25-0.44 | 1.00 | 176.9 | 63 | 8 | 25 | 1.00 | 0/0/0/22 | - |
| IDM | 5/5 | 0.54 | 0.09 | 0.48-0.59 | 1.81 | 97.7 | 245 | 14 | 14 | 1.05 | 0/0/0/24 | 0.012 |

### tiny

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.08 | 0.02 | 0.07-0.11 | 1.00 | 3.4 | 65 | 1 | 2 | 1.00 | 0/0/0/0 | - |
| IDM | 5/5 | 0.31 | 0.02 | 0.28-0.34 | 4.04 | 0.8 | 252 | 4 | 4 | 1.84 | 0/0/0/0 | 0.012 |

### gofile5

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 9.28 | 0.04 | 9.25-9.30 | 1.00 | 11.3 | 75 | 8 | 25 | 1.01 | 15/0/0/0 | - |
| IDM | 5/5 | 9.07 | 0.05 | 8.99-9.25 | 0.98 | 11.6 | 254 | 31 | 31 | 1.00 | 413/0/0/0 | 0.022 |

IDM: bu senaryoda kapatilan deneme surumu penceresi sayisi: 1.


### fast32

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.94 | 0.03 | 6.91-7.06 | 1.00 | 77.3 | 57 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| IDM | 4/5 | 8.10 | 0.20 | 7.94-8.21 | 1.17 | 66.3 | 272 | 11 | 11 | 1.00 | 0/0/0/0 | 0.020 |

IDM: bu senaryoda kapatilan deneme surumu penceresi sayisi: 5.


### norange

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 26.28 | 0.02 | 26.24-26.29 | 1.00 | 4.0 | 54 | 2 | 3 | 1.00 | 0/0/0/0 | - |
| IDM | 5/5 | 26.44 | 0.02 | 26.41-26.48 | 1.01 | 4.0 | 262 | 3 | 3 | 1.00 | 0/0/0/0 | 0.012 |

### line100

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 8.47 | 0.03 | 8.45-8.50 | 1.00 | 12.4 | 52 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| IDM | 5/5 | 8.77 | 0.04 | 8.74-8.84 | 1.04 | 12.0 | 278 | 12 | 12 | 1.00 | 0/0/0/0 | 0.012 |

### signed

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.63 | 0.01 | 6.62-6.64 | 1.00 | 15.8 | 49 | 8 | 10 | 1.00 | 0/0/0/0 | - |
| IDM | 5/5 | 7.81 | 0.06 | 7.64-7.88 | 1.18 | 13.4 | 262 | 10 | 10 | 1.00 | 0/0/0/0 | 0.012 |

### max5reject

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.25 | 0.02 | 0.23-0.28 | 1.00 | 419.3 | 52 | 5 | 22 | 1.00 | 0/0/15/0 | - |
| IDM | 5/5 | 0.55 | 0.05 | 0.52-0.62 | 2.20 | 190.3 | 232 | 5 | 5 | 1.01 | 0/0/0/0 | 0.012 |

### pause

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.95 | 0.98 | 6.78-7.83 | 1.00 | 15.1 | 58 | 16 | 18 | 1.03 | 0/0/0/0 | - |

## Konfigurasyon (b): herkes 8 baglanti

### big1g

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 1.23 | 0.20 | 1.18-1.45 | 1.00 | 874.9 | 69 | 8 | 14 | 1.01 | 0/0/0/0 | - |
| IDM | 5/5 | 2.83 | 0.67 | 2.41-3.73 | 2.30 | 379.8 | 233 | 9 | 9 | 1.00 | 0/0/0/0 | 0.012 |

### perconn2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.64 | 0.04 | 6.59-6.70 | 1.00 | 15.8 | 93 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| IDM | 5/5 | 7.85 | 0.03 | 7.83-7.89 | 1.18 | 13.4 | 250 | 9 | 9 | 1.00 | 0/0/0/0 | 0.012 |

### lat150

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 3.68 | 0.03 | 3.64-3.75 | 1.00 | 28.5 | 51 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| IDM | 5/5 | 4.89 | 0.02 | 4.82-7.60 | 1.33 | 21.4 | 229 | 13 | 13 | 1.00 | 0/0/0/0 | 0.012 |

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 8.38 | 0.01 | 8.34-8.39 | 1.00 | 4.0 | 98 | 8 | 15 | 1.02 | 0/0/0/0 | - |
| IDM | 5/5 | 4.27 | 0.60 | 3.70-4.68 | 0.51 | 7.9 | 554 | 23 | 23 | 1.04 | 0/0/0/0 | 0.012 |

### max2

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.91 | 0.42 | 0.53-1.01 | 1.00 | 57.8 | 103 | 2 | 27 | 1.00 | 0/0/51/0 | - |
| IDM | 5/5 | 1.36 | 0.01 | 1.31-1.39 | 1.50 | 38.5 | 580 | 9 | 9 | 1.09 | 0/0/40/0 | 0.012 |

### drop2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.39 | 0.11 | 0.34-0.48 | 1.00 | 133.3 | 108 | 8 | 25 | 1.00 | 0/0/0/20 | - |
| IDM | 5/5 | 1.42 | 0.08 | 1.37-1.57 | 3.61 | 37.0 | 575 | 14 | 14 | 1.05 | 0/0/0/22 | 0.012 |

### tiny

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.15 | 0.01 | 0.13-0.21 | 1.00 | 1.7 | 97 | 1 | 2 | 1.00 | 0/0/0/0 | - |
| IDM | 5/5 | 0.79 | 0.06 | 0.70-0.81 | 5.10 | 0.3 | 589 | 4 | 4 | 1.84 | 0/0/0/0 | 0.012 |

### gofile5

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 9.37 | 0.03 | 9.31-10.30 | 1.00 | 11.2 | 108 | 8 | 24 | 1.01 | 16/0/0/0 | - |
| IDM | 5/5 | 9.80 | 0.16 | 9.67-10.03 | 1.05 | 10.7 | 572 | 395 | 395 | 1.02 | 1604/0/0/0 | 0.144 |

IDM: bu senaryoda kapatilan deneme surumu penceresi sayisi: 1.


### fast32

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 7.10 | 0.04 | 7.06-7.15 | 1.00 | 75.6 | 96 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| IDM | 5/5 | 9.61 | 0.37 | 9.43-10.10 | 1.35 | 55.9 | 601 | 10 | 10 | 1.01 | 0/0/0/0 | 0.012 |

### norange

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 26.33 | 0.03 | 26.24-26.35 | 1.00 | 4.0 | 92 | 2 | 3 | 1.00 | 0/0/0/0 | - |
| IDM | 5/5 | 26.76 | 0.28 | 26.46-26.76 | 1.02 | 3.9 | 540 | 3 | 3 | 1.00 | 0/0/0/0 | 0.012 |

### line100

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 8.54 | 0.06 | 8.45-9.00 | 1.00 | 12.3 | 98 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| IDM | 5/5 | 8.90 | 2.04 | 8.74-10.79 | 1.04 | 11.8 | 242 | 11 | 11 | 1.00 | 0/0/0/0 | 0.060 |

### signed

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.61 | 0.07 | 6.59-6.75 | 1.00 | 15.9 | 58 | 8 | 10 | 1.00 | 0/0/0/0 | - |
| IDM | 5/5 | 7.88 | 0.02 | 7.81-7.89 | 1.19 | 13.3 | 271 | 10 | 10 | 1.00 | 0/0/0/0 | 0.012 |

### max5reject

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.25 | 0.05 | 0.22-0.31 | 1.00 | 412.6 | 65 | 5 | 22 | 1.01 | 0/0/15/0 | - |
| IDM | 5/5 | 0.55 | 0.02 | 0.54-0.63 | 2.18 | 189.6 | 241 | 5 | 5 | 1.01 | 0/0/0/0 | 0.012 |

### pause

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 7.70 | 0.02 | 6.91-7.82 | 1.00 | 13.6 | 58 | 16 | 18 | 1.15 | 0/0/0/0 | - |

## Basarisiz turlar

| konfig | senaryo | istemci | tur | neden |
|---|---|---|---|---|
| default | perconn2m | IDM | 5 | beklenmeyen IDM penceresi: #32770/; Internet Explorer_Hidden/ |
| default | fast32 | IDM | 6 | beklenmeyen IDM penceresi: #32770/; Internet Explorer_Hidden/ |

