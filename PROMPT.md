# PROMPT — RomRedux'u tek promptla yeniden kurmak

Aşağıdaki kutunun içindeki metni, boş bir klasörde çalışan bir kodlama yapay zekâsına (dosya yazıp
komut çalıştırabilen bir araca) olduğu gibi ver. Metin projenin şartnamesidir: aynı davranışı veren bir
uygulama çıkar, satır satır aynı kod çıkmaz. Sonucu `TEST.md` içindeki elle bakılacaklar listesiyle
karşılaştır.

Kısa yol: bu depo elindeyse yeniden kurdurmak yerine `HANDOVER.md` dosyasını okut ve değişikliği iste.

---

```text
Windows için "RomRedux" adında bir masaüstü uygulaması yaz. Uygulama, seçilen klasör ve dosyaları
Windows'un saydam dosya sıkıştırmasıyla (WOF; `compact /exe:lzx` komutunun kullandığı mekanizma)
yerinde küçültür. Dosyalar aynı adla aynı yerde kalır, programlar onları eskisi gibi açar; yalnızca
diskte kapladıkları yer azalır. Arşiv yapma, dosya taşıma, hiçbir dosyayı silme.

TEKNİK ÇERÇEVE
- C#, WinForms, .NET 10 (net10.0-windows), Nullable ve ImplicitUsings açık, tek proje, NuGet paketi yok.
- Klasörler: src\ (kaynak), app\ (dotnet publish çıktısı), tests\ (PowerShell 7 testi), tools\ (yardımcı
  betikler). Derleme: dotnet publish src\RomRedux.csproj -c Release -o app
- Arayüz sekiz dilde (tr, en, de, fr, it, es, pl, pt); kaynak metin Türkçe ve anahtar odur: L.T("…"),
  biçimli metin L.F("… {0}", x). Çeviriler lang\xx.json (Türkçe → çeviri), exe'ye gömülü; tools\lang_keys.py
  eksikleri ve {0}/satır sonu kayıplarını bulur. Dil sırası: ROMREDUX_LANG, hafızadaki Language, sistem dili,
  English. Hafızaya yazılan sebepler ("kullanımda", "hata 0x…") Türkçe saklanır (L.N/L.NF), gösterilirken
  L.Reason çevirir; rapor dosyaları Türkçe kalır. Sayı ve tarih biçimi seçili dilin kültürü (Fmt.Culture).
  Koddaki yorumlar İngilizce, kısa ve "neden"i anlatan türden.
- Dosyalar: Program.cs (giriş), MainForm.cs (pencere), Engine.cs (motor), Native.cs (P/Invoke),
  Store.cs (hafıza, rapor, biçimleyiciler), DiskPanel.cs (disk çubukları).
- Uygulama kayıt defterine yazmaz, kurulum istemez. İnternete yalnızca güncelleme için çıkar (Update.cs):
  açılışta ve "Güncellemeye bak" ile api.github.com/repos/hero-999-dev/RomRedux/releases/latest okunur;
  sürüm daha yeniyse üstte şerit: "Yeni sürüm var: RomRedux X (bu kopya Y)." [Güncelle] [Sürüm notları]
  [Sonra]. Güncelle onay sorar, sistemin paketini indirir, asset'in "digest" alanındaki SHA-256 ile
  denetler (tutmazsa ya da özet yoksa kurmaz), Windows'ta çalışan exe'yi .old yapıp yenisini koyar,
  Mac/Linux'ta her dosyayı yanına yazıp tek adımda yerine taşır, yeni kopyayı "--after-update PID" ile
  açar ve kapanır; yeni kopya eskisinin kapanmasını bekler, artıkları siler, sonuç kutusunda
  "RomRedux X sürümüne güncellendi." der. Yazılamayan klasörde ya da geliştirici derlemesinde (exe'nin
  yanında RomRedux.dll varsa) indirme sayfası açılır. İşlem sürerken güncelleme yok. Pencerenin altında
  sürüm numarası ve [Güncellemeye bak]. Testte adres ROMREDUX_UPDATE_URL ile değiştirilir.

WINDOWS ÇAĞRILARI (Native.cs)
- Sıkıştır: WofUtil.dll!WofSetFileDataLocation(handle, provider = 2 (WOF_PROVIDER_FILE),
  WOF_FILE_COMPRESSION_INFO_V1 { Algorithm, Flags = 0 }, boyut). HRESULT döner.
  Algorithm: XPRESS4K = 0, LZX = 1, XPRESS8K = 2, XPRESS16K = 3.
- Geri aç: kernel32!DeviceIoControl(handle, FSCTL_DELETE_EXTERNAL_BACKING = 0x90314). Win32 hatası döner.
- Diskteki boyut: kernel32!GetCompressedFileSizeW; yolu \\?\ önekiyle ver; Windows söylemezse dosyanın
  kendi boyutunu kullan.
- Görev çubuğu: Main'in ilk işi olarak shell32!SetCurrentProcessExplicitAppUserModelID("RomRedux.App").
  Bu olmadan görev çubuğu exe yoluna göre eski, simgesiz bir kaydı gösterebiliyor.
- Hata eşlemesi (sıkıştır): 0 = değişti; 0x80070158 (yarar yok) = atlandı; 0x80070005 = "erişim
  reddedildi"; 0x80070020 ve 0x800704C8 = "kullanımda"; diğerleri "hata 0x........".
  (geri aç): 0 = değişti; 342 (dışarıdan desteklenmiyor) = atlandı; 5 = "erişim reddedildi";
  32 ve 1224 = "kullanımda"; diğerleri "hata N". Dosya bu arada silinmişse "artık yok".

MOTOR (Engine.cs) — her işlem için bir nesne; sayaçları pencere 200 ms'de bir okur
- Measure(hedefler), Compress(hedefler, yöntem), Decompress(hedefler), Suggest(başlangıç klasörleri?).
  Hepsi CancellationToken alır. Sonuç hedef başına: mantıksal boyut, diskte önce/sonra, dosya, değişen,
  atlanan, başarısız sayıları ve başarısız her dosya sebebiyle (sınırsız liste).
- Dolaşma: bağlantıların (reparse point) içine girme; yalnızca bulutta duran dosyaları (Offline ve
  0x400000 öznitelikleri) atla; açılamayan klasörü sessizce geç.
- Bir dosya sıkıştırılmaya değer mi: boyutu 4096 bayttan büyük, şu an sıkıştırılmamış (diskteki boyut
  mantıksal boyuttan küçük değil) ve uzantısı "boşuna" listesinde değil. Boşuna listesi: arşivler
  (.zip .7z .rar .gz .bz2 .xz .zst .cab .lz4), video (.mp4 .mkv .avi .mov .webm .wmv .m4v .bik .bk2 .mpg
  .mpeg .flv .m2ts .mts .3gp .vob .ogv .divx .asf), ses (.mp3 .ogg .flac .aac .m4a .opus .wma .wav .m4b
  .aiff .aif .ape .wv .mka .ac3 .dts .amr), resim (.jpg .jpeg .png .gif .webp .heic .avif).
  ".ts" 16 MB'tan büyükse video sayılır ve atlanır, küçükse TypeScript sayılır ve işlenir.
  Video ve müziğe hiçbir koşulda dokunma.
- Korunan yollar: Windows klasörü ve Program Files\WindowsApps sabit; kullanıcının eklediği yollar;
  adı "$Recycle.Bin" ya da "System Volume Information" olan her klasör. Korunan bir yol ve altı hiçbir
  işlemde sayılmaz, okunmaz, değiştirilmez; hedefin içinde olsa bile atlanır. Eşleşme tam klasör
  sınırında olsun ("C:\Windows2" korunmaz).
- Çalışma: Parallel.ForEach, iş parçacığı sayısı = çekirdek sayısı − 2 (en az 1); işlem boyunca süreç
  önceliği BelowNormal, bitince eski haline. İptal edilince her dosya ya bitmiş ya hiç dokunulmamış olur;
  yapılanlar kalır ve raporlanır.
- Geri açmadan önce sürücü başına gereken yeri hesapla; gereken + 512 MB boş alandan fazlaysa hiç
  başlama ve nedenini söyle.
- Suggest (bilgisayarı tara): sabit NTFS sürücülerden başla. "Kap" klasörlerin kendisini değil
  çocuklarını aday yap: Program Files, Program Files (x86), ProgramData, Users, Users\<ad>,
  ...\AppData, AppData\Local, AppData\Local\Programs, AppData\Roaming, AppData\LocalLow. Şunları hiç
  önerme: AppData\Local\Temp, AppData\Local\Packages, AppData\Local\Microsoft, ProgramData\Microsoft ve
  korunanlar. Her aday için: dosya sayısı, mantıksal boyut, diskteki boyut, sıkıştırılmaya değer bayt,
  son 14 günde yazılmış bayt. Değer baytı 200 MB'ın altındaysa ele. Kazanç tahmini: değer dosyalardan
  boyutla orantılı olasılıkla 40 örnek seç (ağırlıklı rezervuar: anahtar = ln(rastgele)/boyut, en büyük
  40 anahtar kalır); her örnekten 32 KB'a hizalı rastgele bir yerden en çok 256 KB oku; 32 KB'lık
  bloklar halinde Deflate (Optimal) ile bellekte sıkıştır; dosyanın kazancını 4 KB'lık kümelere
  yuvarlayarak hesapla; örneklerin ortalama kazanç oranı × değer baytı = tahmini kazanç. Tahmin 200 MB'ın
  altındaysa ele. En büyük tahmin önce. Tarama hiçbir dosyayı değiştirmez.

HAFIZA (Store.cs)
- app\RomRedux-Data\<bilgisayar adı>\memory.json, her bilgisayara ayrı klasör; exe'nin yanındaki eski
  memory.json raporlarıyla oraya taşınır (exe'nin yanı yazılamıyorsa %LocalAppData%\RomRedux\memory.json), girintili JSON,
  Türkçe harfler kaçışsız: Algorithm, Targets, Excluded, History, ScanDate, Suggestions.
  Geçici dosyaya yazıp üstüne taşı. Okunamayan dosyayı ".bad" olarak sakla, boş hafızayla başla.
- History satırı: When, Action ("compress" | "decompress"), Path, Algorithm, Before, After, Files,
  Changed, Skipped, Failed, Seconds, Cancelled, Run (işlemin adı).
- Her Sıkıştır / Geri aç basışı bir "işlem"dir; adı "yyyyMMdd-HHmmss-compress" (çakışırsa -2, -3).
  İşlemin raporu app\reports\<ad>.txt, sekmeyle ayrılmış satırlar: "admin 0|1",
  "free <sürücü> <önce> <sonra>", "target <hedef>", "fail <sebep> <dosya>". Rapor yalnızca işlem
  pencerede açılınca okunur. Rapor yolu hiçbir zaman reports klasörünün dışına çıkamasın.
- Run adı olmayan eski satırlar aynı işlem sayılır: işlem türü aynı ve zamanları 5 saniyeden yakınsa.

PENCERE (MainForm.cs) — 1040×700, en az 860×580, Segoe UI 9, başlık "RomRedux" (yöneticiyse
"RomRedux (yönetici)")
- En üstte disk çubukları: sabit ve çıkarılabilir her hazır sürücü için ad + etiket, yuvarlak köşeli
  doluluk çubuğu ("%NN dolu"; %85'ten sonra turuncu, %95'ten sonra kırmızı, yoksa mavi), "X boş · Y".
  5 saniyede bir ve her işlem sonunda yenilenir.
- Yönetici değilse bir şerit: "Yönetici değil: Program Files gibi korumalı klasörlerde bazı dosyalar
  atlanabilir." + [Yönetici olarak yeniden başlat] (runas ile kendini yeniden başlatır, onay
  reddedilirse olduğu gibi kalır).
- Dört sekme: Sıkıştır, Öneriler, Hafıza, Korunanlar.

  Sıkıştır: [Klasör ekle] [Dosya ekle] [Listeden kaldır] [Ölç] Yöntem: (LZX — en çok yer açar, en yavaş /
  XPRESS16K — dengeli / XPRESS8K — hızlı / XPRESS4K — en hızlı, en az kazanç) [Sıkıştır] (kalın)
  [Geri aç] [Durdur]. İşaret kutulu liste, sütunlar: Klasör / dosya, Boyut, Diskte, Kazanç, Durum,
  Son sıkıştırma. Sürükle-bırak ile eklenir. NTFS olmayan sürücü, ağ yolu ve korunan yol nedeni
  söylenerek reddedilir. Altında ilerleme çubuğu, ilerleme satırı (yüzde, dosya, geçen ve kalan süre),
  o an işlenen dosya (gri), salt okunur çok satırlı sonuç kutusu. Geri aç önce sorar. Sonuç özeti:
  hedef sayısı, süre, diskte önce → sonra ve kazanç, dosya sayıları, sürücünün boş alanı önce → sonra,
  atlananların ne olduğu, erişim reddi varsa yönetici önerisi, başarısızlardan en çok 8 örnek ve
  "Hepsi sebebiyle birlikte Hafıza sekmesinde, bu işlemin raporunda."

  Öneriler: açıklama satırı, [Bilgisayarı tara] (kalın) [Tüm önerilenleri seç] [Seçimi temizle]
  [İşaretlileri listeye ekle] [İşaretlileri korunanlara al] [Durdur]. Özet satırı (kalın): "Son tarama:
  <tarih> · N aday · önerilmeyenler dışında tahmini kazanç ≈ X". İşaret kutulu liste, sütunlar: Klasör,
  Boyut, Sıkışabilir, Tahmini kazanç ("≈ X (%Y)"), Öneri. Öneri sütunu kararı önce söyler; karar son
  14 günde değişen paya bakar: %20'nin altı "Uygun"; %50'nin altı "Kısmen: 14 günde %N'i değişti, o
  kısım geri açılır" (koyu sarı); üstü "Önerilmez: 14 günde %N'i değişti, kazanç kalmaz" (kırmızı).
  Ekler: yönetici değilken Program Files / ProgramData altındaysa ", yönetici olarak açınca"; yüzde
  ikiden fazlası zaten sıkıştırılmışsa ", bir kısmı zaten sıkıştırılmış". Sütun başlığına tıklamak
  sıralar, aynı başlık sırayı çevirir, başlıkta ▲/▼ görünür; boyut sütunları büyükten, ad A'dan, Öneri
  "Uygun"dan başlar; eşit satırlar büyük kazanca göre dizilir; işaretler sıralamada korunur.
  "Tüm önerilenleri seç" yalnızca Uygun satırları işaretler. Listenin altında kalın satır: "İşaretli: N
  klasör · X · tahmini kazanç ≈ Y" ya da "İşaretli klasör yok.". Listeye eklenen satırlar taramanın
  rakamlarını taşır ve yeniden ölçülmez ("taramadan · tahmini ≈ X"). Sıkıştır listesinde duran klasör
  önerilerde görünmez, listeden çıkınca geri gelir; sıkıştırılan klasör önerilerden silinir.
  "İşaretlileri korunanlara al" klasörü Korunanlar'a taşır, önerilerden ve Sıkıştır listesinden çıkarır.

  Hafıza: kalın özet satırı (bu bilgisayarda açılan toplam yer · işlem sayısı · son sıkıştırma tarihi).
  Ağaç: her işlem kapalı tek satır, en yenisi üstte: "<tarih> · Sıkıştırma|Geri açma · YÖNTEM · N hedef ·
  kazanç X · süre S" ve varsa " · N başarısız". Açılınca (içeriği o anda doldur): "Diskte: A → B · kazanç
  C (%D)"; "Dosyalar: N sıkıştırıldı · N atlandı · N başarısız"; sürücü başına "Boş alan (C:): A → B";
  "Yönetici olarak çalıştı." ya da "Yönetici olmadan çalıştı."; "Başarısız dosyalar: N" (kırmızı; altında
  hedef başına "<hedef> · 12 erişim reddedildi, 3 kullanımda", onun altında dosyalar: hedefin yolu
  atılmış göreli yol, sebep tekse sebepsiz); "Hedefler: N" (altında her hedefin satırı). Yönetici
  olmadan çalışmış ve erişim reddi varsa en üste "Erişimi reddedilenler için: yönetici olarak yeniden
  başlat ve aynı klasörleri yeniden sıkıştır." Raporu olmayan işlemde: dosya adlarının ve sebeplerin
  tutulmadığını söyleyen bir not ve altında "<hedef> · N dosya" satırları, en çoktan aza.
  [Seçileni geri aç] (seçili hedef; işlemin başka satırı seçiliyse bütün hedefleri) [Kaydı sil]
  (kaydı ve rapor dosyasını siler) [Geçmişi temizle] (onay sorar; bütün kayıtları ve raporları siler,
  liste, Korunanlar ve dosyalar kalır) [Gevşeyenleri yeniden sıkıştır] (son işlemi sıkıştırma olan hedefleri
  ölçer; sıkışmamış hale dönmüş dosyası olanları sayıp sorar, onayla yalnızca onları sıkıştırır)
  [x] Haftada bir kendiliğinden (pazar 12:00 "--recompress": schtasks / LaunchAgent / crontab; pencere
  açıkken bir şey yapmaz). Ölç, böyle bir hedefin satırına "gevşemiş: N dosya (X) sıkışmamış" yazar.

  Korunanlar: açıklama, liste (sabit olanlar "(sabit)" diye, kaldırılamaz), [Klasör ekle] [Kaldır].

- İşlem sürerken düğmeler kapanır, yalnızca Durdur açık kalır. Pencere işlem sürerken kapatılırsa sor:
  "İşlem sürüyor. Durdurulup kapatılsın mı?"; evet denirse durdur ve bitince kapan.
- İşlemler Task.Run ile arka planda; pencere donmaz.

SİMGE
- tools\Make-Icon.ps1: 16×16 piksellik bir küp çizimini (üst yüz açık mavi #7CC4FF, sol #2F7DE1, sağ
  #1B56A8, çizgi #16324F) yumuşatmadan büyüterek 16, 32, 48, 64, 256 boyutlu src\RomRedux.ico yazar.
  Simge exe'ye gömülür (ApplicationIcon + EmbeddedResource) ve pencere onu taşır.
- tools\Scan.ps1: taramayı pencere olmadan çalıştırır ve adayları tablo olarak yazar.

TEST (tests\Test-Engine.ps1, PowerShell 7; derlenmiş dll'i yükler, -Dll ile başka bir derleme verilebilir)
- %TEMP%\romredux-test içinde: .NET çalışma zamanından 45 dll kopyala (40'ı data\, 5'i data\keep\),
  bir .zip ve küçük bir .txt ekle. Başka hiçbir yere dokunma.
- Dene: dört yöntemin her biri ve sıralaması (LZX en küçük); klasör sıkıştırma ve dışlanan alt klasör;
  video/müzik ve .ts kuralı; dosya özetlerinin (SHA-256) değişmediği; ikinci çalıştırmada yapılacak iş
  kalmadığı; başka programın açık tuttuğu dosyanın "kullanımda" diye raporlanması; geri açma; tarama ve
  tahminin gerçek LZX kazancının ±%30'u içinde olması; iptal; korunan yollar; hafıza dosyası ve .bad;
  işlemlerin gruplanması; pencerenin dört sekmesinin PNG'ye çizilmesi; önerilerin sıralanması, seçilmesi,
  toplamı, listeye ve korunanlara geçişi; pencereden bir işlem, rapor dosyası, rapor ağacı, kaydın
  silinmesi; simge. Sonunda "All checks passed." yaz, yoksa 1 ile çık.

BİTİRMEDEN ÖNCE
- Derle, testi çalıştır, dört sekmenin çizimine bak.
- README.md yaz: ne yapar, sekmeler, yöntemler, bilinmesi gerekenler, derleme.
- .gitignore: app\RomRedux-Data\, app\memory.json, app\reports\, src\bin, src\obj.
```
