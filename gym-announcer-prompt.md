# Prompt: Spor Salonu Periyodik Anons Uygulaması (GymAnnouncer)

Sen kıdemli bir Windows masaüstü uygulama geliştiricisisin. Aşağıdaki gereksinimlere göre **eksiksiz, derlenebilir ve çalışır** bir uygulama geliştir. Kod yazmadan önce kısa bir mimari özet sun, sonra tüm projeyi dosya dosya üret.

---

## 1. Amaç

Spor salonlarında gün boyu müzik çalar. Bu uygulama arka planda çalışarak, kullanıcının tanımladığı **anons ses dosyalarını (mp3/wav/m4a/ogg)** belirlenen zamanlarda otomatik çalar.

Her anonsta akış şu şekildedir:

1. Anons zamanı gelir.
2. Çalmakta olan diğer ses kaynaklarının (Spotify, tarayıcı, VLC, vb.) sesi **yumuşak geçişle (fade-out) kısılır**.
3. Anons çalınır.
4. Anons biter, diğer ses kaynaklarının sesi **yumuşak geçişle (fade-in) eski seviyesine** döndürülür.

Uygulama salonda günlerce kapatılmadan çalışacağı için **kararlılık en önemli önceliktir.**

---

## 2. Teknoloji ve Platform

- Hedef platform: **Windows 10/11**.
- Dil/Framework: **C# / .NET 8**, arayüz için **WPF** (MVVM mimarisi, `CommunityToolkit.Mvvm`).
- Ses: **NAudio** (çalma için `WasapiOut`, ses oturumu kontrolü için `AudioSessionManager2` / `ISimpleAudioVolume`, cihaz listesi için `MMDeviceEnumerator`).
- Ayarlar: JSON dosyası (`%AppData%\GymAnnouncer\settings.json`), şema sürüm numarası ile.
- Log: `Serilog` (dosyaya, günlük döngülü, 14 gün saklama).
- Zamanlama: kendi yazdığın hafif bir scheduler (Quartz gibi ağır kütüphane kullanma). Sistem saati değişikliklerine ve uyku/uyanma durumuna dayanıklı olsun.
- Tek örnek (single instance) çalışsın; ikinci açılışta mevcut pencereyi öne getirsin.
- Dağıtım: Self-contained single-file publish + isteğe bağlı Inno Setup betiği.

> Eğer bu seçimlerden daha uygun bir alternatif görüyorsan gerekçesiyle belirt, ancak "Windows'ta diğer uygulamaların sesini kısabilme" şartı korunmalı.

---

## 3. Ses Kısma (Ducking) Mantığı

Bu, uygulamanın çekirdek özelliğidir. İki mod sun:

### 3.1 Uygulama bazlı kısma (varsayılan, önerilen)
- Windows ses oturumlarını (audio sessions) listele ve **anons uygulamasının kendi oturumu hariç** diğer tüm oturumların sesini kıs.
- Her oturumun **kısmadan önceki ses seviyesini kaydet**, anons sonunda tam olarak o seviyeye geri getir.
- Anons sırasında yeni açılan ses oturumları da (örn. yeni şarkı başlayınca oluşan oturum) algılanıp kısılsın.
- **Hariç tutma listesi**: Kullanıcı belirli uygulamaları (process adı ile) kısmadan muaf tutabilsin.
- **Sadece şunları kıs** (beyaz liste) seçeneği de olsun.

### 3.2 Ana ses (master volume) modu
- Seçili çıkış cihazının master ses seviyesini kıs/geri getir. (Anons için ayrı bir cihaz seçilmişse bu mod devre dışı bırakılabilsin.)

