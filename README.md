# GymAnnouncer

[Türkçe](#türkçe) | [English](#english)

---

## Ekran Görüntüleri / Screenshots

| Ana Sayfa / Dashboard | Anons Kuralları / Announcements |
|---|---|
| ![Ana Sayfa](docs/screenshots/01-dashboard.png) | ![Anons Kuralları](docs/screenshots/02-announcements.png) |

| Ses Ayarları / Audio Settings | Geçmiş / History |
|---|---|
| ![Ses Ayarları](docs/screenshots/03-audio-settings.png) | ![Geçmiş](docs/screenshots/04-history.png) |

| Genel Ayarlar / Settings |
|---|
| ![Genel Ayarlar](docs/screenshots/05-settings.png) |

---

<a name="türkçe"></a>
## Türkçe

GymAnnouncer, spor salonlarında gün boyu çalan arka plan müziğini (Spotify, tarayıcı, VLC vb.) anons zamanı geldiğinde yumuşak geçişle (fade-out) kısan, anonsu çalan ve bitince müziği tam olarak eski seviyesine (fade-in) döndüren modern bir **Windows 10/11 (.NET 8 / WPF)** masaüstü uygulamasıdır.

### Öne Çıkan Özellikler

- **Akıllı Ses Kısma (Audio Ducking)**:
  - **Uygulama Bazlı (Per-Application)** veya **Ana Ses (Master Volume)** modu.
  - Lineer / Ease-In-Out geçiş eğrileri, slider ile ayarlanabilir fade-out / fade-in ve ön/son bekleme süreleri.
  - Anons sırasında yeni açılan ses oturumlarını (ör. yeni şarkı/sekme) otomatik algılayıp kısma.
  - Çökme veya beklenmedik kapanışa karşı ses seviyelerini diske (`ducking-recovery.json`) yazıp açılışta otomatik kurtarma.
  - **Otomatik Sessizlik Kırpma (Auto-Trim)** ile anons başındaki/sonundaki boşlukları atlama.
- **Gerçek Zamanlı Ses Efektleri & Konuşma Netleştirme**:
  - **Yankı (Echo)**, **Salon (Reverb)**, **Megafon** ve **Radyo** efektleri; ayarlanabilir efekt yoğunluğu (Mix %), yankı gecikmesi (ms) ve tekrar (feedback) oranları.
  - **Kural Bazlı Efekt Seçimi (Override)** ile farklı anons kurallarına özel efekt atama.
  - **Konuşma Netleştirme (Kompresör)**: 85 Hz yüksek geçiren filtre, konuşma EQ'su ve dinamik kompresör ile anonsların müzik altında kaybolmasını önleme.
  - **Dahili Jingle Paketi**: Tek tıkla seçilebilen 4 hazır giriş/çıkış sesi (*Havalimanı/AVM Chime*, *Spor Salonu Gong*, *Yumuşak Bildirim*, *Dikkat Çift Bip*).
- **Esnek Zamanlama Motoru**:
  - Aralıklı (saate hizalı, başlangıçtan veya son anonstan itibaren), belirli saatler ve tek seferlik kurallar.
  - Slider ile ayarlanabilen aralık/sapma (jitter), temaya uyumlu tarih seçici (`DatePicker`) ve saat/dakika seçicileri, gün seçimi, aktif saat aralığı, kampanya tarih aralığı, tekrar sayısı, öncelik ve **tatil günleri takvimi**.
  - **Çift Dilli Anons (TR + EN)**: Ana anonsun hemen ardından ikinci bir ses dosyası veya kural düzenleyiciden tek tıkla üretilen İngilizce TTS okuma.
  - **Ses Sağlık Kontrolü**: Kurallardaki eksik ses dosyalarını, klasörleri veya jingle'ları otomatik tarayıp uyarma.
  - **Kural Kopyalama, Önizleme & Haftalık Program**: Tek tıkla kural çoğaltma, müziği kısmadan ses önizleme ve 7 günlük **Haftalık Anons Programı** görünümü.
  - **Her Menüden Anons Durdurma**: Kiosk modu dahil tüm sekmelerde üst başlıkta görünen anlık çalma göstergesi ve tek tıkla **Durdur / Es Geç** butonu.
  - **Kapanış Geri Sayımı Oluşturucu**: Kapanış saatine 30, 15 ve 5 dakika kala otomatik anons kuralları üretir.
- **Türkçe Metinden Sese (TTS) & Canlı Mikrofon**:
  - Doğal Türkçe Neural TTS (`tr-TR-EmelNeural`, `tr-TR-AhmetNeural` — v2 `Sec-MS-GEC` desteği) + çevrimdışı Windows WinRT ve SAPI5 ses desteği.
  - Ayarlar'dan **seslendirmen seçimi ve anında test**, ayarlanabilir **TTS konuşma hızı (`-5`..`+5`)**, kural düzenleyicide ses önizleme, ana sayfadan **hızlı TTS şablonları** (kaydet/sil/tek tıkla oku) veya **Canlı Mikrofon (Bas-Konuş)**.
- **Salon Operasyonu & Uzaktan Kontrol**:
  - **Modern Yerel Ağ Web Paneli (QR Kod & PIN)**: Yönetici izni gerektirmeyen yerel ağ sunucusu; Ayarlar'daki tıklanabilir URL veya QR kod ile telefondan tek okutmada bağlantı, isteğe bağlı **Web PIN koruması**, koyu/açık tema uyumu.
  - **Mobil Soundboard & Ses Kontrolü**: Telefondan aktif kuralları tek dokunuşla çalma, çalan anonsu durdurma, anons/kısma yüzdelerini ve **anons ses efektini** ayarlama, **Plaka / İsim Çağrısı** şablonlarıyla canlı TTS gönderme.
  - **Genel Klavye Kısayolları**: `Ctrl+Shift+M` (Bas-Konuş), `Ctrl+Shift+S` (Anonsu Durdur), `Ctrl+Shift+P` (15 Dk Duraklat / Devam Et).
  - **Kiosk Modu & PIN Koruması**: Personel ekranını kilitleme, ayarlara 4–6 haneli PIN ile erişim.
  - **Geçmiş Yönetimi**: Anons geçmişini arama/filtreleme, CSV'ye aktarma, tekil kayıt silme veya tüm geçmişi temizleme.
  - **Müzik Kesintisi Uyarısı**: Çalışma saatleri içinde arka plan müziği uzun süre susarsa uyarı verme.
  - **Profiller (Otomatik Geçiş) & Yedekleme**: Gün ve saate göre **otomatik profil geçişi**, tek tıkla manuel geçiş, tüm ayar ve ses dosyalarını `.gymann` (zip) olarak dışa/içe aktarma.
  - **Tema, Pencere & Sistem Tepsisi**: Kenar çubuğundan tek tıkla **Sistem / Açık / Koyu** tema geçişi, **6 vurgu rengi paleti**, canlı Windows tema takibi, pencere boyutu/konumu saklama, `--minimized` ile tepside başlama ve Türkçe/İngilizce dil desteği.

### Derleme, Test ve Yayınlama

```powershell
# Çözümü derle
dotnet build GymAnnouncer.sln -c Release

# Birim testleri çalıştır
dotnet test GymAnnouncer.sln -c Release

# Tek dosya (self-contained) Windows x64 yayını
dotnet publish src\GymAnnouncer.App\GymAnnouncer.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish\win-x64
```

---

<a name="english"></a>
## English

GymAnnouncer is a modern **Windows 10/11 (.NET 8 / WPF)** desktop application designed for gyms and fitness centers. It automatically plays scheduled announcements (`.mp3`, `.wav`, `.m4a`, `.ogg`) while smoothly ducking (fading out) background music players (Spotify, browsers, VLC, etc.) and restoring them to their exact previous volume (fade-in) once the announcement finishes.

### Key Features

- **Smart Audio Ducking**:
  - **Per-Application** (recommended) or **Master Volume** ducking modes.
  - Linear / Ease-In-Out fade curves with slider-configurable fade-out, fade-in, pre-delay, and post-delay durations.
  - Automatically detects and ducks newly spawned audio sessions during an announcement.
  - Crash-safe volume recovery (`ducking-recovery.json`) that restores ducked sessions on unexpected exit or next startup.
  - **Auto-Trim Silence** to skip leading/trailing silence in announcement files.
- **Real-Time Audio Effects & Voice Clarity**:
  - **Echo**, **Hall (Reverb)**, **Megaphone**, and **Radio** DSP effects with configurable mix %, echo delay (ms), and feedback %.
  - **Per-Rule Effect Override** to assign a specific effect to individual announcement rules.
  - **Voice Clarity (Compressor)**: 85 Hz high-pass filter, presence EQ, and soft-knee dynamic compressor so announcements cut through background music clearly.
  - **Built-In Jingle Pack**: 4 ready-to-use chimes/gongs (*Airport/Mall Chime*, *Gym Gong*, *Soft Ping*, *Alert Double-Beep*) selectable in one click.
- **Resilient Scheduling Engine**:
  - Interval (clock-aligned, from app start, or from last announcement), specific times, and one-time schedules.
  - Slider-based interval & jitter controls, themed `DatePicker` & hour/minute dropdown pickers, day-of-week pills, active time windows, campaign date ranges, repeat count, priority queue, and **holiday calendar**.
  - **Bilingual Announcements (Dual Audio / EN TTS)**: Play a secondary audio file or generate an English TTS announcement right after the primary announcement.
  - **Audio Health Check**: Automatically scans rules for missing audio files, folders, or jingles and surfaces a warning banner.
  - **Rule Duplicate, Preview & Weekly Schedule**: One-click rule cloning, non-ducking audio preview, and a 7-day **Weekly Schedule** overview.
  - **Global Stop / Skip**: Always-accessible now-playing indicator and **Stop / Skip** button in the top header across every tab (including Kiosk mode).
  - **Closing Countdown Generator**: Automatically creates 30, 15, and 5-minute pre-closing announcements.
- **Text-to-Speech (TTS) & Live Microphone**:
  - Natural Turkish Neural TTS (`tr-TR-EmelNeural`, `tr-TR-AhmetNeural` with v2 `Sec-MS-GEC`) + offline Windows WinRT and SAPI5 voice support.
  - **Voice selection & instant test** in Settings, configurable **TTS speech rate (`-5`..`+5`)**, instant **TTS audio preview** in the rule editor, **Quick TTS Templates** (save/delete/one-tap speak) on the Dashboard, and **Push-to-Talk** live microphone ducking.
- **Operations & Remote Control**:
  - **Modern Local Network Web Panel (QR Code & PIN)**: Zero-config LAN server (no admin rights required), clickable URL & scannable **QR code** in Settings, optional **Web PIN protection**, and automatic light/dark theme support.
  - **Mobile Soundboard & Volume Control**: Trigger any enabled rule in one tap, stop active playback, adjust announcement/ducking sliders and **audio effect settings**, and send templated **License Plate / Member Name** TTS calls from any phone on the same Wi-Fi.
  - **Global Keyboard Shortcuts**: `Ctrl+Shift+M` (Push-to-Talk), `Ctrl+Shift+S` (Stop Announcement), `Ctrl+Shift+P` (Pause 15m / Resume).
  - **Kiosk Mode & PIN Protection**: Lock settings with a 4–6 digit PIN and hide navigation for front-desk staff.
  - **History Management**: Search/filter playback history, export to CSV, delete individual entries, or clear all history.
  - **Silence Watchdog**: Alerts staff if background music stops unexpectedly during operating hours.
  - **Profiles (Auto-Switch) & Backup**: Day/time-based **automatic profile switching**, one-click manual switching, and full `.gymann` (zip) export/import.
  - **Themes, Window Persistence & System Tray**: Quick **System / Light / Dark** switcher in the sidebar, **6 accent color palettes**, live Windows theme tracking, saved window size/position, `--minimized` startup, and Turkish/English localization.

### Architecture

- **`src/GymAnnouncer.Core`**: UI-independent domain models, `DuckingEngine` state machine, `ScheduleCalculator`, `AnnouncementSchedulerService`, and `AudioFileSelector`.
- **`src/GymAnnouncer.Infrastructure`**: `NAudio` + `NAudio.Vorbis` audio/session services, `TtsService`, `PushToTalkService`, `LocalWebControlService`, `Serilog` daily rolling logs, and JSON stores.
- **`src/GymAnnouncer.App`**: .NET 8 WPF (MVVM / `CommunityToolkit.Mvvm`), iOS-inspired custom `ControlTemplate`s, `WindowChrome` title bar, and `.resx` localization.
- **`tests/GymAnnouncer.Tests`**: `xUnit` unit tests covering scheduling and the ducking state machine.

### Build, Test & Publish

```powershell
# Build solution
dotnet build GymAnnouncer.sln -c Release

# Run unit tests
dotnet test GymAnnouncer.sln -c Release

# Publish self-contained single-file Windows x64 executable
dotnet publish src\GymAnnouncer.App\GymAnnouncer.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish\win-x64
```

### Data & Logs

- Settings: `%AppData%\GymAnnouncer\settings.json` (example schema: `settings.example.json`)
- Crash recovery state: `%AppData%\GymAnnouncer\ducking-recovery.json`
- History: `%AppData%\GymAnnouncer\history.json`
- Logs (14-day retention): `%AppData%\GymAnnouncer\logs\gym-announcer-YYYYMMDD.log`
