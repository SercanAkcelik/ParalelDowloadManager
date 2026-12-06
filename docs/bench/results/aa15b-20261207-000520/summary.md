# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 20 olculen + 4 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### big1g

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 3.09 | 1.44 | 2.54-7.26 | 1.00 | 347.1 | 75 | 8 | 14 | 1.01 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 2.64 | 0.33 | 1.67-3.89 | 0.85 | 406.4 | 118 | 8 | 14 | 1.01 | 0/0/0/0 | 0.144 |

## Konfigurasyon (b): herkes 8 baglanti

### big1g

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 3.47 | 0.14 | 2.94-4.02 | 1.00 | 309.6 | 75 | 8 | 14 | 1.01 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 2.92 | 0.56 | 2.50-4.12 | 0.84 | 367.9 | 80 | 8 | 14 | 1.01 | 0/0/0/0 | 0.210 |

