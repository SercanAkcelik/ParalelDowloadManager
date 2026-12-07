# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 10 olculen + 2 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### max2

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchDesktop | 0/5 | - | - | - | - | - | - | - | - | - | 0/0/45/0 | - |

### gofile5

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchDesktop | 0/5 | - | - | - | - | - | - | - | - | - | 21/0/0/0 | - |

## Basarisiz turlar

| konfig | senaryo | istemci | tur | neden |
|---|---|---|---|---|
| default | max2 | BoltFetchDesktop | 2 | zaman asimi (30 sn) |
| default | max2 | BoltFetchDesktop | 3 | zaman asimi (30 sn) |
| default | max2 | BoltFetchDesktop | 4 | zaman asimi (30 sn) |
| default | max2 | BoltFetchDesktop | 5 | zaman asimi (30 sn) |
| default | max2 | BoltFetchDesktop | 6 | zaman asimi (30 sn) |
| default | gofile5 | BoltFetchDesktop | 2 | zaman asimi (83 sn) |
| default | gofile5 | BoltFetchDesktop | 3 | zaman asimi (83 sn) |
| default | gofile5 | BoltFetchDesktop | 4 | zaman asimi (83 sn) |
| default | gofile5 | BoltFetchDesktop | 5 | zaman asimi (83 sn) |
| default | gofile5 | BoltFetchDesktop | 6 | zaman asimi (83 sn) |

