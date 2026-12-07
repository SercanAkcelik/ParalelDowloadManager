# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 335 olculen + 67 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### big1g

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 2.53 | 2.33 | 1.81-6.46 | 1.00 | 424.8 | 93 | 8 | 13 | 1.01 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 1.78 | 2.08 | 1.12-6.00 | 0.70 | 603.8 | 184 | 9 | 14 | 1.00 | 0/0/0/0 | 0.296 |
| IDM | 5/5 | 5.63 | 1.59 | 3.16-7.81 | 2.23 | 190.8 | 361 | 9 | 9 | 1.00 | 0/0/0/0 | 0.095 |
| MdmCli | 5/5 | 1.97 | 5.65 | 1.25-8.39 | 0.78 | 544.5 | 78 | 11 | 22 | 1.01 | 0/0/0/0 | 0.835 |
| MdmApp | 5/5 | 2.08 | 0.73 | 1.18-2.96 | 0.82 | 516.7 | 42 | 12 | 21 | 1.01 | 0/0/0/0 | 0.210 |

IDM: bu senaryoda kapatilan deneme surumu penceresi sayisi: 5.


### perconn2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.68 | 0.06 | 6.62-6.71 | 1.00 | 15.7 | 105 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 6.77 | 0.00 | 6.77-6.79 | 1.01 | 15.5 | 197 | 8 | 9 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 4/5 | 7.65 | 0.13 | 7.62-7.94 | 1.15 | 13.7 | 270 | 9 | 9 | 1.00 | 0/0/0/0 | 0.020 |
| MdmCli | 5/5 | 6.66 | 0.02 | 6.64-7.66 | 1.00 | 15.8 | 74 | 8 | 10 | 1.00 | 0/0/0/0 | 1.000 |
| MdmApp | 5/5 | 6.63 | 0.04 | 6.58-6.66 | 0.99 | 15.8 | 37 | 9 | 12 | 1.00 | 0/0/0/0 | 0.144 |

### lat150

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 3.67 | 0.02 | 3.66-3.73 | 1.00 | 28.5 | 45 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 3.80 | 0.01 | 3.77-3.81 | 1.03 | 27.6 | 190 | 8 | 9 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 5/5 | 5.00 | 0.08 | 4.83-5.27 | 1.36 | 21.0 | 280 | 14 | 14 | 1.00 | 0/0/0/0 | 0.012 |
| MdmCli | 5/5 | 4.05 | 0.06 | 3.99-4.09 | 1.10 | 25.9 | 89 | 14 | 20 | 1.00 | 0/0/0/0 | 0.012 |
| MdmApp | 5/5 | 3.97 | 0.01 | 3.94-4.02 | 1.08 | 26.4 | 31 | 13 | 20 | 1.01 | 0/0/0/0 | 0.012 |

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.22 | 0.03 | 0.18-0.23 | 1.00 | 149.6 | 76 | 8 | 17 | 1.03 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 0.30 | 0.03 | 0.29-0.34 | 1.36 | 110.4 | 169 | 8 | 18 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 5/5 | 3.32 | 0.90 | 2.43-4.26 | 14.81 | 10.1 | 271 | 19 | 19 | 1.04 | 0/0/0/0 | 0.012 |
| MdmCli | 5/5 | 0.28 | 0.02 | 0.28-0.31 | 1.26 | 118.8 | 78 | 13 | 44 | 1.15 | 0/0/0/0 | 0.012 |
| MdmApp | 5/5 | 0.24 | 0.07 | 0.22-0.31 | 1.05 | 141.9 | 45 | 12 | 44 | 1.17 | 0/0/0/0 | 0.144 |

### max2

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.24 | 0.03 | 0.23-0.29 | 1.00 | 220.5 | 59 | 2 | 12 | 1.00 | 0/0/31/0 | - |
| BoltFetchDesktop | 5/5 | 0.37 | 0.04 | 0.33-0.40 | 1.55 | 141.9 | 169 | 2 | 12 | 1.00 | 0/0/37/0 | 0.012 |
| IDM | 5/5 | 0.56 | 0.06 | 0.51-0.63 | 2.37 | 93.1 | 272 | 9 | 9 | 1.05 | 0/0/58/0 | 0.012 |
| MdmCli | 5/5 | 0.26 | 0.05 | 0.18-0.42 | 1.11 | 198.6 | 70 | 4 | 9 | 1.04 | 0/0/69/0 | 0.676 |
| MdmApp | 5/5 | 0.23 | 0.04 | 0.20-0.25 | 0.96 | 230.6 | 46 | 4 | 12 | 1.06 | 0/0/73/0 | 0.210 |

