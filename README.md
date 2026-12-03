# Christmas Snow ❄️🎄

Windows 10/11 masaüstüne **GPU hızlandırmalı, VSync senkronlu canlı kar yağışı**, **pencerelerin üstünde gerçekçi kar birikimi** ve **yılbaşı ışıkları** getiren hafif, tıklama geçirgen (click-through) tek dosya masaüstü uygulaması.

> **Zero-Trace / İz Bırakmaz:** Varsayılan olarak diske ayar veya log yazmaz, kayıt defterine dokunmaz, görev çubuğunu (taskbar) temiz bırakır ve tüm tıklamaları altındaki uygulamalara geçirir.

---

## Özellikler / Features

- **VSync Senkronlu Akıcı Render (`Direct2D` + `DirectComposition`):** Ekranın yenileme hızına (`DwmFlush` ile 60/120/144 Hz) uyumlu, odak çalmayan ve oyun/tam ekran videolarda otomatik gizlenen şeffaf katman.
- **Pencere Üstü Kar Birikimi:** Tam ekran olmayan pencere modundaki uygulamaların üst kenarını (`DWMWA_EXTENDED_FRAME_BOUNDS`) algılar; üstte 3D hacimli yumuşak kar yığınları biriktirir. Z-order maskelemesi sayesinde ön plandaki pencerelerin üstüne taşmaz.
- **Kapanma & Sürükleme Fiziği:**
  - Kar birikmiş bir pencere **kapatıldığında veya küçültüldüğünde** üstündeki kar kütlesi parçacıklara ayrılıp alttaki pencereye ya da masaüstüne dökülür.
  - Pencere **sürüklendiğinde**, hareket yönünün tersindeki (eski yerinden ayrılan) kenardan kalibreli şekilde kar dökülür.
- **Yılbaşı Atmosferi:** Ekranın üst kısmında parlayıp sönen yılbaşı ışıkları (*Klasik Yılbaşı*, *Sıcak Mum Altını*, *Buz Mavisi* veya *Kapalı*), 6 köşeli kristal kar taneleri, çok katmanlı derinlik ve fare imleci esintisi.
- **Çift Dil (TR / EN):** Windows sistem diline göre Türkçe veya İngilizce arayüz.
- **İz Bırakmayan Çalışma:** Varsayılan olarak tüm ayarlar bellekte tutulur (`Ayarları diske kaydet` açık değilse `%AppData%` klasörü veya kayıt defteri girdisi oluşturmaz). Sistem tepsisindeki **İzleri Temizle ve Çık** seçeneği mevcut tüm kalıntıları anında siler.

---

## Nasıl Kullanılır? / How to Use

### 1. İndir ve Çalıştır (Kurulum Gerektirmez)
1. [Releases](../../releases) sayfasından `ChristmasSnow-win-x64.exe` (veya ARM64 cihazlar için `ChristmasSnow-win-arm64.exe`) dosyasını indirin.
2. Çift tıklayarak çalıştırın — herhangi bir kurulum veya .NET runtime gerektirmez.
3. Program çalıştığında sağ alttaki **sistem tepsisinde (saat yanı)** çam ağacı ikonu belirir:
   - **Sağ tık:** Kar yoğunluğu (*Hafif / Orta / Yoğun / Tipi*), yılbaşı ışıkları teması, pencere üstü kar, tam ekranda gizle, biriken karları temizle, duraklat ve **İzleri Temizle ve Çık**.
   - **Çift tık / Ayarlar...:** Tanecik sayısı, yağış hızı, rüzgar gücü, maksimum kar yüksekliği, ışık parlaklığı, fare esintisi, kalıcı kayıt ve başlangıçta başlatma seçenekleri.

---

## Kaynaktan Derleme / Build from Source

Gereksinim: **.NET 8 SDK** (Windows 10/11)

```powershell
git clone https://github.com/srt1s/christmas-snow.git
cd christmas-snow

# Tek dosya taşınabilir (self-contained) .exe oluşturur:
.\build.ps1
```

Çıktı dosyası `dist\win-x64\ChristmasSnow.exe` konumunda oluşur.

İsteğe bağlı parametreler:
```powershell
# ARM64 için derle
.\build.ps1 -Runtime win-arm64

# Sistemde .NET 8 Desktop Runtime zaten kuruluysa (~3 MB hafif sürüm)
.\build.ps1 -FrameworkDependent
```

---

## Lisans

[MIT](LICENSE)
