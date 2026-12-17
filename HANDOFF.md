# HANDOFF
_Son güncelleme: 17.12.2026_

## Şu anki hedef
Bot komutlarını gerçek kullanımda doğrulamak, sonra sıradaki özelliğe geçmek.

## Son oturumda yapılanlar
- Uygulama süresi düzeltildi: CPU süresi yerine "açık kaldığı süre" + açıkken ort. CPU %.
- Liste sadece kullanıcı uygulamaları (`UserAppFilter`).
- Bot komutları: `/simdi`, `/bugun`, `/hafta`, `/yardim` (`BotCommandService`, long polling, sadece ayarlı ChatId).
- Mesaj üretimi `ReportBuilder`'da toplandı.
- `install-service.ps1`: servis artık publish'ten önce durduruluyor.
- Servis 17.12.2026 10:49'da yeni sürümle kuruldu; uyarı yok.

## Sıradaki adım
- Kullanıcı Telegram'dan komutları denesin; sorun varsa Event Viewer → Application → PcUptimeTelegramTracker (sadece Warning+ loglanıyor).
- Sonraki fikirler (kullanıcı onayladı): hariç tutma listesi (appsettings), ekran başı süre (kilit açma/kapama olayları), birim testleri.

## Denenen ve işe yaramayanlar
- Pencereli süreç kontrolü (MainWindowHandle) — servis oturum 0'da, kullanıcı masaüstünü göremiyor.

## Açık sorular
- Kalan gürültü (msedgewebview2, crashpad_handler, nvcontainer...) için hariç tutma listesi gerekli mi?
