# GymAnnouncer

[Türkçe](#türkçe) | [English](#english)

---

## Ekran Görüntüleri / Screenshots

| Ana Sayfa / Dashboard | Anons Kuralları / Announcements |
|---|---|
| ![Ana Sayfa](docs/screenshots/01-dashboard.png?v=1.0.6) | ![Anons Kuralları](docs/screenshots/02-announcements.png?v=1.0.6) |

| Ses Ayarları / Audio Settings | Geçmiş / History |
|---|---|
| ![Ses Ayarları](docs/screenshots/03-audio-settings.png?v=1.0.6) | ![Geçmiş](docs/screenshots/04-history.png?v=1.0.6) |

| Genel Ayarlar / Settings |
|---|
| ![Genel Ayarlar](docs/screenshots/05-settings.png?v=1.0.6) |

---

<a name="türkçe"></a>
## Türkçe

GymAnnouncer, spor salonlarında gün boyu çalan arka plan müziğini (Spotify, tarayıcı, VLC vb.) anons zamanı geldiğinde yumuşak geçişle (fade-out) kısan, anonsu çalan ve bitince müziği tam olarak eski seviyesine (fade-in) döndüren modern bir **Windows 10/11 (.NET 8 / WPF)** masaüstü uygulamasıdır.

### Öne Çıkan Özellikler

- **Akıllı Ses Kısma (Audio Ducking) & Medya Kontrolü**:
  - **Uygulama Bazlı (Per-Application)** veya **Ana Ses (Master Volume)** modu; ayrıca **Kısmak Yerine Medyayı Duraklat (SMTC)** ve Dashboard / Web Panel'de anlık çalan medya başlığı gösterimi.
  - Lineer / Ease-In-Out geçiş eğrileri, slider ile ayarlanabilir fade-out / fade-in ve ön/son bekleme süreleri.
  - Anons sırasında yeni açılan ses oturumlarını (ör. yeni şarkı/sekme) otomatik algılayıp kısma.
  - Çökme veya beklenmedik kapanışa karşı ses seviyelerini diske (`ducking-recovery.json`) yazıp açılışta otomatik kurtarma.
  - **Otomatik Sessizlik Kırpma (Auto-Trim)** ve **RMS/LUFS Ses Seviyesi Normalizasyonu**.
  - **Çoklu Bölge (Multi-Zone) Ses Çıkışı** ile anonsları aynı anda birden fazla ses kartına/bölgeye yönlendirme.
  - **Saat Bazlı Ses Eğrisi (Peak Hours)** ile yoğun saatlere özel otomatik anons ve kısma seviyeleri.
- **Gerçek Zamanlı Ses Efektleri, Kayıt & Konuşma Netleştirme**:
  - **Yankı (Echo)**, **Salon (Reverb)**, **Megafon** ve **Radyo** efektleri; ayarlanabilir efekt yoğunluğu (Mix %), yankı gecikmesi (ms) ve tekrar (feedback) oranları.
  - **Kural Bazlı Efekt Seçimi (Override)** ile farklı anons kurallarına özel efekt atama.
  - **Konuşma Netleştirme (Kompresör)**: 85 Hz yüksek geçiren filtre, konuşma EQ'su ve dinamik kompresör ile anonsların müzik altında kaybolmasını önleme.
  - **Uygulama İçi Ses Kayıt Stüdyosu**: Mikrofondan doğrudan `.wav` kaydı alıp kurala veya kütüphaneye ekleme.
  - **TTS Fon Müziği (Ambient Bed)**: Anonslar okunurken/çalınırken arkada kısık seviyede fon müziği miksleme; **anons kuralına özel fon müziği dosyası, seviyesi ve kapatma seçeneği** ve fon müziği anonstan uzunsa anons bittiğinde otomatik durma.
  - **Dahili Jingle Paketi**: Tek tıkla seçilebilen 4 hazır giriş/çıkış sesi (*Havalimanı/AVM Chime*, *Spor Salonu Gong*, *Yumuşak Bildirim*, *Dikkat Çift Bip*).
- **Esnek Zamanlama, Grup Dersleri & HIIT Zamanlayıcı**:
  - Aralıklı (saate hizalı, başlangıçtan veya son anonstan itibaren), belirli saatler ve tek seferlik kurallar.
  - Slider ile ayarlanabilen aralık/sapma (jitter), temaya uyumlu tarih seçici (`DatePicker`) ve saat/dakika seçicileri, gün seçimi, aktif saat aralığı, kampanya tarih aralığı, tekrar sayısı, öncelik ve **tatil günleri takvimi (.ics içe aktarma destekli)**.
  - **Grup Dersleri & Stüdyo Hatırlatıcıları**: Ders programını elle veya `.ics` dosyasından ekleyip dersten belirlenen dakika önce otomatik sesli + bildirimli hatırlatma; tek tıkla **▶ Test**.
  - **HIIT / Antrenman Zamanlayıcı**: Çalışma/dinlenme süreleri ve tur sayısını `+/-` veya fare tekerleği ile ayarlayıp grup antrenmanları için otomatik gong/bip döngüsü başlatma.
  - **Çift Dilli Anons (TR + EN)**: Ana anonsun hemen ardından ikinci bir ses dosyası veya kural düzenleyiciden tek tıkla üretilen İngilizce TTS okuma.
  - **Ses Sağlık Kontrolü**, **Kural Kopyalama**, **Haftalık Program**, **Her Menüden Anons Durdurma** ve **Kapanış Geri Sayımı Oluşturucu**.
- **Türkçe Metinden Sese (TTS), Önbellek & Canlı Mikrofon**:
  - Doğal Türkçe Neural TTS (`tr-TR-EmelNeural`, `tr-TR-AhmetNeural` — v2 `Sec-MS-GEC` desteği) + **Çevrimdışı Neural TTS Disk Önbelleği** + Windows WinRT ve SAPI5 ses desteği.
  - **Dinamik TTS Değişkenleri**: `{saat}`, `{tarih}`, `{gun}`, `{kapanisa_kalan}`, `{salon_adi}` yer tutucuları.
  - Ayarlar'dan **seslendirmen seçimi ve anında test**, ayarlanabilir **TTS konuşma hızı (`-5`..`+5`)**, ana sayfadan **hızlı TTS şablonları** ve **Canlı Mikrofon (Bas-Konuş)**.
- **Salon Operasyonu, Acil Durum, Bildirimler & Uzaktan Kontrol**:
  - **Acil Durum / Tahliye Anonsu (Panic Button)**: Dashboard ve Web Panel'den tek tıkla müziği %0'a indirip acil durum kaydını/TTS'ini döngüde çalma.
  - **Modern Yerel Ağ Web Paneli (QR Kod, PIN & Webhook API)**: Telefondan ses/efekt/soundboard/HIIT/Acil Durum kontrolü; dış CRM/turnike sistemleri için `X-Api-Token` destekli `/api/webhook/tts` ve `/api/webhook/play` uçları.
  - **Telegram & Discord Bildirimleri**: Müzik kesintisi veya acil durumlarda anlık yönetici bildirimi.
  - **Merkezi Şube Senkronizasyonu**: Çoklu şubeler için ortak klasör veya HTTP JSON manifest üzerinden kural ve takvim senkronizasyonu.
  - **Kapsamlı Çift Dilli Yardım Popup'ları**: Her sayfa için Türkçe/İngilizce bağlama duyarlı yardım rehberi (`❓ Yardım`).
  - **Analitik Özeti & Geçmiş Yönetimi**: Çalınan/atlanan/hata sayıları, toplam anons süresi, arama/filtreleme ve CSV dışa aktarma.
  - **Otomatik Güncelleme Kontrolü**: GitHub Releases üzerinden yeni sürüm kontrolü (`muratgul/Gym-Announcer`).
  - **Genel Klavye Kısayolları** (`Ctrl+Shift+M`, `Ctrl+Shift+S`, `Ctrl+Shift+P`), **Kiosk Modu & PIN**, **Profiller (Otomatik Geçiş)**, **`.gymann` Yedekleme** ve **Tema / Sistem Tepsisi**.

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

- **Smart Audio Ducking & Media Control**:
  - **Per-Application** or **Master Volume** ducking modes, plus **Pause Media Instead of Duck (SMTC)** and live Now Playing track display.
  - Linear / Ease-In-Out fade curves, crash-safe volume recovery (`ducking-recovery.json`), **Auto-Trim Silence**, and **RMS/LUFS Loudness Normalization**.
  - **Multi-Zone Audio Output** to broadcast simultaneously across multiple output devices, plus **Time-of-Day Volume Curve** for peak hours.
- **Real-Time Audio Effects, Recording & Voice Clarity**:
  - **Echo**, **Hall (Reverb)**, **Megaphone**, and **Radio** DSP effects with per-rule overrides, 85 Hz Voice Clarity compressor, and **Built-In Jingle Pack**.
  - **In-App Voice Recording Studio** to record `.wav` clips directly from your microphone, plus **TTS & Per-Announcement Ambient Bed** mixing (with per-rule file/volume/disable settings and automatic cutoff when the announcement ends).
- **Resilient Scheduling, Group Classes & HIIT Timer**:
  - Interval, specific times, and one-time schedules with jitter, active windows, campaign dates, priority queue, and **`.ics` holiday/class calendar import**.
  - **Group Class & Studio Reminders** with one-click **`▶ Test`** and **HIIT / Interval Workout Timer** with mouse-wheel & `+/-` controls.
  - **Bilingual Announcements**, **Audio Health Check**, **Weekly Schedule**, **Global Stop / Skip**, and **Closing Countdown Generator**.
- **Text-to-Speech (TTS), Offline Cache & Live Microphone**:
  - Natural Turkish Neural TTS (`tr-TR-EmelNeural`, `tr-TR-AhmetNeural`) + **Offline Neural TTS Disk Cache** + Windows WinRT/SAPI5 voices.
  - **Dynamic TTS Placeholders** (`{time}`, `{date}`, `{day}`, `{closing_in}`, `{gym_name}` / Turkish equivalents), **Quick TTS Templates**, and **Push-to-Talk** live microphone.
- **Operations, Emergency, Alerts & Remote Control**:
  - **Emergency / Evacuation Panic Button** (Dashboard & Web Panel) that mutes background audio and loops emergency audio/TTS.
  - **Modern LAN Web Panel (QR Code, PIN & Webhook API)**: Mobile soundboard, volume/effects, HIIT/Emergency controls, and `/api/webhook/tts` + `/api/webhook/play` endpoints with `X-Api-Token`.
  - **Telegram / Discord Notifications**, **Multi-Branch Central Sync**, **Analytics Summary**, **GitHub Releases Auto-Updater Check**, and **Bilingual Context-Aware Help Popups (`❓ Help`)**.
  - **Global Hotkeys**, **Kiosk Mode & PIN**, **Auto-Switch Profiles**, **`.gymann` Backup**, and **Themes / System Tray**.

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
