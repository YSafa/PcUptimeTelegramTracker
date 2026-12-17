# HANDOFF
_Son güncelleme: 18.12.2026_

## Şu anki hedef
Yok — kullanıcının yeni isteğini bekle.

## Son oturumda yapılanlar
- Bot uyanış sonrası hızlı toparlanıyor (HttpClient 45 sn, yeniden deneme 5 sn).
- `AppFilter:ExcludedProcesses` ve `AppFilter:Groups` (appsettings.json, rapor anında, yeniden başlatmasız). League istemcisi + Ux/UxRender tek satır "League Client".
- Ekran başı süre: `PresenceTracker` + `PresenceAwareServiceLifetime` (SCM session-change), `PresenceEvents` tablosu, `Sessions.PresentSeconds`. Win+L testiyle doğrulandı.
- Haftalık özet artık tekrar denemeli ve sadece başarıda işaretleniyor; veri saklama 14 gün, temizlik saatlik; kullanılmayan kod kaldırıldı.
- Servis 18.12.2026 kuruldu; uyarı yok.

## Sıradaki adım
- Kullanıcıdan yeni istek. Gürültü görürse ExcludedProcesses / Groups'a ekle.

## Denenen ve işe yaramayanlar
- Pencereli süreç kontrolü (MainWindowHandle) — servis oturum 0'da, kullanıcı masaüstünü göremiyor.

## Kullanıcı kararları
- Testler ve yeni fikirler (hatırlatma, /kapat) istenmedi — önerme.

## Notlar
- DB'yi okumak için: `C:\msys64\ucrt64\bin\sqlite3.exe "file:C:/ProgramData/PcUptimeTelegramTracker/usage.db?mode=ro"`
- Kurulum yönetici ister: `Start-Process powershell -Verb RunAs` ile betik çalıştırılıp çıktı log dosyasına yönlendirildi (UAC'yi kullanıcı onaylar).
