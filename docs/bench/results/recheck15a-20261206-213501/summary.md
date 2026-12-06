# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 80 olculen + 8 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### big1g

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 10/10 | 3.45 | 2.81 | 2.23-7.42 | 1.00 | 311.1 | 83 | 8 | 15 | 1.01 | 0/0/0/0 | - |
| BoltFetchCliBase | 10/10 | 2.78 | 0.69 | 1.35-5.30 | 0.81 | 386.6 | 75 | 9 | 14 | 1.01 | 0/0/0/0 | 0.141 |

### drop2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 10/10 | 0.36 | 0.09 | 0.28-0.58 | 1.00 | 145.1 | 52 | 8 | 25 | 1.00 | 0/0/0/40 | - |
| BoltFetchCliBase | 10/10 | 0.37 | 0.10 | 0.32-0.46 | 1.02 | 142.2 | 49 | 8 | 26 | 1.00 | 0/0/0/41 | 0.910 |

## Konfigurasyon (b): herkes 8 baglanti

### big1g

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 10/10 | 3.97 | 0.75 | 3.15-5.81 | 1.00 | 270.3 | 86 | 8 | 14 | 1.00 | 0/0/0/0 | - |
| BoltFetchCliBase | 10/10 | 2.89 | 0.63 | 2.40-5.38 | 0.73 | 372.3 | 69 | 8 | 14 | 1.01 | 0/0/0/0 | 0.014 |

### drop2m

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 10/10 | 0.35 | 0.06 | 0.27-0.45 | 1.00 | 151.3 | 75 | 8 | 25 | 1.00 | 0/0/0/41 | - |
| BoltFetchCliBase | 10/10 | 0.35 | 0.09 | 0.26-0.45 | 1.00 | 151.8 | 66 | 8 | 25 | 1.00 | 0/0/0/41 | 0.910 |

