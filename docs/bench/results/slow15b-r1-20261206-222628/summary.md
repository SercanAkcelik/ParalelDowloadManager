# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 20 olculen + 4 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 8.34 | 0.08 | 8.31-8.51 | 1.00 | 4.0 | 95 | 8 | 15 | 1.02 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 8.33 | 0.02 | 8.32-8.44 | 1.00 | 4.0 | 73 | 8 | 15 | 1.02 | 0/0/0/0 | 0.676 |

## Konfigurasyon (b): herkes 8 baglanti

### slow1of3

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 8.36 | 0.06 | 8.32-8.41 | 1.00 | 4.0 | 75 | 8 | 15 | 1.02 | 0/0/0/0 | - |
| BoltFetchCliBase | 5/5 | 8.35 | 0.05 | 8.33-8.48 | 1.00 | 4.0 | 64 | 8 | 15 | 1.00 | 0/0/0/0 | 0.676 |

