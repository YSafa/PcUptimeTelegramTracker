# HANDOFF
_Son güncelleme: 17.12.2026_

## Şu anki hedef
Telegram bot komutları (`/simdi`, `/bugun`, `/hafta`): bot istek üzerine rapor göndersin.

## Son oturumda yapılanlar
- Uygulama süresi düzeltildi: CPU süresi yerine "açık kaldığı süre" (`AppUsage.ActiveSamples`) + açıkken ort. CPU %.
- Liste sadece kullanıcı uygulamalarına indirildi (`UserAppFilter`): servisler (oturum 0) ve Windows klasöründeki süreçler eleniyor.
- Servis henüz yeniden kurulmadı (`.\install-service.ps1`, yönetici).

## Sıradaki adım
- Servisi yeniden kur, sonraki oturum mesajını kontrol et (geçiş oturumunda süreler kısmi olabilir).
- Bot komutları: Telegram.Bot ile getUpdates/long polling, sadece ayarlı ChatId'den gelen komutlara cevap ver.

## Denenen ve işe yaramayanlar
- Pencereli süreç kontrolü (MainWindowHandle) — servis oturum 0'da, kullanıcı masaüstünü göremiyor.

## Açık sorular
- Kalan gürültü (msedgewebview2, crashpad_handler, nvcontainer...) için ayarlanabilir bir hariç tutma listesi gerekli mi?
