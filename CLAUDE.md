# PcUptimeTelegramTracker

## Ne yapıyor
Windows servisi: PC'nin açık/uyku sürelerini Windows Event Log'dan çıkarır, her oturum sonunda (bir sonraki açılışta) ve haftalık olarak Telegram'a özet gönderir. 60 sn'de bir süreçleri örnekleyip en çok kaynak tüketen uygulamaları raporlar.

## Teknoloji
- Dil / framework: C# / .NET 10 Worker Service (`net10.0-windows`)
- Önemli kütüphaneler: Telegram.Bot, Microsoft.Data.Sqlite, System.Diagnostics.Eventing.Reader

## Çalıştırma
- Derleme: `dotnet build PcUptimeTelegramTracker.Worker`
- Kurulum/çalıştırma: yönetici PowerShell'de `.\install-service.ps1` (publish → `C:\Services\PcUptimeTelegramTracker`, servis kaydı)
- Test: test projesi yok
- Veri: `C:\ProgramData\PcUptimeTelegramTracker\usage.db` (SQLite) ve `state.json`

## Klasör yapısı
- `PcUptimeTelegramTracker.Worker/Worker.cs`: ana döngü, oturum mesajı
- `Services/`: UptimeTracker (event log), ProcessUsageCollector (CPU örnekleme), WeeklyReport, TelegramNotifier, formatlayıcılar
- `Storage/`: UsageRepository (SQLite), SessionStateStore (json)
- `Models/`: DTO'lar

## Kurallar
- Sadece istenen yere dokun; ilgisiz kodu "iyileştirme".
- Büyük işlerde önce sorularla netleştir, plan çıkar, onay al, sonra kod yaz.
- Hata düzeltme ile refactor'u aynı adımda karıştırma.
- **Telegram bot token / chat ID asla commit'lenmez.** Sadece `appsettings.Local.json`'da (gitignore'da). İçeriğini okuma/yazdırma.
- Log ve Telegram mesajları Türkçe; kod, yorum, commit mesajları İngilizce.

## Kalıcı kararlar
- Oturum tespiti Kernel-Boot 27 / USER32 1074 / Kernel-Power 41-42-1 / Power-Troubleshooter 1 ile — Fast Startup 6005/6006'yı atlayabiliyor.
- Uygulama süresi = açık olduğu örnek sayısı × 60 sn (`AppUsage.ActiveSamples`); sıralama CPU süresine göre. CPU süresi çekirdekler toplamı olduğu için oturum süresini aşabiliyor, kullanıcıya süre olarak gösterilmez.

- Uygulama listesi = oturum 0 dışında çalışan + programı Windows klasöründe olmayan süreçler (`UserAppFilter`). Servis oturum 0'da olduğu için kullanıcı pencerelerini göremez; "pencereli mi" kontrolü ancak kullanıcı oturumunda çalışan ayrı bir yardımcı süreçle yapılabilir.

- Ekran başı süre = uyanık aralıklar ∩ (oturum açık + kilitsiz) aralıklar. Kilit olayları servis tarafından canlı kaydedilir (Windows varsayılan olarak tutmaz); verisi olmayan oturumda satırlar gizlenir, tahmin yazılmaz.
- Hariç tutma ve gruplama rapor anında uygulanır (kayıt anında değil), böylece ayar değişikliği geçmiş veriyi de etkiler.

## Oturum kuralları
- Oturum başında HANDOFF.md'yi oku.
- "Bitirelim" denince HANDOFF.md'yi güncelle.
- Yeni istek öncekinden bağımsızsa /clear öner.
