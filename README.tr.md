# PC Asistan 4.14

[English](README.md) · **Türkçe**

Windows için bilgisayar bakım ve analiz programı (.NET 10, WPF, koyu tema). Arayüz Türkçe ve İngilizce; dil Otomasyon ve Ayarlar > Dil bölümünden değiştirilir (varsayılan: Windows dili).

<p align="center"><a href="https://github.com/Unv3r/PC-Asistan/releases/latest"><img src="https://img.shields.io/github/v/release/Unv3r/PC-Asistan?label=%C4%B0ndir&style=for-the-badge&logo=windows&color=2f81f7" alt="İndir"></a></p>

![PC Asistan](docs/screenshot.png)

## İndirme

[Son sürüm](https://github.com/Unv3r/PC-Asistan/releases/latest) sayfasından birini seç:

| Dosya | Ne yapar |
|---|---|
| **PCAsistan-…-Setup.exe** (önerilen) | Kullanıcı hesabına kurar (yönetici izni gerekmez): Başlat menüsü kısayolu, isteğe bağlı masaüstü kısayolu ve *Ayarlar > Uygulamalar*'dan kaldırma. Güncellemek için yeni Setup'ı çalıştırman yeterli. |
| **PCAsistan-…-win-x64.exe** | Taşınabilir: kurulum yok, çift tıklayıp kullanırsın. İstediğin bir klasörde tut. |

İkisi de aynı, kendi içinde tam programdır; .NET kurmak gerekmez.

Dosyalar dijital imzalı olmadığı için ilk açılışta Windows SmartScreen *“Windows bilgisayarınızı korudu”* diyebilir. **Ek bilgi > Yine de çalıştır**'a tıkla.

Ayarlar ve geçmiş `%LocalAppData%\PCAsistan` içinde tutulur. Kaldırırken bunların da silinip silinmeyeceği sorulur; taşınabilir sürümde exe'yi ve bu klasörü silmen yeterli.

## Kaynaktan çalıştırma

- Gereksinim: Windows 10/11 x64 ve [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
- Kaynaktan çalıştırma: `dotnet run -c Release`
- Yeniden derleme: `dotnet publish -c Release -o Uygulama -p:PublishSingleFile=true --self-contained false`
  (Program açıksa önce tepsi simgesinden **Çıkış** ile kapat.)

## Kullanım

Program normal kullanıcı olarak açılır. Yönetici izni gerektiren işler için sol alttaki **Yönetici olarak aç** düğmesini kullan:
sistem klasörlerinin temizliği, disk sıcaklığı/aşınması, program başına ağ trafiği, hizmet ve görev değişiklikleri, sanal disk küçültme,
Lenovo fan modu ve sensörleri, oyunlarda FPS, geri yükleme noktaları, ayrıntılı açılış analizi.

Pencereyi kapatınca program sistem tepsisinde çalışmaya devam eder (Otomasyon ve Ayarlar'dan değiştirilebilir).
Tamamen kapatmak için tepsi simgesine sağ tıklayıp **Çıkış**'ı seç.

## Bölümler

Sayfalar sol menüde gruplanmıştır (Temizlik, Depolama, Hız ve Açılış, Uygulamalar, Donanım ve Pil, Güvenlik ve Gizlilik, Ağ, Sistem Onarımı, Kişiselleştirme, Geliştirici); bir gruba tıklayınca sayfaları altında açılır. Menünün üstündeki arama kutusu (Ctrl+F) sayfaları ve tek tek ayarları bulur.

| Bölüm | Ne yapar |
|---|---|
| Haftalık Sağlık | **Haftalık sağlık raporu**: hız, depolama, donanım, güvenlik, kararlılık ve internet için 100 üzerinden puan, geçen haftayla karşılaştırma ve öncelikli yapılacaklar; her pazartesi özet bildirimi |
| Genel Bakış | **Tek tıkla bakım** (gereksiz dosyalar, kırık kısayol ve kayıtlar, kırık varsayılan uygulamalar ve PATH'teki silinmiş klasörler tek listede, yapmadan önce gösterilir; riskli işler yalnızca önerilir); canlı CPU / RAM / ağ, sürücü doluluğu ve değişimi, disk sağlığı, donanım bilgileri, öneriler |
| Donanım Sağlığı | Genel durum puanı; disklerin kalan ömrü, sıcaklığı, çalışma saati ve hataları (SMART); pil kapasitesi; sorunlu aygıtlar ve tek tıkla yeniden başlatma; son 30 günün mavi ekran, disk, donanım (WHEA) hataları ve beklenmedik kapanmaları; 7 günlük sıcaklık özeti; Windows Bellek Tanılama ve son sonucu |
| Sıcaklık ve Donanım | İşlemci yükü ve saat hızı, iş parçacığı başına yük, sistem (ACPI) ve ekran kartı sıcaklığı, 2 dakikalık grafikler, disk sıcaklığı; Lenovo cihazlarda gerçek işlemci sıcaklığı ve fan hızları |
| Pil | Pil sağlığı, kapasite kaybı, şarj döngüsü, sağlık geçmişi, son 7 günün şarj grafiği; **şarj sınırı** (Lenovo pil koruma modu) ve **güç modu** (Sessiz / Dengeli / Performans); **yolculuk şarjı** (bir kez %100, fişten çekince koruma modu kendiliğinden geri açılır) |
| Güç ve Uyku | Pili en çok tüketen uygulamalar, harici ekran kartını uyanık tutan programlar, uykuda saatlik pil kaybı, uyanma geçmişi ve bilgisayarı uyandırabilen aygıtlar |
| Güvenlik ve Sürücüler | Güvenlik puanı; virüs koruması, güvenlik duvarı, Windows Update, BitLocker, UAC, Secure Boot özeti; geri yükleme noktaları (büyük değişikliklerden önce otomatik); kurulu sürücüler ve Windows Update sürücü güncellemeleri |
| Neden Yavaş? | Canlı işlemci / bellek / disk / sıcaklık göstergeleri; birkaç saniyelik ölçümle yavaşlığın sebebini bulur (işlemciyi ya da belleği tüketen program, disk, ısınma ve hız kesme, güç modu, pil tasarrufu, başlangıç programları, uzun süredir yeniden başlatılmama, klasik disk) ve tek tıkla düzeltir; son 24 saatte zorlandığı anlar; Windows Gezgini'ni yeniden başlatma |
| Performans Geçmişi | Arka planda 15 saniyede bir işlemci, bellek, disk ve sıcaklık kaydı: gün × saat yük ısı haritası, işlemci/bellek ve sıcaklık grafikleri, bilgisayarın zorlandığı anlar ve o an yük bindiren program, en çok yük bindiren programlar (90 gün, yalnızca bu bilgisayarda) |
| Açılış Süresi | Son açılışların süresi ve grafiği; yönetici modunda açılışı yavaşlatan program/hizmetler |
| Disk Alanı | Sürücülerin doluluğu, günlük doluluk grafiği, haftalık dolma hızı ve **ne zaman dolacağı tahmini**; sistem sürücüsünde alanın nereye gittiği (AppData, Windows, programlar, hazırda bekletme dosyası…); tek tıkla güvenli temizlik; temizlik geçmişi |
| AppData | Gizli AppData klasörünü neyin doldurduğu: her klasörün sahibi olan program, önbellek payı (tek tıkla temizlik), kaldırılmış programlardan kalan klasörler, büyükleri küçülten sayfaya bağlantı (Docker, geliştirici önbellekleri, yapay zekâ modelleri) |
| Depolama Analizi | Sürücü/klasör tarar; dosya türü dağılımı, klasör listesi veya **ağaç haritası**, en büyük dosyalar, uzantılar |
| Temizlik | Geçici dosyalar, önbellekler, hata dökümleri, Windows Update artıkları, Geri Dönüşüm Kutusu |
| Kullanılmayan Dosyalar | Uzun süredir açılmamış büyük dosyalar; geri dönüşüme gönderme veya başka diske taşıma |
| Kopya Dosyalar | İçeriği aynı dosyalar (SHA-256); her gruptan en az bir kopya korunur |
| Benzer Fotoğraflar | Birebir aynı olmayan ama çok benzeyen fotoğraflar (seri çekim, küçültülmüş/sıkıştırılmış kopyalar); en yüksek çözünürlüklü olan korunur |
| İndirilenler | Kurulmuş programların kurulum dosyaları, yarım indirmeler, iki kez indirilenler, eski kurulumlar; türlere göre klasörleme |
| Klasör Büyümesi | Taramalar arasında hangi klasörün ne kadar büyüdüğü (boştayken haftada bir otomatik tarama); **son 24 saatte en çok yazılan klasörler** (canlı) |
| Başka Sürücüye Taşı | Büyük klasörleri (İndirilenler, Android SDK, Gradle…) başka diske taşır, eski yerine bağlantı bırakır; WSL dağıtımlarını taşır; geri alınabilir |
| Yedekleme | Seçilen klasörlerin başka sürücüye günlük artımlı yedeği; değişen/silinen dosyaların eski sürümleri saklanır, istenen sürüm geri yüklenir |
| Sanal Diskler (WSL) | WSL ve Docker'ın .vhdx dosyalarını küçültür (içindeki boş alanı Windows'a geri verir) |
| Geliştirici Temizliği | Eski projelerdeki node_modules, bin/obj, build, Library… ve Gradle/npm/pip/NuGet önbellekleri, Android emülatörleri |
| Yapay Zekâ Modelleri | Ollama, Hugging Face, LM Studio, GPT4All, Jan modelleri ve dağınık model dosyaları |
| Program Etkisi | Her programın maliyeti: kapladığı yer, son 7 günde işlemci yükü, başlangıç, kullanım, çökmeler; tek tıkla öneriler (başlangıçtan çıkar, kaldır, güncelle) |
| Program Kur | **Yeni bilgisayar kurulumu**: popüler programları (tarayıcı, mesajlaşma, medya, ofis, araçlar, oyun, çalışma zamanları) işaretle, winget ile sessizce tek tek kurulsun; kurulu olanlar işaretli; eski bilgisayarın paketindeki her şeyi kur |
| Programlar | Kurulu programlar, boyut ve son kullanım; kaldırma |
| Oyunlar | Steam / Epic / GOG oyunları, boyut, son oynanma; oynama, kaldırma, başka sürücüye taşıma yardımı |
| Güncellemeler | winget ile güncellemesi olan programlar; seçilenleri ya da tümünü görünür konsolda güncelleme; **yeni bilgisayar paketi** (programları + VS Code eklentilerini yeni bilgisayarda tek tıkla kuran betik) |
| Başlangıç | Açılışta başlayan programları açma/kapama |
| Hizmetler ve Görevler | Microsoft dışı hizmetlerin başlangıç türü, başlatma/durdurma; zamanlanmış görevleri etkinleştirme/devre dışı bırakma |
| Kurulum İzleyici | Bir kurulumun diske yazdıklarını, eklediği hizmet/görev/başlangıç öğelerini ve PATH değişikliklerini kaydeder; kaldırma sonrası artıkları bulup temizler |
| Portlar | Dinlenen TCP/UDP portları ve sahibi programlar; “port kullanımda” sorununu bulup programı kapatma |
| Docker | Konteynerler, imajlar, disk kullanımı; başlat/durdur/sil ve kullanılmayanları temizleme |
| Çalışan İşlemler | Canlı CPU/bellek kullanımı, görevi sonlandırma |
| Ağ Kullanımı | Hangi programın nereye bağlı olduğu; yönetici modunda program başına indirme/gönderme hızı ve toplamı |
| İnternet ve Wi-Fi | Wi-Fi sinyali, bant ve kanal yoğunluğu, canlı gecikme/kopma grafiği, bağlantı bilgileri (yerel ve genel IP, ağ geçidi, DNS, operatör), en hızlı DNS sunucusunu bulma (yönetici modunda tek tıkla ayarlama), canlı göstergeli hız testi, Wi-Fi bandı seçimi (2,4 / 5 GHz) |
| Wi-Fi Analizi | Canlı sinyal ölçer, oda oda sinyal ölçümü, çevredeki ağların kanal haritası ve en boş kanal önerisi |
| Sorun Giderici | Bağlantıyı halka halka kontrol eder (bilgisayar → Wi-Fi → modem → operatör → internet → DNS) ve sorunun nerede olduğunu gösterir; yük altında gecikme (bufferbloat) notu; tek tıkla onarım: DNS önbelleği, IP yenileme, ARP, ağ kartını yeniden başlatma, proxy kapatma, Winsock/TCP-IP sıfırlama |
| Bağlantı Geçmişi | Arka planda 10 saniyede bir ölçüm: bağlı kalma oranı, her kopma ve muhtemel sebebi (ev ağı mı operatör mü), gün × saat kalite ısı haritası, gecikme grafiği, hız testi geçmişi, operatöre rapor |
| Ağdaki Cihazlar | Wi-Fi'ni kim kullanıyor: üretici, ad ve durumla tüm cihazlar; adlandırma, uzaktan uyandırma (Wake-on-LAN), yeni cihaz bağlanınca isteğe bağlı bildirim |
| Ekran Süresi | Hangi programın ne kadar kullanıldığı; günlük, saatlik ve 14 günlük grafikler (yalnızca bu bilgisayarda tutulur); **odak modu** (seçilen programları/siteleri belirli süre engeller) ve **mola hatırlatıcı** (20-20-20 göz kuralı dahil) |
| İnce Ayarlar | En çok yapılan kayıt defteri (regedit) değişiklikleri açıklamalı aç/kapa düğmeleri olarak (dosya uzantıları, klasik sağ tık menüsü, Başlat aramasında Bing, reklam ve öneriler, Copilot, fare ivmesi, Game DVR, hızlı başlatma…); her değişiklik .reg dosyasına yedeklenir ve İşlem Geçmişi'nden geri alınabilir |
| Kayıt Defteri Kalıntıları | Kaldırılmış programların bıraktığı anahtarları bulur (programından iz kalmamış ayar anahtarları, bozuk Uygulamalar kayıtları, bozuk program yolları); temkinlidir, her anahtar silinmeden önce .reg dosyasına yedeklenir ve İşlem Geçmişi'nden geri yüklenebilir |
| Kırık Kayıtlar | Silinmiş programları gösteren kısayollar, zamanlanmış görevler, hizmetler, güvenlik duvarı kuralları ve “Birlikte aç” kayıtları ile uzun süredir kullanılmayan ağ profilleri; hepsi yedeklenir ve geri alınabilir |
| Sağ Tık Menüsü | Programların sağ tık menüsüne eklediği öğeleri listeler; kapatıp açabilirsin (hiçbir şey silinmez) ya da bozukları kaldırabilirsin |
| PATH ve Ortam Değişkenleri | PATH'teki silinmiş ve tekrar eden klasörler, silinmiş klasörü gösteren değişkenler ve bir komutun (python, node, git…) hangi kopyasının çalıştığı |
| Sürücü Deposu | Güncellemelerden kalan eski sürücü paketleri ve bağlı olmayan aygıt kayıtları; Windows'un kendi pnputil aracıyla kaldırılır |
| Windows Onarımı | Hızlı sağlık kontrolü (bileşen deposu, disk, güncelleme hizmetleri, başarısız güncellemeler, saat) ve gereken onarımı önerir; canlı çıktıyla tek tıkla: DISM + SFC, disk denetimi, Windows Update sıfırlama, simge önbelleği, arama dizini, yazdırma kuyruğu, saat eşitleme, Store sıfırlama |
| Ses ve Kamera | **Ses gelmiyor, mikrofon duyulmuyor, kamera açılmıyor** sorun gidericisi: ses hizmetleri, varsayılan hoparlör/mikrofon (tek tıkla değiştir, örneğin HDMI monitörden), sessiz ve ses seviyesi, gizlilik izinleri, devre dışı aygıtlar, sürücüler; canlı mikrofon seviyesi testi, test sesi, kamerayı şu an kullanan uygulama |
| Ekran | **Monitör 60 Hz'de takılı, yazılar bulanık, ikinci ekran görünmüyor, ekran kararıyor ya da titriyor** sorun gidericisi: yenileme hızı ve çözünürlük monitörün desteklediğiyle karşılaştırılır (tek tıkla düzelt, görüntü gelmezse kendiliğinden geri döner), eksik ya da eski ekran kartı sürücüsü, ölçek, ClearType, HDR, yinele/genişlet, ekran kartını sıfırlama; ölü piksel ve hareket testleri |
| Yazıcılar | Yazdırma hizmeti, çevrimdışı yazıcılar, takılı kuyruk, varsayılan yapılmış sanal yazıcı, Windows'un varsayılan yazıcıyı değiştirmesi, ağda yanıt vermeyen yazıcılar; varsayılan yap, deneme sayfası, kuyruğu temizle |
| Bluetooth ve USB | Adaptör, hizmet, kapalı Bluetooth, kulaklığı ve fareyi koparan güç tasarrufu, “USB aygıtı tanınmadı” (kod 43) ve diğer aygıt hataları; eşleşmiş cihazlar, eşleşmeyi kaldırıp yeniden eşleştirme |
| Kilitli Dosyalar | **“Dosya başka bir programda açık”**: dosyayı ya da klasörü tutan programı bulur, kapatır (ya da Gezgin'i yeniden başlatır), şimdi ya da bir sonraki açılışta siler; “kullanımda” diyen USB belleği güvenle çıkarır |
| Windows Update | Durum, kurulamayan güncellemeler ve hata kodlarının anlaşılır açıklaması ile çözen sayfa; 1–5 hafta duraklatma, etkin saatler, **oturum açıkken kendiliğinden yeniden başlatmama**, sürücü güncellemelerini kapatma; güncelleme geçmişi, güncelleme kaldırma, kurulmasın diye gizleme |
| Dosya Kurtarma | Silinen dosyanın genelde hâlâ durduğu yerler (Geri Dönüşüm Kutusu, İşlem Geçmişi, önceki sürümler, bulut çöp kutuları), sonra Microsoft'un ücretsiz **Windows File Recovery** aracı komut satırı yerine basit bir formla (sürücü, dosya türü ya da adı, hedef, normal ya da kapsamlı tarama) |
| Sorun Geçmişi | Olay günlüklerinden son 30 günün çökmeleri, donmaları, beklenmedik kapanmaları, mavi ekranları, disk ve donanım hataları; sade dille ve ne yapılacağıyla; 30 günlük zaman çizelgesi |
| Gizli Alan Kullanımı | Geri yükleme alanı (boyut sınırıyla), bileşen deposu temizliği (DISM), C:\Windows\Installer'daki sahipsiz dosyalar (silinmez, taşınır), arama dizini ve büyük sistem dosyaları |
| Uygulama İzinleri | Kamerayı, mikrofonu, konumu ve ekran görüntüsünü hangi uygulamaların ne zaman kullandığı; Store uygulamalarının erişimini kapatma, kaldırılmış programların kayıtlarını silme |
| Tarayıcı Eklentileri | Chrome, Edge, Brave, Vivaldi ve Firefox eklentileri tek listede; istedikleri izinler ve risk düzeyi |
| Eski Kullanıcı Profilleri | Silinmiş hesaplardan kalan profiller ve C:\Users'taki sahipsiz klasörler, boyutlarıyla |
| Uykuda Pil Tüketimi | Her uykuda saatte ne kadar pil gittiği ve değerlendirmesi; tek tıkla pilde 3 saat uykudan sonra hazırda bekletme |
| Varsayılan Uygulamalar | Yaygın dosya türlerini ve bağlantıları hangi programın açtığı, kaldırılan programlardan kalan kırık varsayılanlar, son taramadan beri değişenler |
| Bildirimler | En çok bildirim gönderen uygulamalar; tek tıkla susturma (geri alınabilir) |
| Yazı Tipleri | Kırık yazı tipi kayıtları, kopyalar ve kayıtsız yazı tipi dosyaları; kaldırılanlar yedeklenir ve geri yüklenebilir |
| Otomasyon ve Ayarlar | Tepsi davranışı, Windows ile başlama, **kendiliğinden uyarılar** (dolmak üzere olan sürücü, bozulan disk, bilgisayarı yoran program, kurulamayan güncellemeler, mavi ekran ve donanım hataları, yeni aygıt sorunu, kapanan koruma; tıklayınca çözüm sayfası açılır), disk doluluk uyarısı, **ani disk dolması alarmı**, haftalık otomatik temizlik, oyun modu, **otomatik güç profilleri** (program açıkken / pilde / saat aralığında güç modu), mini izleme penceresi, telefona bildirim ve **telefondan komut** (PIN ile: durum, temizle, yedekle, kilitle, uyku, kapat) |
| Rapor Oluştur | Bilgisayarın durumunu tek bir HTML raporunda toplar (`Belgeler\PC Asistan Raporları`) |
| İşlem Geçmişi | Yapılan tüm değişiklikler; geri alınabilenleri tek tıkla geri alma |

## Güvenlik

- Kişisel dosyalar Geri Dönüşüm Kutusu'na gönderilir ve **İşlem Geçmişi**'nden geri alınabilir.
- Başlangıç, hizmet ve görev değişiklikleri de geçmişten geri alınabilir.
- Kalıcı silme yapan bölümler (geliştirici önbellekleri, modeller, temizlik) her seferinde önce onay ister.
- Güncellemeler görünür bir konsol penceresinde çalışır; lisans onayı gibi soruları kullanıcı yanıtlar.
- Klasör taşıma önce kopyalar ve boyutu doğrular, ancak ondan sonra eskisini siler; İşlem Geçmişi'nden geri taşınabilir.
- Telefona bildirim yalnızca açıkça etkinleştirilirse ve yalnızca seçilen sunucuya gönderilir; konu adı rastgele üretilir, bilgisayar adı gönderilmez.
- Telefondan komutlar yalnızca PIN ile çalışır, 5 dakikadan eski komutlar yok sayılır, her komut İşlem Geçmişi'ne yazılır.
- Odak modunun site engeli hosts dosyasına işaretli bir bölüm olarak eklenir ve süre bitince kaldırılır (yönetici gerekir).
- Haftalık otomatik temizlik yalnızca "güvenli" işaretli öğeleri temizler (Windows Görev Zamanlayıcı: *PC Asistan Haftalik Temizlik*).
- Veriler `%LocalAppData%\PCAsistan` içinde tutulur: `settings.json`, `actions.json` (işlem geçmişi), `history.json` (disk doluluk geçmişi), `usage\` (ekran süresi), `snapshots\` (klasör büyümesi), `photo-hashes.json` (fotoğraf benzerlik önbelleği), `installs\` (kurulum izleyici kayıtları). Yedekler hedef sürücüde `PC Asistan\Yedek` altında: `Güncel\` ve `Önceki\<tarih>\`.

## Lisans

MIT — bkz. [LICENSE](LICENSE).
