# SnowyDay

Windows 10/11 masaüstüne VSync senkronlu canlı kar yağışı, pencere üstü kar birikimi ve yılbaşı ışıkları ekleyen tek dosya masaüstü uygulaması.

![SnowyDay](assets/snowyday1.png)

## Özellikler

- **VSync Senkronlu Render (`Direct2D` + `DirectComposition`):** Ekran yenileme hızına (`DwmFlush`) uyumlu, odak çalmayan, tıklamaları alta geçiren şeffaf katman. Tam ekran uygulamalarda otomatik gizlenir.
- **Pencere Üstü Kar Birikimi:** Tam ekran olmayan pencerelerin üst kenarına (`DWMWA_EXTENDED_FRAME_BOUNDS`) kar biriktirir. Z-order maskelemesi ile ön plandaki pencereye taşmaz; görev çubuğunda birikmez.
- **Kapanma ve Sürükleme Fiziği:** Kar birikmiş pencere kapatıldığında karlar alttaki pencereye veya masaüstüne dökülür. Pencere sürüklendiğinde hareket yönünün tersindeki kenardan kar dökülür.
- **Yılbaşı Işıkları ve Efektler:** Klasik Yılbaşı, Sıcak Mum Altını, Buz Mavisi veya Kapalı ışık temaları; kristal kar taneleri ve fare imleci esintisi.
- **İz Bırakmayan Çalışma:** Varsayılan olarak diske ayar veya log yazmaz, kayıt defterine dokunmaz. Sistem tepsisinden kalıcı kayıt seçilebilir veya `İzleri Temizle ve Çık` ile tüm kalıntılar silinebilir.
- **TR / EN:** Windows sistem diline göre Türkçe veya İngilizce açılır.

## Kullanım

1. [Releases](../../releases) sayfasından `SnowyDay-win-x64.exe` (veya ARM64 için `SnowyDay-win-arm64.exe`) dosyasını indirin.
2. Çift tıklayarak çalıştırın. Kurulum veya .NET runtime gerekmez.
3. Sağ alttaki sistem tepsisi ikonundan ayarları yönetin:
   - **Sağ tık:** Kar yoğunluğu, ışık teması, pencere üstü kar, tam ekranda gizle, karları temizle, duraklat, `İzleri Temizle ve Çık`.
   - **Çift tık / Ayarlar:** Tanecik sayısı, hız, rüzgar, maksimum kar yüksekliği, ışık parlaklığı, kalıcı kayıt ve başlangıçta çalıştırma.

## Kaynaktan Derleme

Gereksinim: .NET 8 SDK (Windows 10/11)

```powershell
git clone https://github.com/srt1s/snowyday.git
cd snowyday
.\build.ps1
```

Çıktı `dist\win-x64\SnowyDay.exe` konumunda oluşur. ARM64 için `.\build.ps1 -Runtime win-arm64`, sistemde .NET 8 Desktop Runtime varsa küçük boyutlu derleme için `.\build.ps1 -FrameworkDependent` kullanabilirsiniz.

## Lisans

[MIT](LICENSE)