### 3.3 Ortak ayarlar
- **Kısma seviyesi**: yüzde olarak (örn. %20'ye düşür) ya da "mevcut seviyenin yüzde X'i" (oransal) seçeneği.
- **Fade-out süresi** ve **fade-in süresi** (ms, ayrı ayrı).
- **Anons öncesi bekleme** (kısma bittikten sonra anons başlamadan önce, ms).
- **Anons sonrası bekleme** (anons bittikten sonra sesi yükseltmeden önce, ms).
- Fade eğrisi: Lineer / Ease-in-out.
- Anons ses seviyesi (0–100) ve isteğe bağlı **normalizasyon** (anonslar arası ses farkını azaltmak için).

### 3.4 Güvenlik kuralları (zorunlu)
- Uygulama **beklenmedik şekilde kapansa, çökse, kullanıcı çıkış yapsa bile** kısılmış seslerin eski seviyesine döndürülmesi garanti edilmeli (`try/finally`, `AppDomain.ProcessExit`, `UnhandledException` yakalayıcıları ve kısma öncesi seviyelerin diske yazılıp açılışta kurtarma kontrolü).
- Kısma sırasında kullanıcı bir uygulamanın sesini elle değiştirirse bu durum algılanıp geri yükleme sırasında üzerine yazılmasın (isteğe bağlı davranış ayarı).
- Anons dosyası bulunamaz/bozuksa: ses kısılmasın, hata loglansın, kullanıcıya bildirim gösterilsin, sonraki zamanlamaya geçilsin.
- Çıkış cihazı değişirse (kulaklık takıldı/çıkarıldı, HDMI kesildi) uygulama çökmesin; varsayılan cihaza geçsin ya da bir sonraki denemede yeniden bağlansın.

---

## 4. Zamanlama Özellikleri

Birden fazla **anons kuralı (zamanlama)** tanımlanabilsin. Her kuralın bağımsız ayarları olsun:

| Ayar | Açıklama |
|---|---|
| Ad | Kural adı (örn. "Su içmeyi hatırlat") |
| Aktif/Pasif | Tek tıkla aç/kapat |
| Ses dosyası(ları) | Tek dosya, birden çok dosya veya klasör |
| Seçim modu | Sırayla / Rastgele / Karışık ama tekrarsız (shuffle-bag) |
| Zamanlama tipi | Aralıklı, Belirli saatler, Tek seferlik |
| Aralık | Her **X dakika/saat** (örn. her 30 dk) |
| Aralık referansı | Uygulama başlangıcından itibaren / Tam saatlere hizala (:00, :30 gibi) / Son anonstan itibaren |
| Rastgele sapma (jitter) | ± X dakika (anonslar tam aynı dakikada hep çalmasın) |
| Belirli saatler | "10:15, 12:00, 18:30" gibi liste |
| Gün seçimi | Pazartesi–Pazar seçimi |
| Aktif zaman aralığı | Örn. 09:00–22:00 arasında çal, dışında çalma |
| Tarih aralığı | Başlangıç/bitiş tarihi (kampanya duyuruları için) |
| Tekrar sayısı | Anonsun art arda kaç kez çalınacağı + tekrarlar arası bekleme |
| Öncelik | Aynı anda iki anons gelirse hangisi önce çalsın |
| Kural bazlı ses seviyesi | Genel ayarı geçersiz kılabilsin |
| Kural bazlı ducking seviyesi | Genel ayarı geçersiz kılabilsin |
| Anons öncesi/sonrası jingle | İsteğe bağlı kısa "ding-dong" sesi |

### Genel zamanlama davranışları
- **Çalışma saatleri (salon açık/kapalı)**: Global olarak "salon saatleri dışında hiçbir anons çalma" ayarı.
- **Kuyruk yönetimi**: Aynı anda birden fazla anons tetiklenirse kuyruğa alınsın, art arda çalınsın; ducking bu sırada kesintisiz tek blok olarak uygulansın (anonslar arasında müzik yükselip tekrar düşmesin; aralarındaki bekleme eşik değerin altındaysa sesi düşük tut).
- **Kaçırılan anons politikası**: Bilgisayar uykudan çıktığında ya da uygulama geç başladığında kaçırılan anonslar için seçenek: "Atla" / "Hemen çal".
- **Müzik çalmıyorsa**: Aktif bir ses oturumu yoksa gereksiz fade yapmadan anonsu doğrudan çal (ayar olarak kapatılabilir).
- **Sessiz mod / Duraklat**: Tüm anonsları belirli süre (15 dk, 1 saat, gün sonuna kadar) duraklatma.
- **Şimdi çal**: Herhangi bir kuralı elle anında tetikleme butonu.
- **Sonraki anons**: Ana ekranda bir sonraki anonsa kalan süre canlı geri sayım ile gösterilsin.
- Sistem saati değişimi, gün değişimi, yaz/kış saati geçişi doğru ele alınmalı.

---

## 5. Diğer Özellikler

- **Çıkış cihazı seçimi**: Anonsların hangi ses kartı/cihazdan çalınacağı seçilebilsin (müzik bir cihazdan, anons başka bir cihazdan çalıyor olabilir). Cihaz seçilmezse Windows varsayılanı.
- **Ses dosyası kütüphanesi**: Dosyaları uygulamaya ekleme (sürükle-bırak), önizleme (dinle), süre gösterimi, yeniden adlandırma, silme. Dosyalar kullanıcı klasörüne kopyalanabilsin ya da yerinde referanslansın (seçenek).
- **Dalga formu önizleme** (isteğe bağlı, hoş bir ek).
- **Başlangıçta otomatik aç**: Windows ile birlikte, simge durumunda (tray) başlasın.
- **Sistem tepsisi (system tray)**: Kapatınca tepsiye küçülsün; sağ tık menüsü: Aç, Duraklat/Devam, Şimdi çal, Çıkış.
- **Profiller**: Farklı ayar setleri (örn. "Hafta içi", "Hafta sonu", "Ramazan saatleri", "Kampanya") arasında tek tıkla geçiş; hatta profillere takvimle otomatik geçiş.
- **Yedekleme/geri yükleme**: Tüm ayarları ve (isteğe bağlı) ses dosyalarını tek bir `.gymann` (zip) dosyasına dışa/içe aktarma. Böylece başka bilgisayara kolayca taşınabilir.
- **Geçmiş / Log ekranı**: Ne zaman hangi anons çalındı, atlandı, hata aldı. Filtrelenebilir, CSV'ye aktarılabilir.
- **Bildirimler**: Hata durumlarında Windows toast bildirimi (dosya bulunamadı, cihaz yok vb.).
- **PIN koruması**: Ayarlara girişi 4–6 haneli PIN ile kilitleme (personel yanlışlıkla ayarları değiştirmesin). Ana ekranda sadece duraklat/şimdi çal gibi güvenli işlemler PIN'siz kalabilir.
- **Kiosk benzeri mod**: Pencere kilitli, sadece durum gösteren sade bir ekran.
- **Dil**: Arayüz **Türkçe (varsayılan)** ve **İngilizce**; metinler `.resx` ile yerelleştirilmiş olsun, hardcoded string kullanılmasın.
- **Tema**: Açık / Koyu / Sistemi takip et.
- **Uzaktan kontrol (isteğe bağlı, ikinci faz)**: Yerel ağda basit bir web arayüzü/REST uç noktası ile telefondan duraklat/şimdi çal.

---

## 6. Arayüz (UI/UX) Gereksinimleri

Arayüz **modern, sade ve iOS (iPadOS/macOS Settings) uygulamalarına benzer** olmalı. Hedef: teknik bilgisi olmayan salon personeli bile rahatça kullanabilmeli.

### Görsel dil
- **Yuvarlatılmış köşeler** (kartlar için 12–16 px radius), yumuşak gölgeler, bol boşluk.
- **iOS "inset grouped list"** düzeni: gruplanmış ayar kartları, satır sonunda `›` işareti, ince ayırıcı çizgiler.
- **iOS tarzı toggle (switch)** kontrolleri (yeşil açık, gri kapalı, animasyonlu); varsayılan WPF CheckBox kullanma, özel `ControlTemplate` yaz.
- **iOS tarzı slider'lar**, segmented control (örn. "Aralıklı | Belirli saat | Tek sefer"), büyük ve yuvarlak butonlar.
- **Bölümlü kenar çubuğu** (sidebar) ya da alt sekme çubuğu: *Ana Sayfa, Anonslar, Ses Ayarları, Geçmiş, Ayarlar*.
- **Büyük başlıklar (Large Title)** — sayfa başlığı büyük, kaydırınca küçülen yapı.
- Yazı tipi: **Segoe UI Variable** (ya da yüklenebiliyorsa Inter). Net tipografi hiyerarşisi.
- **Yarı saydam/akrilik (Mica/Acrylic) arka plan** ile Windows 11'de modern görünüm (destek yoksa düz renge dön).
- Renk paleti: iOS sistem renkleri (Mavi `#007AFF`, Yeşil `#34C759`, Kırmızı `#FF3B30`, Turuncu `#FF9500`); açık temada `#F2F2F7` zemin, koyu temada `#000000` / `#1C1C1E` kartlar.
- **Akıcı animasyonlar**: sayfa geçişleri (slide), toggle, kart açılışı, fade'ler; 150–300 ms, ease-out. Animasyonlar "Azaltılmış hareket" ayarında kapatılabilsin.
- **Alt sayfa (bottom sheet) / modal sheet** ile yeni anons kuralı ekleme/düzenleme.
- Listelerde **sola kaydırarak sil/düzenle** (swipe actions) ve sürükle-bırak ile sıralama.
- Boş durumlar (empty state) için ikonlu, açıklayıcı ekranlar.
- İkonlar: SF Symbols tarzı ince çizgili ikon seti (örn. Segoe Fluent Icons ya da Lucide/Phosphor SVG).

### Ana Sayfa (Dashboard)
- Üstte büyük durum kartı: **"Çalışıyor / Duraklatıldı"** + büyük yuvarlak aç/kapat düğmesi.
- **Bir sonraki anons**: adı + geri sayım (örn. "12 dk 40 sn sonra").
- **Şu an**: Anons çalıyorsa animasyonlu ses dalgası + ilerleme çubuğu + "Müzik %20'ye kısıldı" bilgisi.
- Hızlı eylemler: *Şimdi çal, 15 dk duraklat, 1 saat duraklat, Bugünü kapat*.
- Bugünün zaman çizelgesi: yatay timeline üzerinde geçmiş/gelecek anonslar.
- Canlı ses seviyesi göstergesi (VU meter) — anons ve diğer kaynaklar için ayrı.

### Anonslar sayfası
- Kart bazlı kural listesi: ad, ses dosyası adı, zamanlama özeti ("Her 30 dk • 09:00–22:00 • Hafta içi"), aç/kapat switch'i.
- "+" ile yeni kural ekleme (bottom sheet). Sheet içinde adım adım ya da gruplanmış form.
- Zamanlama özeti **insan okunur Türkçe cümle** olarak gösterilsin ve düzenlerken canlı güncellensin.

### Ses Ayarları sayfası
- Kısma seviyesi slider'ı, fade süreleri, mod seçimi (segmented control).
- **"Test et" butonu**: Mevcut ayarlarla örnek bir anons çalarak ducking'i canlı denetleme.
- Algılanan aktif ses oturumları listesi (uygulama ikonu + adı + anlık ses seviyesi) ve her biri için "Hariç tut" switch'i.

### Erişilebilirlik
- Klavye ile tam gezinme, odak göstergeleri, ekran okuyucu için `AutomationProperties`.
- Yüksek DPI ve ölçekleme desteği (100–200%).
- Minimum pencere boyutu, duyarlı (responsive) yerleşim.

---

## 7. Mimari ve Kod Kalitesi

- **Katmanlar**: `Core` (domain, scheduler, ducking motoru), `Infrastructure` (NAudio, ayar deposu, log), `App` (WPF, ViewModel'ler, View'lar). Bağımlılık enjeksiyonu (`Microsoft.Extensions.DependencyInjection` / Generic Host).
- Ducking motoru ve scheduler **arayüzden bağımsız, birim test edilebilir** olsun; ses ve saat soyutlamaları (`IAudioSessionService`, `IClock`) arkasında çalışsın.
- Tüm uzun işlemler asenkron; UI thread asla bloklanmasın.
- Ses işlemleri hata toleranslı: her COM çağrısı güvenli sarmalanmış, oturum ölünce (process kapanınca) istisna fırlatmadan yoksayılsın.
- Bellek sızıntısı olmamalı (COM nesneleri, `MMDevice`, `WasapiOut` düzgün `Dispose`). Uygulama 7/24 çalışabilmeli.
- Birim testler (xUnit): zamanlama hesaplamaları (aralık, jitter, gün/saat filtreleri, yaz saati), ducking durum makinesi (kısma→çalma→geri yükleme, hata senaryoları, kuyruk).
- Anlaşılır isimlendirme, gerektiği yerde Türkçe XML yorumları değil **kısa ve net İngilizce kod yorumları**; kullanıcıya görünen tüm metinler Türkçe/İngilizce kaynak dosyasında.

### Ducking durum makinesi (referans)
`Idle → PreDelay → FadingOut → Ducked → PlayingAnnouncement → PostDelay → FadingIn → Idle`
Her durumda iptal (cancel), hata ve uygulama kapanışı için **geri yükleme garantisi** bulunmalı.

---

## 8. Teslimat

1. Kısa mimari özet ve klasör yapısı.
2. Tüm kaynak kod (csproj, App.xaml, stiller/temalar, ControlTemplate'ler, ViewModel'ler, servisler).
3. `settings.json` örnek şeması.
4. Birim test projesi.
5. Derleme ve yayınlama (publish) komutları.
6. Kısa kullanım kılavuzu (Türkçe, README.md).
7. Bilinen sınırlamalar ve ikinci faz önerileri.

---

## 9. Kabul Kriterleri

- [ ] Müzik çalarken anons zamanı geldiğinde müzik yumuşakça kısılıyor, anons çalıyor, bitince müzik aynı seviyesine dönüyor.
- [ ] Her 1 dakikalık aralıkla 8 saat test edildiğinde bellek ve CPU kullanımı sabit kalıyor.
- [ ] Anons sırasında uygulama zorla kapatılsa bile bir sonraki açılışta ses seviyeleri kurtarılıyor.
- [ ] Çıkış cihazı çıkarılıp takıldığında uygulama çökmüyor.
- [ ] Bilgisayar uykuya alınıp uyandırıldığında zamanlama doğru devam ediyor.
- [ ] Tüm özellikler arayüzden yapılandırılabiliyor; kod değiştirmeye gerek yok.
- [ ] Arayüz iOS ayarlar uygulamasındaki gruplanmış liste, toggle ve bottom-sheet hissini veriyor; açık/koyu tema sorunsuz.
- [ ] Teknik bilgisi olmayan biri, kılavuza bakmadan ilk anonsunu 2 dakikada ekleyebiliyor.
