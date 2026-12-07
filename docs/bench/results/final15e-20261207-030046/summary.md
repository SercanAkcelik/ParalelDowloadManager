# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 335 olculen + 67 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### big1g

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 2.51 | 2.37 | 1.84-5.53 | 1.00 | 427.7 | 82 | 9 | 13 | 1.01 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 2.81 | 0.31 | 2.64-3.04 | 1.12 | 381.6 | 328 | 9 | 13 | 1.00 | 0/0/0/0 | 0.676 |
| IDM | 4/5 | 4.69 | 0.22 | 4.40-5.04 | 1.87 | 228.9 | 288 | 7 | 7 | 1.01 | 0/0/0/0 | 0.178 |
| MdmCli | 5/5 | 2.74 | 0.25 | 2.68-3.70 | 1.09 | 392.2 | 85 | 10 | 15 | 1.02 | 0/0/0/0 | 0.676 |
| MdmApp | 5/5 | 3.17 | 0.22 | 3.07-5.88 | 1.26 | 339.1 | 35 | 11 | 23 | 1.05 | 0/0/0/0 | 0.403 |

IDM: bu senaryoda kapatilan deneme surumu penceresi sayisi: 5.


### perconn2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.64 | 0.04 | 6.60-6.66 | 1.00 | 15.8 | 48 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 6.90 | 0.00 | 6.89-6.90 | 1.04 | 15.2 | 329 | 8 | 9 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 5/5 | 7.77 | 0.19 | 7.39-7.85 | 1.17 | 13.5 | 231 | 9 | 9 | 1.00 | 0/0/0/0 | 0.012 |
| MdmCli | 5/5 | 6.64 | 0.02 | 6.61-6.70 | 1.00 | 15.8 | 71 | 8 | 12 | 1.00 | 0/0/0/0 | 1.000 |
| MdmApp | 5/5 | 6.62 | 0.04 | 6.61-6.70 | 1.00 | 15.8 | 43 | 8 | 9 | 1.00 | 0/0/0/0 | 1.000 |

### lat150

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 3.68 | 0.01 | 3.66-3.68 | 1.00 | 28.5 | 50 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 3.94 | 0.03 | 3.92-3.95 | 1.07 | 26.6 | 325 | 8 | 9 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 5/5 | 5.01 | 0.30 | 4.68-5.20 | 1.36 | 20.9 | 218 | 13 | 13 | 1.00 | 0/0/0/0 | 0.012 |
| MdmCli | 5/5 | 3.98 | 0.03 | 3.94-4.04 | 1.08 | 26.4 | 65 | 13 | 19 | 1.00 | 0/0/0/0 | 0.012 |
| MdmApp | 5/5 | 3.97 | 0.01 | 3.96-4.00 | 1.08 | 26.4 | 27 | 14 | 21 | 1.01 | 0/0/0/0 | 0.012 |

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.87 | 0.01 | 0.86-0.90 | 1.00 | 38.4 | 46 | 8 | 27 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 1.12 | 0.01 | 1.10-1.14 | 1.28 | 29.9 | 313 | 9 | 28 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 5/5 | 3.87 | 0.31 | 3.45-4.51 | 4.43 | 8.7 | 294 | 23 | 23 | 1.05 | 0/0/0/0 | 0.012 |
| MdmCli | 5/5 | 0.24 | 0.04 | 0.21-0.26 | 0.28 | 138.5 | 66 | 11 | 44 | 1.13 | 0/0/0/0 | 0.012 |
| MdmApp | 5/5 | 0.23 | 0.03 | 0.21-0.32 | 0.26 | 149.1 | 33 | 12 | 47 | 1.20 | 0/0/0/0 | 0.012 |

### max2

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.51 | 0.14 | 0.33-0.93 | 1.00 | 102.2 | 55 | 2 | 27 | 1.00 | 0/0/30/0 | - |
| BoltFetchDesktop | 5/5 | 0.80 | 0.10 | 0.60-0.82 | 1.57 | 65.2 | 327 | 2 | 27 | 1.00 | 0/0/42/0 | 0.144 |
| IDM | 5/5 | 0.51 | 0.09 | 0.42-0.56 | 1.00 | 102.2 | 210 | 9 | 9 | 1.06 | 0/0/42/0 | 0.835 |
| MdmCli | 5/5 | 0.24 | 0.15 | 0.17-0.33 | 0.46 | 223.1 | 56 | 4 | 12 | 1.06 | 0/0/73/0 | 0.022 |
| MdmApp | 5/5 | 0.17 | 0.04 | 0.14-0.26 | 0.33 | 307.8 | 28 | 4 | 12 | 1.06 | 0/0/69/0 | 0.012 |

