# LOG — ne istendi, ne yapıldı

En yeni kayıt en altta. Her kayıt: istek (sahibinin sözüyle ya da özetiyle), yapılan, varsa öğrenilen.
Gün içindeki sıra yaklaşıktır. Bu dosyaya bilgisayara ait yol, klasör adı ya da kişisel bilgi yazılmaz.

## 2026-11-15

### Başlangıç
- **İstek:** Bir arkadaş, bir yapay zekâya yazdırdığı "ROM sıkıştırıcı"nın 100 GB yer açtığını anlatmış;
  aynısı istendi.
- **Anlaşılan:** Kastedilen emülatör ROM'ları değil, bilgisayarın diskiydi.
- **Yapılan:** Windows'un saydam sıkıştırması (WOF) üzerine bir pencere: disk çubukları, işaret kutulu
  klasör listesi, `Ölç` / `Sıkıştır` / `Geri aç` / `Durdur`, ilerleme, sonuç özeti, dört yöntem.
  Ad RomRedux olarak kaldı.

### "Bilgisayar hafızası olacak"
- **Yapılan:** Uygulama bu bilgisayarda yaptıklarını hatırlar: `app\memory.json`, `Hafıza` sekmesi ve
  toplam açılan yer. `Korunanlar` sekmesi: hiçbir işlemin girmediği klasörler.
- **Açık:** İsteğin bu yorumu sahibince doğrulanmadı.

## 2026-11-16

### Öneriler sekmesi
- **İstek:** Sözü kayıtlı değil; sonuç, bilgisayarı tarayıp öneri veren bir sekme.
- **Yapılan:** `Bilgisayarı tara`: sabit NTFS sürücüleri dolaşır, klasör başına 40 örnek dosyadan parça
  okuyup kazancı tahmin eder, 200 MB'ın altını göstermez; sonuç hatırlanır. `tools\Scan.ps1` aynı
  taramayı pencere olmadan çalıştırır.
- **Öğrenilen:** Elle yapılan ilk tahmin (20–25 GB) yanlıştı; ölçülen tarama çok daha fazlasını buldu.
  Tahmin yerine ölç.

### Simge
- **Yapılan:** Piksel bir küp (`tools\Make-Icon.ps1` → `src\RomRedux.ico`), exe'ye gömülü.

