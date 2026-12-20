using GymAnnouncer.App.ViewModels;

namespace GymAnnouncer.App.Services;

public sealed record HelpItem(string Icon, string Title, string Description);

public sealed record HelpPageContent(
    NavPage Page,
    string TabLabel,
    string HeaderTitle,
    string Summary,
    IReadOnlyList<HelpItem> Items);

public static class AppHelpContent
{
    public static IReadOnlyList<HelpPageContent> GetAllPages(string language)
    {
        bool isEn = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase);
        return isEn ? EnglishPages : TurkishPages;
    }

    public static HelpPageContent GetPage(NavPage page, string language)
    {
        var all = GetAllPages(language);
        return all.FirstOrDefault(p => p.Page == page) ?? all[0];
    }

    private static readonly IReadOnlyList<HelpPageContent> TurkishPages = new[]
    {
        new HelpPageContent(
            NavPage.Dashboard,
            "🏠 Ana Sayfa",
            "Ana Sayfa — Canlı Durum & Hızlı Kontroller",
            "Salonun anlık anons durumunu izleyebileceğiniz, canlı mikrofon/TTS anonsu geçebileceğiniz, acil durum ve HIIT zamanlayıcıyı yönetebileceğiniz kontrol merkezidir.",
            new HelpItem[]
            {
                new("⏱️", "Durum & Geri Sayım", "Zamanlayıcının çalışıp çalışmadığını, sıradaki anonsun adını ve kalan süreyi gösterir. '15 Dk Duraklat', '1 Saat Duraklat' veya 'Bugün Kapat' ile planlı anonsları geçici olarak durdurabilirsiniz."),
                new("🎙️", "Canlı Mikrofon (Bas-Konuş)", "Butona basarak veya Ctrl+Shift+M kısayoluyla arka plan müziğini otomatik kısarak mikrofondan canlı anons yapabilirsiniz."),
                new("🗣️", "Hızlı TTS & Dinamik Değişkenler", "Metin yazıp 'Şimdi Oku' ile anında seslendirebilirsiniz. Metin içinde {saat}, {tarih}, {gun}, {kapanisa_kalan} ve {salon_adi} değişkenlerini kullanabilirsiniz. Sık kullanılan metinleri şablon olarak kaydedebilirsiniz."),
                new("🚨", "Acil Durum (Panic Button) & Çalan Medya", "Tek tıkla müziği %0'a indirir ve Ayarlar'da tanımlanan acil durum sesini/metnini durdurulana kadar döngüde çalar. Altında Windows medya oynatıcısından (Spotify vb.) okunan güncel şarkı adı görünür."),
                new("🏃", "HIIT / Antrenman Zamanlayıcı", "Çalışma (sn), Dinlenme (sn) ve Tur sayılarını +/- butonları veya fare tekerleği ile ayarlayıp grup antrenmanları için otomatik gong/bip döngüsü başlatabilirsiniz."),
                new("📊", "VU Metre & Müzik Kesintisi Uyarısı", "Anons ve arka plan müzik seviyelerini canlı izler. Çalışma saatleri içinde müzik uzun süre kesilirse uyarı bandı gösterir ve Telegram/Discord bildirimi gönderir.")
            }),
        new HelpPageContent(
            NavPage.Announcements,
            "📢 Anons Kuralları",
            "Anons Kuralları — Zamanlama, Ses Kaydı & Grup Dersleri",
            "Otomatik anons kurallarını oluşturabileceğiniz, mikrofondan ses kaydedebileceğiniz ve grup dersi hatırlatıcılarını yönetebileceğiniz sayfadır.",
            new HelpItem[]
            {
                new("➕", "Kural Türleri & Zamanlama", "Aralıklı (ör. her 30 dakikada bir, saate hizalı), Belirli Saatler (ör. 10:00, 14:00) veya Tek Seferlik kurallar oluşturabilirsiniz. Aktif saat aralığı, kampanya tarih aralığı, gün seçimi ve sapma (jitter) tanımlanabilir."),
                new("🌐", "Çift Dilli Anons (TR + EN) & Jingle", "Kural düzenleyicide ana sesin ardından otomatik İngilizce TTS veya ikinci bir ses dosyası çalabilir, başa/sona dahili Jingle (Gong, Chime vb.) ekleyebilirsiniz."),
                new("🎙️", "Uygulama İçi Ses Kayıt Stüdyosu", "Üst çubuktaki 'Ses Kaydet' butonuyla mikrofondan doğrudan .wav kaydı alabilirsiniz. Kaydı durdurduğunuzda yeni kural olarak eklenir (düzenleyici açıksa o kurala eklenir)."),
                new("🏋️", "Grup Dersleri & Stüdyo Hatırlatıcıları (.ics)", "Spinning, Pilates gibi dersleri saat ve 'kaç dakika önce' bilgisiyle ekleyebilir veya .ics takvim dosyasından toplu içe aktarabilirsiniz. '▶ Test' butonuyla hemen deneyebilirsiniz."),
                new("📅", "Haftalık Program & Kapanış Geri Sayımı", "'Haftalık Program' 7 günlük tüm kuralları özetler. 'Kapanış Geri Sayımı Oluştur' kapanışa 30, 15 ve 5 dakika kala otomatik kurallar üretir. Eksik ses dosyaları üstte uyarı olarak listelenir.")
            }),
        new HelpPageContent(
            NavPage.AudioSettings,
            "🎚️ Ses Ayarları",
            "Ses Ayarları — Kısma (Ducking), Efektler & Çoklu Bölge",
            "Arka plan müziğinin nasıl kısılacağını, ses efektlerini, çoklu ses çıkış bölgelerini ve saat bazlı ses eğrilerini yapılandırabilirsiniz.",
            new HelpItem[]
            {
                new("🔉", "Akıllı Ses Kısma (Ducking) & SMTC", "Uygulama Bazlı (Spotify, Chrome vb. tek tek kısılır) veya Ana Ses modunu seçin. 'Kısmak Yerine Medyayı Duraklat (SMTC)' açılırsa anons sırasında medya duraklatılıp bitince devam ettirilir."),
                new("✨", "Ses Efektleri, Konuşma Netleştirme & Normalizasyon", "Yankı (Echo), Salon (Reverb), Megafon ve Radyo efektlerini uygulayabilir; 85 Hz yüksek geçiren filtre + kompresör ile konuşmayı netleştirebilir ve RMS/LUFS normalizasyonu ile tüm dosyaların ses yüksekliğini eşitleyebilirsiniz."),
                new("🔊", "Çoklu Bölge (Multi-Zone) & TTS Fon Müziği", "Ana çıkış cihazına ek olarak birden fazla ses kartı/bölge seçerek anonsları aynı anda farklı alanlara verebilirsiniz. İsterseniz TTS okunurken arkada kısık bir fon müziği (Ambient Bed) çalabilirsiniz."),
                new("📈", "Saat Bazlı Ses Eğrisi (Yoğun Saatler)", "Örneğin 17:00–21:00 arası yoğun saatlerde anons sesini %95'e, müzik kısma oranını %10'a çekerek kalabalık saatlerde anonsların daha net duyulmasını sağlayabilirsiniz."),
                new("🎛️", "Aktif Ses Oturumları & Hariç Tutma", "Bilgisayarda o an ses çıkaran uygulamaları görüp 'Hariç Tut' anahtarıyla (veya Beyaz Liste moduyla) kısılmasını istemediğiniz programları belirleyebilirsiniz.")
            }),
        new HelpPageContent(
            NavPage.History,
            "📋 Geçmiş",
            "Geçmiş & Analitik — Kayıtlar ve İstatistikler",
            "Çalınan, atlanan veya hata veren tüm anonsların saatlik dağılımını ve özet istatistiklerini inceleyebilirsiniz.",
            new HelpItem[]
            {
                new("📊", "Analitik Özeti", "Üst panelde toplam çalınan, atlanan, hatalı anons sayıları ile toplam anons süresi (dakika) anlık olarak hesaplanır."),
                new("🔍", "Arama & Durum Filtresi", "Kural adı veya dosya adına göre arama yapabilir; Çalındı, Atlandı veya Hata durumlarına göre filtreleyebilirsiniz."),
                new("📤", "CSV Dışa Aktarma & Temizleme", "Filtrelenen kayıtları Excel uyumlu CSV dosyası olarak dışa aktarabilir, tekil satırları veya tüm geçmişi temizleyebilirsiniz.")
            }),
        new HelpPageContent(
            NavPage.Settings,
            "⚙️ Genel Ayarlar",
            "Genel Ayarlar — Profiller, Web Panel, Bildirimler & Senkronizasyon",
            "Profilleri, çalışma saatlerini, mobil web kontrolünü, Telegram/Discord bildirimlerini, şube senkronizasyonunu ve yedeklemeyi yönetin.",
            new HelpItem[]
            {
                new("🕒", "Profiller & Otomatik Geçiş", "Hafta içi / Hafta sonu gibi farklı profiller oluşturup gün ve saate göre otomatik profil geçişi tanımlayabilirsiniz."),
                new("📆", "Çalışma Saatleri & .ics Tatil İçe Aktarma", "Salon açılış/kapanış saatlerini ve tatil günlerini belirleyin. Tatil günlerini tek tek ekleyebilir veya .ics takvim dosyasından toplu içe aktarabilirsiniz."),
                new("📱", "Yerel Ağ Web Paneli (QR Kod) & Webhook API", "Aynı Wi-Fi'daki telefondan QR kod okutarak kuralları tetikleyebilir, acil durum/HIIT başlatabilir ve TTS gönderebilirsiniz. Dış yazılımlar (CRM/Turnike) X-Api-Token ile /api/webhook/tts ve /api/webhook/play uçlarını çağırabilir."),
                new("🔔", "Telegram / Discord Bildirimleri & Şube Senkronizasyonu", "Müzik kesintisi veya acil durumlarda Telegram/Discord bildirimi alabilir; çoklu şubelerde ortak klasör veya HTTP JSON manifest üzerinden kuralları senkronize edebilirsiniz."),
                new("🔒", "Kiosk Modu, Yedekleme & Güncelleme", "4–6 haneli PIN ile ayarları kilitleyip Kiosk modunu açabilirsiniz. Tüm ayar ve sesleri .gymann yedeği olarak alıp geri yükleyebilir, GitHub Releases üzerinden yeni sürüm kontrolü yapabilirsiniz.")
            })
    };

    private static readonly IReadOnlyList<HelpPageContent> EnglishPages = new[]
    {
        new HelpPageContent(
            NavPage.Dashboard,
            "🏠 Dashboard",
            "Dashboard — Live Status & Quick Controls",
            "Monitor live announcement playback, trigger instant microphone or TTS calls, and control Emergency Panic & HIIT Workout timers.",
            new HelpItem[]
            {
                new("⏱️", "Status & Countdown", "Displays scheduler state, next announcement, and remaining time. Pause scheduled rules for 15 minutes, 1 hour, or until end of day."),
                new("🎙️", "Live Microphone (Push-to-Talk)", "Click the button or press Ctrl+Shift+M to smoothly duck background music and speak live through the microphone."),
                new("🗣️", "Quick TTS & Dynamic Variables", "Type any message and click Speak Now. Supports dynamic placeholders: {time}, {date}, {day}, {closing_in}, and {gym_name}. Save frequent announcements as one-click templates."),
                new("🚨", "Emergency Panic & Now Playing Media", "Instantly mutes background audio to 0% and loops the emergency audio/TTS until stopped. Displays the current track from Windows SMTC (Spotify, browser, etc.)."),
                new("🏃", "HIIT / Interval Workout Timer", "Adjust Work (sec), Rest (sec), and Rounds using +/- buttons or mouse wheel, then start automated gong/beep cues for group training."),
                new("📊", "VU Meters & Silence Watchdog", "Monitors announcement and background music peaks in real time. Alerts staff and sends Telegram/Discord notifications if music stops during operating hours.")
            }),
        new HelpPageContent(
            NavPage.Announcements,
            "📢 Announcements",
            "Announcements — Scheduling, Voice Recorder & Group Classes",
            "Create automated announcement rules, record voice clips directly in-app, and manage group class reminders.",
            new HelpItem[]
            {
                new("➕", "Schedule Types & Filters", "Supports Interval (clock-aligned, from start, or from last play), Specific Times, and One-Time rules with active time windows, campaign dates, day-of-week pills, and jitter."),
                new("🌐", "Bilingual Announcements & Jingles", "Play a secondary audio file or auto-generated English TTS right after the main audio, and attach built-in Chime/Gong jingles."),
                new("🎙️", "In-App Voice Recording Studio", "Click 'Record Audio' in the top bar to record a .wav directly from your microphone and attach it to the active rule or create a new rule automatically."),
                new("🏋️", "Group Classes & Studio Reminders (.ics)", "Add classes with start time and reminder lead time, or import from an .ics calendar file. Use '▶ Test' to trigger a reminder immediately."),
                new("📅", "Weekly Schedule & Closing Countdown", "View all active rules across 7 days, auto-generate 30/15/5-minute pre-closing rules, and inspect the Audio Health Check banner for missing files.")
            }),
        new HelpPageContent(
            NavPage.AudioSettings,
            "🎚️ Audio Settings",
            "Audio Settings — Ducking, Effects & Multi-Zone Output",
            "Configure how background music is ducked or paused, DSP voice effects, multi-zone speakers, and peak-hour volume curves.",
            new HelpItem[]
            {
                new("🔉", "Smart Ducking & SMTC Media Pause", "Choose Per-Application or Master Volume ducking. Enable 'Pause Media Instead of Duck (SMTC)' to pause Spotify/Windows media during announcements and resume afterward."),
                new("✨", "Effects, Voice Clarity & Normalization", "Apply Echo, Reverb, Megaphone, or Radio DSP effects, enable 85 Hz high-pass + compressor Voice Clarity, and normalize loudness across all audio files."),
                new("🔊", "Multi-Zone Output & TTS Ambient Bed", "Select secondary output devices to broadcast simultaneously to multiple gym zones, and optionally mix a subtle ambient music bed under TTS."),
                new("📈", "Time-of-Day Volume Curve", "Define peak-hour windows (e.g. 17:00–21:00) to automatically boost announcement volume and lower ducking levels during busy hours."),
                new("🎛️", "Active Audio Sessions", "Inspect running audio apps and exclude specific processes (or switch to Whitelist mode) so they are never ducked.")
            }),
        new HelpPageContent(
            NavPage.History,
            "📋 History",
            "History & Analytics — Playback Logs & Statistics",
            "Review played, skipped, and failed announcements alongside summary analytics.",
            new HelpItem[]
            {
                new("📊", "Analytics Summary", "Shows total played, skipped, and error counts plus total announcement duration in minutes."),
                new("🔍", "Search & Status Filter", "Filter history entries by rule/file name or status (Played, Skipped, Error)."),
                new("📤", "CSV Export & Cleanup", "Export filtered logs to CSV, delete individual rows, or clear all history.")
            }),
        new HelpPageContent(
            NavPage.Settings,
            "⚙️ Settings",
            "Settings — Profiles, Web Panel, Notifications & Sync",
            "Manage profiles, operating hours, mobile remote control, external alerts, multi-branch sync, and backups.",
            new HelpItem[]
            {
                new("🕒", "Profiles & Auto-Switch", "Create separate profiles (e.g. Weekday / Weekend) and schedule automatic day/time switching."),
                new("📆", "Operating Hours & .ics Holiday Import", "Set open/close times and import holiday dates manually or from an .ics calendar file."),
                new("📱", "LAN Web Panel (QR) & Webhook API", "Scan the QR code from any phone on the same Wi-Fi to trigger rules, Emergency Panic, HIIT timer, or TTS. External CRM/turnstile systems can call /api/webhook/tts and /api/webhook/play using X-Api-Token."),
                new("🔔", "Telegram / Discord Alerts & Branch Sync", "Send instant alerts on silence watchdog or emergency triggers, and sync rules/schedules across branches via a shared folder or HTTP JSON manifest."),
                new("🔒", "Kiosk Mode, Backup & Auto-Updater", "Lock settings with a PIN and enable Kiosk mode, export/import full .gymann backups, and check GitHub Releases for updates.")
            })
    };
}