### drop2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.17 | 0.04 | 0.14-0.32 | 1.00 | 315.9 | 73 | 8 | 25 | 1.01 | 0/0/0/22 | - |
| BoltFetchDesktop | 5/5 | 0.26 | 0.01 | 0.24-0.30 | 1.57 | 201.3 | 172 | 8 | 25 | 1.00 | 0/0/0/20 | 0.144 |
| IDM | 5/5 | 0.61 | 0.09 | 0.50-0.72 | 3.70 | 85.3 | 290 | 14 | 14 | 1.05 | 0/0/0/21 | 0.012 |
| MdmCli | 5/5 | 0.18 | 0.05 | 0.15-0.24 | 1.11 | 283.7 | 74 | 14 | 37 | 1.11 | 0/0/0/26 | 0.676 |
| MdmApp | 5/5 | 0.17 | 0.03 | 0.16-0.22 | 1.02 | 308.9 | 41 | 14 | 30 | 1.08 | 0/0/0/27 | 0.531 |

### tiny

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.09 | 0.00 | 0.08-0.16 | 1.00 | 3.1 | 58 | 1 | 2 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 0.23 | 0.01 | 0.21-0.23 | 2.66 | 1.2 | 179 | 1 | 2 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 5/5 | 0.35 | 0.10 | 0.30-0.43 | 4.10 | 0.7 | 260 | 4 | 4 | 1.84 | 0/0/0/0 | 0.012 |
| MdmCli | 5/5 | 0.11 | 0.03 | 0.08-0.15 | 1.27 | 2.4 | 90 | 4 | 4 | 2.00 | 0/0/0/0 | 0.675 |
| MdmApp | 5/5 | 0.06 | 0.04 | 0.05-0.12 | 0.71 | 4.3 | 31 | 3 | 4 | 2.00 | 0/0/0/0 | 0.402 |

### gofile5

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 8.59 | 0.04 | 8.58-8.63 | 1.00 | 12.2 | 65 | 8 | 18 | 1.00 | 16/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 8.71 | 0.05 | 8.67-8.77 | 1.01 | 12.0 | 172 | 8 | 18 | 1.00 | 17/0/0/0 | 0.012 |
| IDM | 5/5 | 9.09 | 0.10 | 9.01-9.30 | 1.06 | 11.5 | 281 | 32 | 32 | 1.01 | 478/0/0/0 | 0.012 |
| MdmCli | 5/5 | 8.85 | 0.20 | 8.81-9.04 | 1.03 | 11.8 | 73 | 12 | 41 | 1.00 | 103/0/0/0 | 0.012 |
| MdmApp | 5/5 | 8.62 | 0.17 | 8.46-9.04 | 1.00 | 12.2 | 34 | 11 | 20 | 1.00 | 8/0/0/0 | 0.835 |

### fast32

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.93 | 0.04 | 6.92-6.96 | 1.00 | 77.5 | 63 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 6.94 | 0.02 | 6.91-7.00 | 1.00 | 77.3 | 162 | 8 | 9 | 1.00 | 0/0/0/0 | 0.835 |
| IDM | 5/5 | 8.51 | 0.18 | 8.33-9.93 | 1.23 | 63.1 | 309 | 11 | 11 | 1.00 | 0/0/0/0 | 0.012 |
| MdmCli | 5/5 | 6.98 | 0.05 | 6.91-7.01 | 1.01 | 77.0 | 65 | 8 | 11 | 1.00 | 0/0/0/0 | 0.296 |
| MdmApp | 5/5 | 10.80 | 0.03 | 10.78-10.92 | 1.56 | 49.7 | 28 | 11 | 26 | 1.00 | 0/0/0/0 | 0.012 |

IDM: bu senaryoda kapatilan deneme surumu penceresi sayisi: 1.


