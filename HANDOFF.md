# HANDOFF
_Son güncelleme: 17.12.2026_

## Şu anki hedef
Oturum mesajındaki "en çok kaynak tüketen uygulamalar" sürelerini düzeltmek, sonra projeyi ilerletmek.

## Son oturumda yapılanlar
- Hata bulundu: gösterilen süre CPU süresiydi (tüm çekirdekler toplamı) → oturum süresini aşıyordu.
- `AppUsage.ActiveSamples` sütunu eklendi (otomatik migration); süre artık "açık kaldığı süre", yüzde ise açıkken makine CPU'sunun ortalaması.
- Aynı isimli çoklu süreçler örnek başına tek satıra toplanıyor; ölü PID'ler sözlükten temizleniyor.
- Ortak `AppUsageFormatter` (oturum + haftalık mesaj). Derleme temiz; servis henüz yeniden kurulmadı.

## Sıradaki adım
- `.\install-service.ps1` ile yeniden kur, bir sonraki oturum mesajını kontrol et (geçiş oturumunda süreler kısmi olabilir).
- İlerletme fikirlerinden birini seç (README'ye bak / sohbet).

## Denenen ve işe yaramayanlar
- 

## Açık sorular
- Arka plan servisleri (vgc, svchost) listede kalsın mı, filtrelensin mi?
