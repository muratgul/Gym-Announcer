# GymAnnouncer — Spor Salonu Periyodik Anons Uygulaması

GymAnnouncer, spor salonlarında gün boyu çalan arka plan müziğini (Spotify, tarayıcı, VLC vb.) anons zamanı geldiğinde yumuşak geçişle (fade-out) kısan, anonsu çalan ve bitince müziği tam olarak eski seviyesine (fade-in) döndüren modern bir **Windows 10/11 (.NET 8 / WPF)** masaüstü uygulamasıdır.

---

## Ekran Görüntüleri

### Ana Sayfa (Dashboard)
![Ana Sayfa](docs/screenshots/01-dashboard.png)

### Anons Kuralları
![Anons Kuralları](docs/screenshots/02-announcements.png)

### Ses Ayarları (Ducking & Oturumlar)
![Ses Ayarları](docs/screenshots/03-audio-settings.png)

### Geçmiş
![Geçmiş](docs/screenshots/04-history.png)

### Genel Ayarlar
![Genel Ayarlar](docs/screenshots/05-settings.png)

---

## Öne Çıkan Özellikler

- **Akıllı Ses Kısma (Audio Ducking)**:
  - **Uygulama Bazlı (Per-Application)** veya **Ana Ses (Master Volume)** modu.
  - Lineer / Ease-In-Out geçiş eğrileri, ayarlanabilir fade-out / fade-in ve ön/son bekleme süreleri.
  - Anons sırasında yeni açılan ses oturumlarını (ör. yeni şarkı/sekme) otomatik algılayıp kısma.
  - Çökme veya beklenmedik kapanışa karşı ses seviyelerini diske (`ducking-recovery.json`) yazıp açılışta otomatik kurtarma.
  - **Otomatik Sessizlik Kırpma (Auto-Trim)** ile anons başındaki/sonundaki boşlukları atlama.
- **Esnek Zamanlama Motoru**:
  - Aralıklı (saate hizalı, başlangıçtan veya son anonstan itibaren), belirli saatler ve tek seferlik kurallar.
  - Gün seçimi, aktif saat aralığı, kampanya tarih aralığı, sapma (jitter), tekrar sayısı, öncelik ve **tatil günleri takvimi**.
  - **Kapanış Geri Sayımı Oluşturucu**: Kapanış saatine 30, 15 ve 5 dakika kala otomatik anons kuralları üretir.
- **Türkçe Metinden Sese (TTS) & Canlı Mikrofon**:
  - Doğal Türkçe Neural TTS (`tr-TR-EmelNeural`) + çevrimdışı Windows WinRT Türkçe ses desteği.
  - Ana sayfadan anlık metin anonsu okutma veya **Canlı Mikrofon (Bas-Konuş)** ile müziği kısıp canlı anons yapma.
- **Salon Operasyonu & Uzaktan Kontrol**:
  - **Yerel Ağ Web Paneli**: Aynı Wi-Fi üzerindeki telefondan duraklatma, devam ettirme, sonraki anonsu çalma ve canlı TTS gönderme.
  - **Kiosk Modu & PIN Koruması**: Personel ekranını kilitleme, ayarlara 4–6 haneli PIN ile erişim.
  - **Müzik Kesintisi Uyarısı**: Çalışma saatleri içinde arka plan müziği uzun süre susarsa uyarı verme.
  - **Profiller & Yedekleme**: Tek tıkla profil geçişi, tüm ayar ve ses dosyalarını `.gymann` (zip) olarak dışa/içe aktarma.
  - **Sistem Tepsisi & Otomatik Başlangıç**: Windows açılışında `--minimized` ile tepside başlama, Türkçe/İngilizce dil ve Açık/Koyu/Sistem tema desteği.

---

## Mimari ve Proje Yapısı

- **`src/GymAnnouncer.Core`**: Arayüzden bağımsız domain modelleri, `DuckingEngine` durum makinesi, `ScheduleCalculator`, `AnnouncementSchedulerService`, `AudioFileSelector`.
- **`src/GymAnnouncer.Infrastructure`**: `NAudio` + `NAudio.Vorbis` ses/oturum servisleri (`.mp3`, `.wav`, `.m4a`, `.ogg`), `TtsService`, `PushToTalkService`, `LocalWebControlService`, `Serilog` günlük loglama ve JSON depoları.
- **`src/GymAnnouncer.App`**: .NET 8 WPF (MVVM / `CommunityToolkit.Mvvm`), iOS/macOS Ayarlar esintili özel `ControlTemplate`'ler, `WindowChrome` özel başlık çubuğu ve `.resx` yerelleştirme.
- **`tests/GymAnnouncer.Tests`**: `xUnit` birim testleri (zamanlama ve ducking durum makinesi).

---

## Derleme, Test ve Yayınlama

```powershell
# Çözümü derle
dotnet build GymAnnouncer.sln -c Release

# Birim testleri çalıştır
dotnet test GymAnnouncer.sln -c Release

# Tek dosya (self-contained) Windows x64 yayını
dotnet publish src\GymAnnouncer.App\GymAnnouncer.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish\win-x64
```

İsteğe bağlı kurulum sihirbazı için `installer.iss` dosyasını Inno Setup ile derleyebilirsiniz.

---

## Ayar ve Log Konumları

- Ayarlar: `%AppData%\GymAnnouncer\settings.json` (örnek şema: `settings.example.json`)
- Çökme kurtarma durumu: `%AppData%\GymAnnouncer\ducking-recovery.json`
- Geçmiş: `%AppData%\GymAnnouncer\history.json`
- Loglar (14 gün saklama): `%AppData%\GymAnnouncer\logs\gym-announcer-YYYYMMDD.log`