### norange

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 26.29 | 0.03 | 26.26-26.30 | 1.00 | 4.0 | 62 | 2 | 3 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 26.39 | 0.03 | 26.37-26.48 | 1.00 | 4.0 | 174 | 2 | 3 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 4/5 | 26.53 | 0.08 | 26.43-26.57 | 1.01 | 4.0 | 329 | 3 | 3 | 1.00 | 0/0/0/0 | 0.020 |
| MdmCli | 5/5 | 26.28 | 0.01 | 26.28-26.33 | 1.00 | 4.0 | 61 | 8 | 8 | 1.01 | 0/0/0/0 | 1.000 |
| MdmApp | 5/5 | 26.26 | 0.04 | 26.22-26.29 | 1.00 | 4.0 | 55 | 8 | 8 | 1.01 | 0/0/0/0 | 0.095 |

### line100

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 8.49 | 0.02 | 8.47-8.54 | 1.00 | 12.3 | 63 | 8 | 9 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 8.57 | 0.02 | 8.55-8.60 | 1.01 | 12.2 | 167 | 8 | 10 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 5/5 | 8.82 | 0.09 | 8.73-8.88 | 1.04 | 11.9 | 280 | 11 | 11 | 1.00 | 0/0/0/0 | 0.012 |
| MdmCli | 5/5 | 8.52 | 0.04 | 8.47-8.55 | 1.00 | 12.3 | 58 | 15 | 23 | 1.00 | 0/0/0/0 | 0.403 |
| MdmApp | 5/5 | 8.48 | 0.03 | 8.46-8.49 | 1.00 | 12.4 | 28 | 18 | 24 | 1.00 | 0/0/0/0 | 0.210 |

### signed

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 6.64 | 0.03 | 6.60-6.66 | 1.00 | 15.8 | 60 | 8 | 10 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 6.73 | 0.01 | 6.70-6.79 | 1.01 | 15.6 | 165 | 8 | 10 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 5/5 | 7.69 | 0.18 | 7.55-7.86 | 1.16 | 13.6 | 280 | 10 | 10 | 1.00 | 0/0/0/0 | 0.012 |
| MdmCli | 5/5 | 6.66 | 0.02 | 6.63-6.66 | 1.00 | 15.8 | 67 | 8 | 14 | 1.00 | 0/4/0/0 | 0.210 |
| MdmApp | 5/5 | 10.51 | 0.02 | 6.64-10.53 | 1.58 | 10.0 | 45 | 10 | 23 | 1.00 | 0/12/0/0 | 0.060 |

### max5reject

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.28 | 0.05 | 0.25-0.88 | 1.00 | 376.5 | 48 | 5 | 15 | 1.01 | 0/0/15/0 | - |
| BoltFetchDesktop | 5/5 | 0.37 | 0.04 | 0.34-0.40 | 1.33 | 283.4 | 166 | 5 | 15 | 1.01 | 0/0/15/0 | 0.144 |
| IDM | 4/5 | 0.61 | 0.05 | 0.56-0.64 | 2.19 | 172.2 | 278 | 5 | 5 | 1.01 | 0/0/0/0 | 0.178 |
| MdmCli | 5/5 | 0.23 | 0.03 | 0.17-0.32 | 0.84 | 447.0 | 88 | 10 | 16 | 1.08 | 0/0/47/0 | 0.210 |
| MdmApp | 5/5 | 0.19 | 0.02 | 0.18-0.23 | 0.70 | 539.5 | 28 | 8 | 15 | 1.06 | 0/0/17/0 | 0.012 |

### pause

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 7.79 | 0.03 | 7.74-7.84 | 1.00 | 13.5 | 66 | 16 | 18 | 1.17 | 0/0/0/0 | - |
| MdmCli | 5/5 | 7.94 | 0.09 | 7.87-8.01 | 1.02 | 13.2 | 87 | 16 | 17 | 1.19 | 0/0/0/0 | 0.012 |

## Atlananlar / notlar

- boltfetch.exe son src commit'inden eski
- BoltFetch.exe son src commit'inden eski

## Basarisiz turlar

| konfig | senaryo | istemci | tur | neden |
|---|---|---|---|---|
| default | perconn2m | IDM | 3 | beklenmeyen IDM penceresi: #32770/; Internet Explorer_Hidden/ |
| default | norange | IDM | 2 | beklenmeyen IDM penceresi: #32770/; Internet Explorer_Hidden/ |
| default | max5reject | IDM | 6 | beklenmeyen IDM penceresi: #32770/; Internet Explorer_Hidden/ |

