# PcUptimeTelegramTracker

[English](README.md) | **Türkçe**

Bilgisayarının ne kadar açık kaldığını, ne kadar uykuda olduğunu ve ne kadar gerçekten kullanıldığını takip eden, sonuçları bir Telegram botuna gönderen hafif bir Windows servisi. En çok CPU kullanan uygulamaları da raporlar. Bota istediğin an komut göndererek rapor da isteyebilirsin.

## Örnek mesaj

```
💻 Önceki Oturum Özeti
🕐 16.12.2026 20:20:00 → 17.12.2026 00:07:05
⏱️ Toplam: 3 sa 47 dk 5 sn
🟢 Uyanık: 3 sa 30 dk
   🧑‍💻 Başında: 2 sa 50 dk
   🔒 Kilitli: 40 dk
🌙 Uykuda: 17 dk 5 sn

🔥 En çok kaynak tüketen uygulamalar:
1. League of Legends — 2 sa 3 dk açık (ort. CPU %11,5)
2. League Client — 2 sa 23 dk açık (ort. CPU %9,7)
3. Spotify — 3 sa 25 dk açık (ort. CPU %2,5)
```

## Özellikler

- **Doğru açık kalma süresi**, Windows Hızlı Başlatma açıkken bile. Güvenilmez `EventLog` 6005/6006 olayları yerine `Kernel-Boot` 27 ve `User32` 1074 olaylarını kullanır.
- **Uyanık / uykuda / başında ayrımı**: Uyanık süre ayrıca "başında" (oturum açık ve ekran kilitsiz) ve "kilitli" olarak ikiye ayrılır. Windows kilitleme/açma anlarını varsayılan olarak kaydetmediği için servis bunları kendisi kaydeder.
- **Her oturum için Telegram özeti**: Kapatma/yeniden başlatma sonrası bir sonraki açılışta otomatik gönderilir. Kapanış anını yakalamaya çalışmaz, çünkü Windows kapanırken servislere çok az zaman tanır.
- **En çok kaynak tüketen 5 uygulama**: CPU süresine göre sıralanır, yanında uygulamanın ne kadar açık kaldığı ve açıkken ortalama ne kadar CPU kullandığı yazar. Arka plan servisleri ve Windows bileşenleri elenir. Yardımcı süreçler gizlenebilir ya da ait oldukları uygulamayla birleştirilebilir.
- **İstek üzerine bot komutları**: [Bot komutları](#bot-komutları) bölümüne bak.
- **Haftalık özet**, günlük dağılımla birlikte.
- **Hızlı Başlatma uyumlu**: Hızlı Başlatma, servisi yeniden başlatmak yerine mevcut süreci hazırda bekletmeden devam ettirebilir. Bu yüzden servis canlı açılış olayına da tepki verir.
- **Olay tabanlı, düşük yük**: Windows Olay Günlüğü'ne `EventLogWatcher` ile abone olur. Süreç örneklemesi dakikada bir çalışır.
- **Dayanıklı**: Telegram gönderimleri tekrar denenir (açılıştan hemen sonra internet genelde henüz hazır olmaz). Bot uykudan sonra kendiliğinden yeniden bağlanır. Servis çökerse otomatik yeniden başlar.
- Yerel SQLite depolama, harici bir veritabanı sunucusu gerekmez.

## Bot komutları

| Komut | Cevap |
|---|---|
| `/simdi` | Şu anki oturum |
| `/bugun` | Bugünün özeti (devam eden oturum dahil) |
| `/hafta` | Son 7 gün, günlük dağılımla |
| `/yardim` | Komut listesi |

Bot sadece `ChatId` olarak ayarlanan sohbete cevap verir. Botu bulan başka biri hiçbir veri alamaz. PC kapalıyken gönderilen komutlar açılışta atlanır, böylece eski bir cevap almazsın.

## Nasıl çalışır

1. Servis başlarken Windows Olay Günlüğü'nden önceki oturumun zaman çizelgesini (başlangıç, bitiş, uyanık/uyku aralıkları) çıkarır ve özetini gönderir. Servis o oturumun bir kısmında çalışmıyor olsa bile bu mümkündür.
2. Canlı bir `EventLogWatcher` aboneliği açılışları, uykuya geçişleri ve uyanmaları takip eder. Hızlı Başlatma açıkken kapatıp açmak aynı süreci devam ettirir, yeniden başlatmaz. Bu yüzden canlı açılış olayı da "önceki oturumu raporla" kontrolünü tetikler.
3. **Başında süre**: Servis oturum değişikliği bildirimlerine (kilitleme, açma, oturum açma, oturum kapatma) abone olur ve bunları kaydeder. Gecikmeli başlayan servis ilk girişi kaçırır. Bu yüzden başlarken mevcut durumu da kaydeder ve giriş anını `Winlogon` 7001 olayından alır. "Başında" süre, uyanık süre ile oturumun açık ve kilitsiz olduğu sürenin kesişimidir.
4. **Uygulama kullanımı**: Her 60 saniyede kullanıcının oturumunda çalışan süreçleri (Windows bileşenleri hariç) örnekler. Her süreç adı için CPU süresini ve uygulamanın kaç dakika açık kaldığını biriktirir. CPU süresi tüm çekirdeklerde toplandığı için gerçek süreyi aşabilir. Bu yüzden mesajda açık kalma süresi ve açıkken ortalama CPU payı gösterilir.
5. **Bot**: Telegram'ı uzun yoklama (`getUpdates`) ile dinler. Webhook ya da açık port gerekmez.
6. **Saatlik**: Haftalık özetin zamanı gelmiş mi diye bakar. Özet ancak gerçekten gönderildiğinde "gönderildi" sayılır. Ayrıca 14 günden eski verileri siler.

## Gereksinimler

- Windows 10/11
- [.NET 10 SDK](https://dotnet.microsoft.com/) (derlemek/yayınlamak için)
- Bir Telegram botu (aşağıdaki kuruluma bak)

## Kurulum

### 1. Telegram botu oluştur

1. Telegram'da [@BotFather](https://t.me/BotFather)'a yaz.
2. `/newbot` gönder ve isim ile kullanıcı adı seçmek için adımları izle.
3. BotFather sana bir **Bot Token** verecek, sakla.
4. Yeni botuna herhangi bir mesaj gönder, sonra şu adresi aç:
   `https://api.telegram.org/bot<TOKENIN>/getUpdates`
   Cevaptaki **Chat ID**'yi bul (`"chat":{"id": ...}`).

### 2. Uygulamayı ayarla

`PcUptimeTelegramTracker.Worker/appsettings.Local.json` dosyasını oluştur. Bu dosya git tarafından yok sayılır, token'ın asla commit'lenmez:

```json
{
  "Telegram": {
    "BotToken": "bot-token-buraya",
    "ChatId": "chat-id-buraya"
  }
}
```

**Token'ı asla `appsettings.json` dosyasına yazma**, o dosya commit'leniyor.

### 3. Windows servisi olarak kur

Repodaki betiği **Yönetici** PowerShell'de çalıştır:

```powershell
.\install-service.ps1
```

Betik şunları yapar:
- Varsa önce eski kurulumu durdurup kaldırır (çalışan servis dosyalarını kilitler).
- Projeyi Release modunda `C:\Services\PcUptimeTelegramTracker` klasörüne yayınlar ve yerel ayar dosyanı oraya kopyalar.
- Servisi gecikmeli otomatik başlatma ve çökmede otomatik yeniden başlatma ile kaydedip başlatır.

Her kod değişikliğinden sonra betiği tekrar çalıştır.

Ya da elle:

```powershell
dotnet publish PcUptimeTelegramTracker.Worker -c Release -r win-x64 --self-contained false -o C:\Services\PcUptimeTelegramTracker

# appsettings.Local.json dosyasını elle C:\Services\PcUptimeTelegramTracker klasörüne kopyala

sc.exe create PcUptimeTelegramTracker binPath= "C:\Services\PcUptimeTelegramTracker\PcUptimeTelegramTracker.Worker.exe" start= delayed-auto
sc.exe failure PcUptimeTelegramTracker reset= 86400 actions= restart/60000/restart/120000/restart/300000
Start-Service PcUptimeTelegramTracker
```

### Kaldırma

```powershell
Stop-Service PcUptimeTelegramTracker
sc.exe delete PcUptimeTelegramTracker
```

## Uygulama listesini özelleştirme

`appsettings.json` içindeki `AppFilter` bölümü uygulama listesini yönetir:

```json
"AppFilter": {
  "ExcludedProcesses": [ "msedgewebview2", "crashpad_handler" ],
  "Groups": {
    "League Client": [ "LeagueClient", "LeagueClientUx", "LeagueClientUxRender" ]
  }
}
```

- **`ExcludedProcesses`**: Hiç gösterilmeyecek süreç adları (`.exe` olmadan, büyük/küçük harf fark etmez).
- **`Groups`**: Birden çok süreci tek uygulama olarak gösterir, örneğin bir istemci ve onun arayüz yardımcıları. CPU süreleri toplanır, açık kalma süresi en uzun açık kalan üyeninkidir.

İkisi de rapor oluşturulurken uygulanır, yani değişiklik daha önce toplanmış verileri de etkiler. `C:\Services\PcUptimeTelegramTracker` içindeki kurulu kopyayı düzenlersen servisi yeniden başlatmana gerek kalmaz. Ama bir sonraki kurulum o kopyanın üzerine yazar, bu yüzden repodaki dosyayı da değiştir.

## Veriler

Her şey yerel olarak `C:\ProgramData\PcUptimeTelegramTracker\` klasöründe tutulur:

- `usage.db` (SQLite): oturumlar, uygulama kullanımı ve kilitleme/açma olayları. 14 günden eski veriler otomatik silinir.
- `state.json`: en son hangi oturumun raporlandığı ve son haftalık özetin ne zaman gönderildiği.

## Sorun giderme

Bir Telegram mesajı gelmezse servisin kendi kayıtlarına bak (sadece uyarılar ve hatalar kaydedilir):

1. **Olay Görüntüleyicisi** → **Windows Günlükleri** → **Uygulama**'yı aç, kaynağı `PcUptimeTelegramTracker` olarak filtrele.
2. Windows'un servisi gerçekten başlatıp durdurduğunu görmek için **Windows Günlükleri** → **Sistem**'i de `Service Control Manager` kaynağıyla filtrele.

Ya da PowerShell ile:

```powershell
Get-WinEvent -FilterHashtable @{LogName='Application'; ProviderName='PcUptimeTelegramTracker'; StartTime=(Get-Date).AddDays(-1)} | Select-Object TimeCreated, Id, LevelDisplayName, Message | Format-List
```

Normal ve zararsız uyarılar:

- **Açılıştan ya da uykudan uyandıktan hemen sonra**: İnternet bağlanırken başarısız bir gönderim ya da zaman aşımına uğrayan bir bot isteği. İkisi de otomatik tekrar denenir.
- **Tekrarlayan bot hataları (HTTP 409)**: Aynı bot token'ıyla başka bir kopya (örneğin debug çalıştırması) da Telegram'ı dinliyor. Bir token ile aynı anda sadece bir kopya komut alabilir.

## Kullanılan teknolojiler

- .NET 10 Worker Service
- [Telegram.Bot](https://github.com/TelegramBots/Telegram.Bot)
- Microsoft.Data.Sqlite
- Windows Olay Günlüğü (`System.Diagnostics.Eventing.Reader`) ve WTS oturum API'leri

## Dil hakkında

Bu proje kişisel kullanım için yapıldı, bu yüzden **loglar, Telegram mesajları ve bot komutları Türkçe**. Kod, yorumlar ve commit mesajları okunabilirlik için İngilizce.

## Lisans

Kişisel proje, henüz bir lisans belirtilmedi.
