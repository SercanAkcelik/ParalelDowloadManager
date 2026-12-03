# BoltFetch

BoltFetch, çok bağlantılı (work-stealing segmentli), devam ettirilebilir ve güvenli bir komut satırı indirme yöneticisidir. Hedef: .NET 10, Native AOT uyumlu çekirdek.

Mimari kurallar için `TASARIM.md`, faz takibi için `PLAN.md` dosyalarına bakın.

## Derleme ve test

Gereksinim: .NET SDK 10.0.404 (`global.json` ile sabitlenmiştir).

```
dotnet build -warnaserror
dotnet test
```

## Lisans

MIT
