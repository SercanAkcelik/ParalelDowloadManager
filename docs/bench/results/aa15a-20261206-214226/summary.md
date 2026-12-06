# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 40 olculen + 4 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### big1g

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 10/10 | 3.57 | 2.17 | 1.64-6.44 | 1.00 | 302.8 | 78 | 9 | 14 | 1.01 | 0/0/0/0 | - |
| BoltFetchCliBase | 10/10 | 2.56 | 0.73 | 1.15-4.16 | 0.72 | 421.0 | 115 | 9 | 15 | 1.01 | 0/0/0/0 | 0.212 |

## Konfigurasyon (b): herkes 8 baglanti

### big1g

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 10/10 | 2.65 | 0.54 | 2.09-3.44 | 1.00 | 408.2 | 70 | 9 | 14 | 1.01 | 0/0/0/0 | - |
| BoltFetchCliBase | 10/10 | 2.87 | 0.21 | 2.29-3.83 | 1.08 | 374.2 | 116 | 9 | 14 | 1.01 | 0/0/0/0 | 0.427 |