### drop2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.31 | 0.05 | 0.26-0.41 | 1.00 | 169.5 | 78 | 8 | 25 | 1.00 | 0/0/0/20 | - |
| BoltFetchDesktop | 5/5 | 0.52 | 0.08 | 0.51-0.67 | 1.70 | 99.9 | 320 | 9 | 27 | 1.01 | 0/0/0/21 | 0.012 |
| IDM | 5/5 | 0.58 | 0.13 | 0.45-0.62 | 1.87 | 90.8 | 215 | 15 | 15 | 1.07 | 0/0/0/21 | 0.012 |
| MdmCli | 5/5 | 0.20 | 0.03 | 0.14-0.22 | 0.64 | 263.3 | 57 | 14 | 41 | 1.08 | 0/0/0/31 | 0.012 |
| MdmApp | 5/5 | 0.18 | 0.03 | 0.13-0.20 | 0.59 | 287.1 | 39 | 15 | 34 | 1.11 | 0/0/0/26 | 0.012 |

IDM: bu senaryoda kapatilan deneme surumu penceresi sayisi: 1.


### tiny

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.07 | 0.04 | 0.07-0.16 | 1.00 | 3.5 | 54 | 1 | 2 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 0.35 | 0.01 | 0.34-0.36 | 4.72 | 0.7 | 317 | 1 | 2 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 5/5 | 0.36 | 0.05 | 0.30-0.40 | 4.91 | 0.7 | 278 | 4 | 4 | 1.84 | 0/0/0/0 | 0.012 |
| MdmCli | 5/5 | 0.11 | 0.03 | 0.08-0.15 | 1.47 | 2.4 | 86 | 4 | 4 | 2.00 | 0/0/0/0 | 0.296 |
| MdmApp | 5/5 | 0.08 | 0.03 | 0.06-0.13 | 1.08 | 3.3 | 45 | 3 | 4 | 2.00 | 0/0/0/0 | 1.000 |

### gofile5

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 9.26 | 0.05 | 9.22-9.33 | 1.00 | 11.3 | 50 | 8 | 24 | 1.00 | 15/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 9.51 | 0.01 | 9.49-9.52 | 1.03 | 11.0 | 322 | 8 | 24 | 1.00 | 15/0/0/0 | 0.012 |
| IDM | 5/5 | 9.06 | 0.07 | 9.01-9.16 | 0.98 | 11.6 | 248 | 292 | 292 | 1.00 | 4242/0/0/0 | 0.012 |
| MdmCli | 5/5 | 8.94 | 0.14 | 8.82-9.07 | 0.97 | 11.7 | 61 | 10 | 40 | 1.00 | 105/0/0/0 | 0.012 |
| MdmApp | 5/5 | 8.61 | 0.07 | 8.56-8.79 | 0.93 | 12.2 | 24 | 9 | 19 | 1.00 | 7/0/0/0 | 0.012 |

IDM: bu senaryoda kapatilan deneme surumu penceresi sayisi: 1.


### fast32

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.89 | 0.08 | 6.85-7.00 | 1.00 | 77.9 | 72 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 7.08 | 0.05 | 7.06-7.19 | 1.03 | 75.8 | 322 | 8 | 9 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 5/5 | 8.33 | 0.03 | 8.10-8.37 | 1.21 | 64.4 | 218 | 11 | 11 | 1.01 | 0/0/0/0 | 0.012 |
| MdmCli | 5/5 | 6.88 | 0.03 | 6.84-6.91 | 1.00 | 78.0 | 48 | 8 | 10 | 1.00 | 0/0/0/0 | 0.676 |
| MdmApp | 5/5 | 10.78 | 0.02 | 10.77-10.84 | 1.57 | 49.8 | 22 | 11 | 22 | 1.00 | 0/0/0/0 | 0.012 |

