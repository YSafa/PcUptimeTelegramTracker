# HANDOFF
_Son güncelleme: 18.12.2026_

## Şu anki hedef
Ekran başında olunan süre: kilitli / kilitsiz süreyi ayırıp mesajlara eklemek.

## Son oturumda yapılanlar
- Telegram HttpClient zaman aşımı 100 sn → 45 sn, bot yeniden deneme 15 → 5 sn (uykudan uyanınca ~2 dk sağırlık giderildi).
- `AppFilter:ExcludedProcesses` (appsettings.json): rapor anında uygulanan hariç tutma listesi, yeniden başlatma gerektirmez.
- Servis 18.12.2026'da yeniden kuruldu; uyarı yok.

## Sıradaki adım
- Ekran başı süre: servis `SessionChange` (WTS_SESSION_LOCK/UNLOCK, logon/logoff) bildirimlerini almalı (WindowsServiceLifetime alt sınıfı, CanHandleSessionChangeEvent). Bu olayların geçmişi varsayılan olarak tutulmuyor (Security 4800/4801 denetimi kapalı), bu yüzden servis kendi DB'sine yazmalı.
- Mesaja "🧑‍💻 Başında / 🔒 Kilitli" satırları.

## Denenen ve işe yaramayanlar
- Pencereli süreç kontrolü (MainWindowHandle) — servis oturum 0'da, kullanıcı masaüstünü göremiyor.

## Kullanıcı kararları
- Testler ve yeni fikirler (hatırlatma, /kapat) istenmedi — önerme.
