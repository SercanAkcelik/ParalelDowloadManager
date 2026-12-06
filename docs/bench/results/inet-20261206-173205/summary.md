# Karsilastirmali hiz testi - ozet

Makine: 13th Gen Intel(R) Core(TM) i7-13620H, 15.6 GB RAM, Microsoft Windows 11 Pro; .NET SDK 10.0.404; IDM v6.43b06 Trial; MDM mdm-cli 0.5.2.

Tur satiri: 75 olculen + 15 isinma (isinma ozete girmez). Sure = komut -> hedef dosya tam boyutta ve acilabilir (uctan uca, ms); IQR = ceyrekler arasi aralik; basari = sha256 tutan tur / olculen tur.
Mann-Whitney: BoltFetchCli e2e degerlerine karsi (basarili turlar), iki yonlu, normal yaklasim (baglanti duzeltmeli, 0.5 sureklilik); kucuk orneklemde (n < 8) yaklasiktir, tam dagilim kullanilmaz.

## Konfigurasyon (a): herkes kendi varsayilaninda (CLI 8, masaustu 4, IDM 8, MDM 8)

### tiny

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 0.09 | 0.02 | 0.07-0.15 | 1.00 | 2.9 | 60 | 1 | 2 | 1.00 | 0/0/0/0 | - |
| BoltFetchDesktop | 5/5 | 0.34 | 0.03 | 0.33-0.37 | 3.79 | 0.8 | 314 | 1 | 2 | 1.00 | 0/0/0/0 | 0.012 |
| IDM | 5/5 | 0.27 | 0.07 | 0.27-0.37 | 3.04 | 1.0 | 221 | 4 | 4 | 1.84 | 0/0/0/0 | 0.012 |
| MdmCli | 5/5 | 0.08 | 0.01 | 0.06-0.12 | 0.93 | 3.2 | 66 | 4 | 4 | 1.91 | 0/0/0/0 | 0.296 |
| MdmApp | 5/5 | 0.09 | 0.03 | 0.04-0.09 | 0.97 | 3.0 | 36 | 2 | 3 | 1.75 | 0/0/0/0 | 0.144 |

IDM: bu senaryoda kapatilan deneme surumu penceresi sayisi: 4.


## Gercek internet (sunucu sayaci yok; yalniz uctan uca; hat sinirina dayanir)

### inet-hetzner

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 0/5 | - | - | - | - | - | - | - | - | - | -/-/-/- | - |
| BoltFetchDesktop | 0/5 | - | - | - | - | - | - | - | - | - | -/-/-/- | - |
| IDM | 0/5 | - | - | - | - | - | - | - | - | - | -/-/-/- | - |
| MdmCli | 0/5 | - | - | - | - | - | - | - | - | - | -/-/-/- | - |
| MdmApp | 0/5 | - | - | - | - | - | - | - | - | - | -/-/-/- | - |

IDM: bu senaryoda kapatilan deneme surumu penceresi sayisi: 6.


### inet-github

| istemci | basari | medyan e2e (s) | IQR (s) | min-maks (s) | Cli orani | MB/s | baslangic (ms) | baglanti | istek | fazla indirme | 429/403/red/kesik | p (vs Cli) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| BoltFetchCli | 5/5 | 12.69 | 3.95 | 11.45-16.17 | 1.00 | 8.8 | - | - | - | - | -/-/-/- | - |
| BoltFetchDesktop | 5/5 | 12.91 | 2.23 | 11.93-16.25 | 1.02 | 8.6 | - | - | - | - | -/-/-/- | 0.835 |
| IDM | 4/5 | 13.32 | 2.81 | 10.61-15.25 | 1.05 | 8.4 | - | - | - | - | -/-/-/- | 0.713 |
| MdmCli | 5/5 | 14.43 | 1.66 | 10.16-15.98 | 1.14 | 7.7 | - | - | - | - | -/-/-/- | 1.000 |
| MdmApp | 5/5 | 9.94 | 1.24 | 9.40-11.90 | 0.78 | 11.2 | - | - | - | - | -/-/-/- | 0.022 |

IDM: bu senaryoda kapatilan deneme surumu penceresi sayisi: 4.


## Basarisiz turlar

| konfig | senaryo | istemci | tur | neden |
|---|---|---|---|---|
| internet | inet-hetzner | BoltFetchDesktop | 2 | zaman asimi (300 sn) |
| internet | inet-hetzner | IDM | 2 | zaman asimi (300 sn) |
| internet | inet-hetzner | MdmCli | 2 | cikis kodu 1: Error: network error |
| internet | inet-hetzner | MdmApp | 2 | zaman asimi (300 sn) |
| internet | inet-hetzner | BoltFetchCli | 2 | cikis kodu 3: Hata: Ağ hatası: An error occurred while sending the request. |
| internet | inet-hetzner | IDM | 3 | zaman asimi (300 sn) |
| internet | inet-hetzner | MdmCli | 3 | cikis kodu 1: Error: network error |
| internet | inet-hetzner | MdmApp | 3 | zaman asimi (300 sn) |
| internet | inet-hetzner | BoltFetchCli | 3 | cikis kodu 3: Hata: Ağ hatası: An error occurred while sending the request. |
| internet | inet-hetzner | BoltFetchDesktop | 3 | zaman asimi (300 sn) |
| internet | inet-hetzner | MdmCli | 4 | cikis kodu 1: Error: network error |
| internet | inet-hetzner | MdmApp | 4 | zaman asimi (300 sn) |
| internet | inet-hetzner | BoltFetchCli | 4 | cikis kodu 3: Hata: Ağ hatası: An error occurred while sending the request. |
| internet | inet-hetzner | BoltFetchDesktop | 4 | zaman asimi (300 sn) |
| internet | inet-hetzner | IDM | 4 | zaman asimi (300 sn) |
| internet | inet-hetzner | MdmApp | 5 | zaman asimi (300 sn) |
| internet | inet-hetzner | BoltFetchCli | 5 | cikis kodu 3: Hata: Ağ hatası: An error occurred while sending the request. |
| internet | inet-hetzner | BoltFetchDesktop | 5 | zaman asimi (300 sn) |
| internet | inet-hetzner | IDM | 5 | zaman asimi (300 sn) |
| internet | inet-hetzner | MdmCli | 5 | cikis kodu 1: Error: network error |
| internet | inet-hetzner | BoltFetchCli | 6 | cikis kodu 3: Hata: Ağ hatası: An error occurred while sending the request. |
| internet | inet-hetzner | BoltFetchDesktop | 6 | zaman asimi (300 sn) |
| internet | inet-hetzner | IDM | 6 | zaman asimi (300 sn) |
| internet | inet-hetzner | MdmCli | 6 | cikis kodu 1: Error: network error |
| internet | inet-hetzner | MdmApp | 6 | zaman asimi (300 sn) |
| internet | inet-github | IDM | 4 | beklenmeyen IDM penceresi: #32770/; Internet Explorer_Hidden/ |