### norange

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 26.29 | 0.04 | 26.28-26.33 | 1.00 | 4.0 | 63 | 2 | 3 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 26.53 | 0.01 | 26.52-26.54 | 1.01 | 4.0 | 320 | 2 | 3 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 5/5 | 26.48 | 0.02 | 26.42-26.50 | 1.01 | 4.0 | 237 | 3 | 3 | 1.00 | 0/0/0/0 | 0.012 |
| MdmCli | 5/5 | 26.31 | 0.04 | 26.27-26.35 | 1.00 | 4.0 | 73 | 8 | 8 | 1.01 | 0/0/0/0 | 0.835 |
| MdmApp | 5/5 | 26.22 | 0.04 | 26.22-26.27 | 1.00 | 4.0 | 34 | 8 | 8 | 1.01 | 0/0/0/0 | 0.012 |

### line100

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 8.49 | 0.01 | 8.47-8.53 | 1.00 | 12.4 | 70 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 8.71 | 0.03 | 8.70-8.75 | 1.03 | 12.0 | 323 | 8 | 9 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 5/5 | 8.84 | 0.10 | 8.74-8.91 | 1.04 | 11.9 | 237 | 12 | 12 | 1.00 | 0/0/0/0 | 0.012 |
| MdmCli | 5/5 | 8.55 | 0.01 | 8.51-8.57 | 1.01 | 12.3 | 92 | 17 | 23 | 1.00 | 0/0/0/0 | 0.022 |
| MdmApp | 5/5 | 8.48 | 0.01 | 8.46-8.49 | 1.00 | 12.4 | 24 | 16 | 24 | 1.00 | 0/0/0/0 | 0.296 |

IDM: bu senaryoda kapatilan deneme surumu penceresi sayisi: 1.


### signed

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.68 | 0.07 | 6.61-6.72 | 1.00 | 15.7 | 91 | 8 | 10 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 6.89 | 0.02 | 6.87-6.91 | 1.03 | 15.2 | 328 | 8 | 10 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 4/5 | 7.80 | 0.13 | 7.62-7.87 | 1.17 | 13.5 | 255 | 10 | 10 | 1.00 | 0/0/0/0 | 0.020 |
| MdmCli | 5/5 | 6.63 | 0.03 | 6.60-6.64 | 0.99 | 15.8 | 63 | 8 | 16 | 1.00 | 0/9/0/0 | 0.210 |
| MdmApp | 5/5 | 6.60 | 0.02 | 6.59-6.64 | 0.99 | 15.9 | 27 | 9 | 18 | 1.00 | 0/13/0/0 | 0.060 |

### max5reject

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.39 | 0.10 | 0.28-0.40 | 1.00 | 270.1 | 61 | 5 | 22 | 1.01 | 0/0/15/0 | - |
| BoltFetchDesktop | 5/5 | 0.57 | 0.05 | 0.50-0.64 | 1.47 | 183.9 | 344 | 5 | 21 | 1.00 | 0/0/15/0 | 0.012 |
| IDM | 5/5 | 0.61 | 0.05 | 0.56-0.65 | 1.57 | 172.6 | 276 | 5 | 5 | 1.03 | 0/0/0/0 | 0.012 |
| MdmCli | 5/5 | 0.23 | 0.03 | 0.18-0.26 | 0.58 | 463.3 | 57 | 11 | 21 | 1.11 | 0/0/60/0 | 0.012 |
| MdmApp | 5/5 | 0.22 | 0.03 | 0.17-0.24 | 0.56 | 483.8 | 30 | 10 | 22 | 1.10 | 0/0/54/0 | 0.012 |

### pause

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 7.66 | 0.83 | 6.81-7.76 | 1.00 | 13.7 | 74 | 16 | 18 | 1.15 | 0/0/0/0 | - |
| MdmCli | 5/5 | 7.86 | 0.04 | 7.78-8.00 | 1.03 | 13.3 | 72 | 16 | 18 | 1.18 | 0/0/0/0 | 0.012 |

## Basarisiz turlar

| konfig | senaryo | istemci | tur | neden |
|---|---|---|---|---|
| default | big1g | IDM | 5 | beklenmeyen IDM penceresi: #32770/; Internet Explorer_Hidden/ |
| default | signed | IDM | 5 | beklenmeyen IDM penceresi: #32770/; Internet Explorer_Hidden/ |