### Okunmayan not sütunu
- **İstek:** Önerilerdeki not sütunu ("uygun, listede, son 14 günde çok değişmiş") anlaşılmıyordu.
- **Yapılan:** Sütun `Öneri` oldu ve kararı önce söylüyor: `Uygun` (son 14 günde %20'den azı değişmiş),
  `Kısmen` (sarı, %50'den az), `Önerilmez` (kırmızı). Ek bilgiler arkasından gelir.

### Sıralama, toplu seçim, toplam
- **İstek:** Sütuna göre sıralama; hepsini bir seferde seçme; seçilenlerin toplamını görme; bir klasörü
  doğrudan önerilerden korumaya alma.
- **Yapılan:** Sütun başlığına tıklayınca sıralama (yeniden tıklayınca ters); `Tüm önerilenleri seç`
  (yalnızca `Uygun`), `Seçimi temizle`; listenin altında işaretlilerin sayısı, boyutu ve tahmini kazancı;
  `İşaretlileri korunanlara al`.

### "5-6-7-1-3 uygulamada güncelle"
- **Anlaşılan:** Önce "listeye ekle" diye okundu; sahibi "compressliyor musun?" diye sordu.
- **Yapılan:** Adı verilen klasörler sıkıştırıldı (LZX, 27 dakika, 16,12 GB, başarısız yok).
- **Öğrenilen:** Klasör adı verildiğinde beklenen, sıkıştırmanın yapılmasıdır.

### Yeniden ölçme, yinelenen öneri
- **İstek:** Önerilerden listeye eklenenler baştan ölçülmesin; listede olan klasör önerilerde durmasın.
- **Yapılan:** Eklenen satırlar taramanın rakamlarını taşır; Sıkıştır listesindeki klasör önerilerde
  görünmez, listeden çıkınca geri gelir.

### Video ve müzik
- **İstek:** Video ve müzik dosyalarına hiç dokunulmasın.
- **Yapılan:** Video ve ses türleri hiç alınmaz, sıkıştırılmamış ses (`.wav`, `.aiff`) dahil. `.ts`
  16 MB'tan büyükse video, küçükse TypeScript sayılır.

### İlk büyük gerçek kullanım
- **Olan:** Sahibi önerilerden 85 klasörü pencereden sıkıştırdı: 1 saat 8 dakika, 41,62 GB. Yönetici
  olmadan çalıştığı için Program Files altındaki yaklaşık 54 bin dosya reddedildi. Yönetici olarak
  yinelenince 12,18 GB daha açıldı.

### Görev çubuğunda logo yok
- **İstek:** Exe'de ve pencerede küp varken görev çubuğunda genel bir pencere simgesi görünüyordu.
- **Bulunan:** Uygulamanın başka klasördeki kopyası küpü gösterdi; görev çubuğu o yoldaki simgesiz ilk
  exe'yi hatırlıyordu.
- **Yapılan:** Uygulamaya kendi görev çubuğu kimliği verildi (`RomRedux.App`). Yönetici olmadan
  doğrulandı; yönetici olarak açıkken bakılmadı.

### "Her sıkıştırma için rapor olsun, toggle list şeklinde"
- **İstek:** En son ne zaman sıkıştırıldığı görünsün; her işlemin kendine özel, açılıp kapanan bir raporu olsun.
- **Yapılan:** `Hafıza` bir ağaç oldu: her işlem kapalı tek satır, açılınca raporu (toplamlar, boş alan,
  yönetici bilgisi, başarısız dosyalar hedefe ve dosyaya göre sebebiyle, hedefler). Başarısızların tam
  listesi `app\reports\` altında, yalnızca açılınca okunur. Özet satırında ve Sıkıştır listesinin
  `Son sıkıştırma` sütununda son sıkıştırma tarihi.

### Eski kayıtlarda çelişki
- **İstek:** Eski işlemlerde `Başarısız dosyalar` altında "bu kayıt raporlardan önce yazıldı" yazıyor,
  bir altta ise hedeflerde neyin başarısız olduğu görünüyordu; çelişkili.
- **Yapılan:** Raporu olmayan işlemde not yalnızca dosya adlarının ve sebeplerin tutulmadığını söylüyor;
  altında hedefler başarısız dosya sayısıyla, en çoktan aza listeleniyor.

### GitHub ve belgeler
- **İstek:** Özel bir GitHub deposuna gönderilsin (öbür bilgisayara indirmek için); projeyi zihin
  haritalarıyla anlatan yerel bir HTML, her şeyi anlatan README, projeyi tek promptla kurduran PROMPT,
  başka bir yapay zekâ için HANDOVER, testler için TEST ve bu LOG olsun.
- **Yapılan:** `RomRedux.html`, `README.md`, `PROMPT.md`, `HANDOVER.md`, `TEST.md`, `LOG.md`, `.gitignore`;
  bilgisayara ait dosyalar (`memory.json`, raporlar, derleme artıkları) depo dışında; gönderimden önce
  ağaç kişisel veri için tarandı.

### macOS sürümü — ön analiz
- **İstek:** Uygulama Mac'te de olsun (Apple Silicon ve Intel); başlamadan önce macOS derinlemesine
  incelensin ki dosya bozma riski olmasın.
- **Yapılan:** `MAC.md`: decmpfs biçimi, dosyanın nerede bozulabileceği ve önlemi (geçici dosya, bayt
  bayt doğrulama, tek adımda yer değiştirme), dokunulmayacak dosyalar, izinler, Time Machine, sürüm,
  paketleme, proje düzeni, test planı. Henüz kod değişmedi.

### macOS (iki sürüm) ve Linux
- **İstek:** Apple Silicon ve Intel Mac sürümleri, Linux sürümleri de yapılsın; Windows uygulaması
  çalışmaya devam etsin.
- **Yapılan:** `cross\` altında Avalonia 12 ile aynı pencere; motor ve hafıza `src`'den paylaşılıyor
  (Windows uygulaması aynı dosyalarla derleniyor, testi geçiyor). Mac: decmpfs LZFSE, geçici dosya,
  bayt bayt doğrulama, `renamex_np` ile yer değiştirme. Linux: Btrfs, sıkıştırmayı çekirdek yapar
  (Zstd, Zlib, LZO), geri açma geçici dosyayla, blok paylaşan ve NOCOW dosyalar atlanır, boyutlar
  yaklaşık. İkisinde de yarım iş kaydı ve açılışta temizlik, `--selftest`. `tools\package_cross.py`
  dört paket üretir (Mac'te `.app`, Linux'ta klasör + `.desktop`, hepsi `tar.gz`).
- **Gözden geçirmede düzeltilen:** Linux'ta ek bilgiler veri ve sahip kopyalandıktan sonra yazılıyor
  (çekirdek yazmada ve sahip değişiminde yetenek bilgisini siliyor); yer değiştirmeden önce ctime da
  denetleniyor (kopya alındıktan sonra izin ya da sahip değişirse iş bırakılır).
- **Öğrenilen:** .NET 10'un macOS listesi 15, 26, 27 (14'ün desteği 2026-09-14'te bitti); .NET'in Mac
  başlatıcısı ad-hoc imzalı geliyor; Windows'ta yapılan zip çalıştırma iznini unutur, tar unutmaz.
- **Doğrulanmadı:** Mac ve Linux kodu gerçek bir Mac'te ya da Linux'ta çalışmadı.

## 2026-11-17

### Yazan programı fark etmek, .NET 10
- **İstek:** Sıkıştırma sürerken başka bir program aynı dosyaya yazarsa değişiklik kaybolabilir; bunu fark
  eden bir sistem olsun. Her sürüm en uygun ve güncel .NET ile gelsin.
- **Yapılan:** Seçilen klasörlerin içinden çalışan program varsa `Sıkıştır` ve `Geri aç` adını söyleyip
  sorar (Windows, Mac, Linux). Mac'te `kqueue`, Linux'ta `inotify` doğrulamadan sonra iki dosyayı izler;
  Linux `/proc`'u yer değiştirmeden hemen önce önbelleksiz tarar, Mac yer değiştikten sonra eski dosyayı
  tutan program var mı diye bakar. Yazılmış ya da tutulan eski dosya adını geri alır; ikisi birden
  tutuluyorsa ikisi de saklanır, yarım iş kaydı program kapanınca yerine koyar. Windows `net10.0-windows`;
  sürümdeki Windows zip'i tek, .NET'i içinde taşıyan bir exe (kurulum gerekmez).
- **Öğrenilen:** Windows'ta risk yoktu: WOF sıkıştırırken dosyayı kilitler. Linux'ta sıkıştırma da yerinde
  ve çekirdeğin işi; risk yalnızca geçici dosyayla yapılan yollarda (Mac'in ikisi, Linux'ta geri açma).
  .NET 11 bir hafta önce çıktı ama kısa destekli; .NET 10 uzun destekli ve aynı gün (2028-11-14) bitiyor.
- **Doğrulanmadı:** İzleme Mac'te ve Linux'ta çalışmadı; Windows testi ve öz-test geçti.

### Uygulamanın kendisi de LZX'li
- **İstek:** Uygulama LZX ile sıkıştırılmış haliyle yayınlanamaz mı?
- **Anlaşılan:** Doğrudan olmaz: WOF sıkıştırması dosya sisteminde durur, zip onu taşımaz.
- **Yapılan:** Uygulama açılışta kendi exe ve dll'lerine (sıkışık değillerse) LZX uygular; çalışan exe'ye de
  uygulanabildiği denendi. Sürümdeki exe artık .NET'in kendi sıkıştırması olmadan paketleniyor: 107 MB,
  LZX'ten sonra diskte 42 MB (eskisi 49 MB, LZX ile 43 MB). Sürüm 0.2.0.

## 2026-11-29

### Taşınabilir kopyada her bilgisayarın hafızası ayrı
- **İstek:** Uygulamanın taşınabilir sürümü olsun ve GitHub'a gönderilsin.
- **Anlaşılan:** Sürümdeki tek exe zaten taşınabilirdi; eksik olan, aynı kopya birkaç bilgisayarda
  açılınca hafızaların tek dosyada karışmasıydı.
- **Yapılan:** Hafıza ve raporlar exe'nin yanında `RomRedux-Data\<bilgisayar adı>\` içinde. Eski sürümün
  exe'nin yanındaki `memory.json` dosyası, raporlarıyla birlikte onu ilk açan bilgisayarın klasörüne
  taşınır; taşınamazsa (yazılamayan bir bellek gibi) yerinde kullanılır. Sürüm 0.3.0.
- **Doğrulanmadı:** İkinci bir bilgisayarda açılış; taşıma bu bilgisayarda, gerçek exe ile denendi.

## 2026-12-14

### Dosya türleri sayfada
- **İstek:** Hangi dosya türlerinin daraltıldığı, hangilerinin daraltılmadığı sayfaya eklensin.
- **Yapılan:** "Bir işlemin yolu" bölümüne Dosya türleri tablosu (arşiv, video, ses, resim, büyük `.ts`);
  menüden, karar merdiveninden, proje haritasından ve kurallardan oraya bağlantı.

### macOS ve Linux penceresi gerçekten denendi
- **İstek:** Arayüz Mac ve Linux'ta düzgün çalışıyor mu, benzetip denensin.
- **Yapılan:** `ui-check` dalında bir GitHub iş akışı: macOS (Apple Silicon ve Intel) ve Ubuntu
  makinelerinde pencere örnek hafızayla açılır, dört sekme iki boyutta resmedilir, kesilen yazılar
  listelenir, `--selftest` çalışır (Linux'ta Btrfs disk görüntüsünde). Pencere üçünde de açıldı,
  selftest üçünde de geçti, ext4 reddedildi.
- **Bulunan ve düzeltilen:** Tablolar pencereden genişti (en küçük boyutta Durum ve Son sıkıştırma
  görünmüyordu, normal boyutta tarih kesikti); artık yol sütunu yer bırakır, sığmazsa tablo yana kayar.
  Yöntem kutusu macOS ve Linux yazılarına dardı; yazıya göre genişler. İkinci koşuda hiçbir sorun kalmadı.
- **Sayfada:** Pencere krokisinin üstünde Windows / macOS / Linux seçici; her sistem kendi yazıları,
  yöntemleri, yolları ve korunan klasörleriyle çizilir.

### Sürüm 0.3.1
- **İstek:** Düzeltme 0.3.1 olarak yayımlansın.
- **Yapılan:** Windows ve Mac/Linux aynı sürüm numarasında (0.3.1); beş paket yeniden üretildi. Belgelerdeki
  "Mac ve Linux'ta hiç çalışmadı" notları GitHub makinelerindeki denemeyle değiştirildi.
- **Doğrulanmadı:** Arm64 Linux paketi ve gerçek bir kullanıcının klasörleri.

### Geçmişi temizle
- **İstek:** Kullanıcı geçmişini silebilsin.
- **Anlaşılan:** `Kaydı sil` tek tek siliyordu; hepsini bir seferde silmenin yolu yoktu.
- **Yapılan:** Hafıza sekmesine `Geçmişi temizle` (Windows, Mac, Linux): onay sorar, bütün kayıtları ve
  `reports` içindeki bütün raporları siler; hedef listesi, Korunanlar ve dosyalar olduğu gibi kalır. İşlem
  sürerken çalışmaz. Windows testine bir denetim eklendi; Mac ve Linux yalnızca derlendi. Sürüm 0.3.2.

### Kendini güncelleme ve açık depo
- **İstek:** RomRedux kendini GitHub'dan güncellesin. Depo silinip aynı adla herkese açık kurulsun (bağlantı
  aynı kalsın); bu sayfa `.md` dosyaları olmadan Vercel'de canlı site olsun, indirme düğmesi GitHub'daki
  sürüm sayfasını açsın. Uygulama açılışta baksın ve sorsun.
- **Anlaşılan:** Özel depodan giriş yapmadan sürüm okunamaz; uygulamaya anahtar gömmek de olmaz. Bu yüzden depo açık.
- **Yapılan:** `src\Update.cs` (Windows, Mac, Linux ortak): açılışta ve `Güncellemeye bak` ile son sürüme
  bakar; yeni sürümde üstte şerit (`Güncelle`, `Sürüm notları`, `Sonra`). Paket GitHub'ın SHA-256 özetiyle
  denetlenir, dosyalar yerinde değişir, yeni sürüm açılır, eski kapanır; hafıza kalır. Pencerenin altında
  sürüm numarası. `tools\build_web.py` + `vercel.json`: sayfa `web\index.html` olur, belge bağlantıları
  GitHub'daki dosyalara gider; sayfanın başında `İndir`.
- **Denendi:** Windows'ta 0.4.0'dan 0.4.1'e sahte bir sürüm sunucusuyla uçtan uca: şerit, soru, değişim,
  yeniden açılış, artık temizliği. Özeti tutmayan paket reddedildi, uygulama olduğu gibi kaldı.
- **Öğrenilen:** Uygulama açılışta kendi exe'sini sıkıştırırken dosyayı bir süre tutuyor; exe'nin adı
  hemen değiştirilemiyor. Değişim, dosya bırakılana kadar (en çok 90 sn) yeniden dener.
- **Sürüm:** 0.4.0. Eski sürümler (0.1–0.3.2) yeni depoya taşınmaz.

## 2026-12-15

### Sekiz dil, gevşeyenler, güncelleme notları
- **İstek:** Önerilen düzeltme ve geliştirmeler (imzasız paketler, sessiz başarısız güncelleme kontrolü, exe
  kilidi, yeniden sıkıştırma, eksik denemeler, dil) yapılsın; diller: Almanca, Fransızca, İtalyanca,
  İspanyolca, Lehçe, Portekizce (ve İngilizce).
- **Yapılan:**
  - Dil: `src\Lang.cs` + `lang\xx.json` (anahtar Türkçe metin). Sistem dili ilk açılışta, alttaki `Dil`
    kutusu değiştirir ve hafızada tutar; sayı ve tarih biçimi dile göre. Hafızaya yazılan sebepler Türkçe
    saklanır, gösterilirken çevrilir; rapor dosyaları Türkçe. `tools\lang_keys.py` eksik ve bozuk çevirileri bulur.
  - Gevşeyenler: `Ölç` sıkışmamış hale dönen dosyaları sayar; `Gevşeyenleri yeniden sıkıştır` ve
    `Haftada bir kendiliğinden` (`--recompress`; Görev Zamanlayıcı / LaunchAgent / crontab), `src\Recompress.cs`.
  - Güncelleme: bakılamazsa altta gri not (bağlantı yok ya da GitHub'ın saatlik sınırı ve yeniden deneme
    saati). Güncelleme açılıştaki kendi kendini sıkıştırmayı bekler ve yeni exe'yi yerine koymadan önce sıkıştırır.
  - Hata: `Fmt` içindeki alan sırası yüzünden kültür sözlüğü boşken okunuyordu; sıra düzeltildi.
- **Yapılmadı:** Kod imzası; Windows ve Apple sertifikaları ücretli. macOS yerel ağ izni sorusu uygulamaya
  özgü değil: RomRedux yalnızca api.github.com'a gider, yerel ağa çıkmaz.
- **Denendi:** Windows testi (gevşeme denetimleri eklendi) geçti; Mac/Linux ve Linux arm64 GitHub makinelerinde.
- **Sürüm:** 0.5.0.
- **0.5.1:** 0.4.0 → 0.5.0 güncellemesi gerçek sürümle denendi (macOS Apple Silicon ve Intel, Linux x64 ve arm64,
  Windows). Windows'ta hiç kayıt yapmamış tek dosyalık bir kopya exe'yi değiştirip açık kalıyordu: değişen exe'den
  henüz yüklenmemiş bir kitaplığı okumaya çalışıyordu. Artık hafıza takastan önce kaydediliyor, yeniden açmanın
  kullandığı kitaplıklar önceden yükleniyor. 0.5.0 öncesinden kalan, dil kaydı olmayan hafıza Türkçe açılıyor.
- **Sürüm:** 0.5.1.

## 2026-12-17

- **macOS "hasarlı" uyarısı:** paketlere İngilizce `README.txt` eklendi (sonraki sürümde gelir); sayfanın indirme
  kutusuna ve sürüm notlarına iki Terminal satırı yazıldı.
- **GitHub İngilizce:** `README.md` ve `MAC.md` İngilizce; Türkçeleri `README.tr.md` ve `MAC.tr.md`. 0.4.0, 0.5.0,
  0.5.1 sürüm notları ve depo açıklaması İngilizce. HANDOVER, PROMPT, TEST, LOG ve sayfa Türkçe kaldı.

## 2026-12-17 — Duraklat, koyu tema, çeviri sızıntıları

- **Duraklat / Devam et:** Windows ve Mac/Linux penceresinde Durdur'un yanında. Motor `go.Wait(ct)` ile her dosyadan
  önce bekler; duraklatılan süre geçmişe ve özete sayılmaz; duraklatılmışken Durdur çalışır. Testte 6 denetim.
- **Tema (Sistem / Açık / Koyu):** hafızada `Theme`. Windows: `Application.SetColorMode` + `src/Theme.cs` (düğmeler
  düz koyu, liste başlıkları kendisi çiziliyor, sekmeler `ThemedTabs`). Mac/Linux: Avalonia `RequestedThemeVariant`,
  renkler `cross/Look.cs`. Yeniden açılınca gelir.
- **Çeviri:** Mac/Linux'a özgü hata nedenleri (kilitli, seyrek, disk dolu, salt okunur) ve kurtarma iletileri
  Türkçe kalıyordu; çevrildi. Windows penceresi 7 dilde tarandı, Türkçe kalan metin yok.
- **Denenmedi:** Mac/Linux penceresinde koyu tema ve Duraklat düğmesine gerçekten basmak.

## 2026-12-17 · 0.6.0

- Duraklat / Devam et; Sistem / Açık / Koyu tema; Mac/Linux'ta Türkçe kalan iletiler çevrildi.
- Mac/Linux penceresi Windows'taki gibi sıkı: 13 px yazı, Compact görünüm, düğmeler iki sabit satırda (dar pencerede kaymıyor), sütunlar 860 px'e sığıyor, tablo başlıkları seçilen dilde.
- Denendi: Windows testleri geçti; GitHub'ın macOS Apple Silicon / Intel ve Linux x64 / arm64 makinelerinde 8 dil ve koyu tema 860×580 ile 1040×700'de kesilen ya da taşan yazı yok, Geçmişi temizle ve selftest tuttu (Intel'deki selftest bir kez "kullanımda" dedi, yeniden çalıştırınca geçti).

## 2026-12-17 · 0.6.1

- Mac/Linux'ta `sudo` ile açılan kopya artık root'un ayrı hafızasını değil, `sudo`'yu çalıştıran kullanıcınınkini kullanır: liste ve geçmiş ortak; yazdığı hafıza, raporlar ve klasörler o kullanıcıya geri verilir (lchown). Ev klasörü kullanıcı veritabanından (getpwuid) bulunur, Linux'ta HOME root'unkine dönse de.
- Yeni bir Linux hesabında `~/.local/share` yoksa hafıza yolu boş dönüyor, dosya uygulamanın açıldığı klasöre yazılıyordu; DoNotVerify ile düzeldi.
- Denendi: GitHub'ın macOS Apple Silicon / Intel ve Linux x64 makinelerinde sudo ile/sudosuz sırayla açılış, ortak dil ve rapor, dosya sahipleri, pencere başlığı, root'a ait klasörde selftest geçti; Windows testleri geçti.
