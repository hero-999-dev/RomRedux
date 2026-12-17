# RomRedux

Seçilen klasör ve dosyaları Windows'un kendi saydam sıkıştırmasıyla (WOF, `compact /exe` ile aynı
mekanizma) yerinde küçültür. Dosyalar aynı adla, aynı yerde kalır ve programlar onları eskisi gibi
açar; yalnızca diskte kapladıkları yer azalır. Arşiv yapmaz, dosya taşımaz, hiçbir şeyi silmez.

Ad bir yanlış anlamadan kaldı: sıkıştırılan şey emülatör ROM'ları değil, bilgisayarın diskidir.

macOS (Apple Silicon ve Intel, APFS) ve Linux (x64 ve arm64, Btrfs) sürümleri de var: aynı pencere,
aynı motor, sistemin kendi sıkıştırması. Ayrıntısı `MAC.tr.md` ve aşağıda `macOS ve Linux`.

İndirme: https://github.com/hero-999-dev/RomRedux/releases/latest (Windows, macOS ve Linux paketleri). Uygulama sonraki sürümleri
kendisi bulur; bkz. `Güncelleme`.

Pencere sekiz dilde: Türkçe, English, Deutsch, Français, Italiano, Español, Polski, Português. İlk açılışta
sistemin dili seçilir (listede yoksa English); pencerenin altındaki `Dil` kutusu değiştirir ve seçimi hafızada
tutar. Rapor dosyaları her dilde Türkçe yazılır.

English: [README.md](README.md)

## Belgeler

| Dosya | İçinde ne var |
|---|---|
| `README.tr.md` | Bu dosya: kurulum, kullanım, kurallar, dosyalar, derleme. `README.md` İngilizcesi; GitHub'da o görünür. |
| `RomRedux.html` | Projenin görsel anlatımı: zihin haritaları, akışlar, pencerenin krokisi. Tarayıcıda çift tıkla açılır, internet istemez. |
| `PROMPT.md` | Projeyi sıfırdan tek bir promptla yeniden kurdurmak için hazır metin. |
| `HANDOVER.md` | Projeye ilk kez bakan bir yapay zekâ ya da geliştirici için devir notu: mimari, değişmez kurallar, tuzaklar. |
| `TEST.md` | Testler: nasıl çalıştırılır, neyi dener, neyi denemez, elle bakılacaklar. |
| `LOG.md` | Günlük: ne istendi, ne yapıldı, ne öğrenildi. |
| `MAC.tr.md` | macOS ve Linux sürümü: dosya nasıl korunur, neye dokunulmaz, paketler, öz-test. `MAC.md` İngilizcesi. |

## Kurulum (başka bir bilgisayara)

Gerekenler: Windows 10 ya da 11, NTFS bir sürücü. En kolayı GitHub'daki sürümün `RomRedux-Windows.zip`
dosyası: içindeki tek `RomRedux.exe` .NET 10'u içinde taşır, hiçbir şey kurulmaz. Depodaki `app\`
ise .NET 10 Desktop Runtime ister.

1. Depoyu indir. İkisinden biri:
   - `git clone https://github.com/hero-999-dev/RomRedux`,
   - ya da GitHub'da depo sayfasında `Code > Download ZIP`, sonra ZIP'i bir klasöre aç.
2. .NET 10 Desktop Runtime yoksa kur:
   `winget install Microsoft.DotNet.DesktopRuntime.10`
3. `app\RomRedux.exe` dosyasını çalıştır.

Bilinmesi gerekenler:

- Uygulama her açılışta kendi exe'sine ve dll'lerine bir kez, sessizce LZX uygular (zip'ten çıkan dosya
  düz gelir, sıkıştırma arşivde taşınmaz). Sürümdeki exe böylece 107 MB'tan diskte 42 MB'a iner.
  NTFS değilse ya da Windows izin vermezse olduğu gibi kalır, uygulama aynı çalışır.
- Uygulama kurulum istemez; klasörü nereye koyarsan orada çalışır. Kaldırmak için klasörü silmek yeter
  (sıkıştırılmış dosyalar sıkıştırılmış kalır; önce `Geri aç` istenirse yapılır).
- Her bilgisayarın kendi hafızası olur: exe'nin yanında `RomRedux-Data\<bilgisayar adı>\` klasörü ilk
  açılışta oluşur ve depoya girmez. Aynı kopya (örneğin bir flash bellekte) birkaç bilgisayarda
  açılırsa her biri kendi klasörünü kullanır; listeler, geçmişler ve raporlar karışmaz.
- Exe imzalı değildir. ZIP ile indirildiyse Windows ilk açılışta "Windows kişisel bilgisayarınızı
  korudu" diyebilir (`Ek bilgi > Yine de çalıştır`); davranışa bakan bir güvenlik programı da
  durdurabilir.
- Depodaki `app\` klasörü kaynakla aynı sürümden derlenmiştir; istersen kendin de derleyebilirsin
  (aşağıda `Derleme`).

## macOS ve Linux

Paketler Windows'ta üretilir: `python tools/package_cross.py <klasör>` (.NET 10 SDK ister). Çıkanlar:

| Paket | Nerede çalışır |
|---|---|
| `RomRedux-macOS-AppleSilicon.tar.gz` | M1 ve sonrası Mac'ler |
| `RomRedux-macOS-Intel.tar.gz` | Intel Mac'ler |
| `RomRedux-Linux-x64.tar.gz` | Sıradan Linux bilgisayarlar |
| `RomRedux-Linux-arm64.tar.gz` | ARM Linux (Raspberry Pi 4/5 64 bit, ARM dizüstüler) |

Her paketin içinde `OKU-BENI.txt` (Türkçe) ve `README.txt` (İngilizce) adım adım kurulumu anlatır. Kısaca:

- **Mac:** `RomRedux.app`'i Uygulamalar'a sürükle; Terminal'de
  `xattr -dr com.apple.quarantine /Applications/RomRedux.app` ve
  `codesign --force --deep -s - /Applications/RomRedux.app`. Yalnızca APFS. Microsoft'un desteklediği
  sürümler macOS 15, 26, 27.
- **Linux:** `tar xzf …`, `cd RomRedux`, `./RomRedux`. Yalnızca Btrfs (ext4 ve xfs dosya sıkıştırması
  bilmez). Sistem klasörleri için `sudo -E ./RomRedux`.
- **İlk iş öz-test:** `RomRedux --selftest`. Ana klasörde kendi yazdığı dosyalarla sıkıştırır, geri açar,
  her baytı, tarihleri ve izinleri denetler; `SONUÇ: hepsi tuttu.` yazmazsa gerçek klasörlerde kullanma.

Farklar: yöntemler Mac'te LZFSE, Linux'ta Zstd, Zlib, LZO. Dosya yerinde değiştirilmez; sıkışmış hali
yanına yazılır, bayt bayt karşılaştırılır, tek adımda yer değiştirir (Linux'ta sıkıştırmayı çekirdek
yerinde yapar). Linux'ta boyutlar yaklaşıktır (`≈`). "Yönetici olarak yeniden başlat" yerine `sudo`.
Hafıza: Mac'te `~/Library/Application Support/RomRedux/`, Linux'ta `~/.local/share/RomRedux/`.
Pencere ve öz-test 14.12.2026'da GitHub'ın macOS (Apple Silicon, Intel; APFS) ve Ubuntu (Btrfs)
makinelerinde gerçekten çalıştırıldı ve geçti; gerçek kullanıcı klasörlerinde henüz kullanılmadı.

## Hızlı başlangıç

1. `Öneriler` sekmesinde `Bilgisayarı tara`ya bas (birkaç dakika sürer, hiçbir dosyayı değiştirmez).
2. `Tüm önerilenleri seç`, sonra `İşaretlileri listeye ekle`.
3. `Sıkıştır` sekmesinde yöntemi seç (LZX en çok yer açar) ve `Sıkıştır`a bas.
4. Program Files altındaki klasörler için önce `Yönetici olarak yeniden başlat`.
5. Sonuç `Hafıza` sekmesinde bir rapor olarak durur; istenirse oradan `Seçileni geri aç`.

## Ne yapar

- **Disk durumu:** her sürücünün doluluğu, boş ve toplam alanı; işlem sürerken de yenilenir.
- **Sıkıştır sekmesi:** klasör ya da dosya ekle (sürükleyip bırakmak da olur), `Ölç` ile gerçek
  boyutu ve diskte kapladığı yeri gör, `Sıkıştır` ile küçült, `Geri aç` ile eski haline döndür.
  İlerleme çubuğu, geçen ve kalan süre, o an işlenen dosya ve sonunda sonuç özeti gösterilir.
  `Son sıkıştırma` sütunu her satırın en son ne zaman sıkıştırıldığını yazar.
- **Öneriler sekmesi:** `Bilgisayarı tara` sabit NTFS sürücülerdeki büyük klasörlere bakar ve
  sıkıştırmaya değer olanları tahmini kazançla sıralar. Tahmin, her klasörden boyuta göre seçilen
  40 dosyadan parça okuyup bellekte sıkıştırarak yapılır; hiçbir dosya değiştirilmez. Tahmini
  kazancı 200 MB'ın altında kalan klasörler gösterilmez. `Öneri` sütunu önce kararı söyler;
  karar, klasörün son 14 günde değişen payına bakar, çünkü yazılan dosya kendiliğinden açılır:
  %20'nin altı `Uygun`, %50'nin altı sarıyla `Kısmen` (değişen kısım geri açılır), üstü kırmızıyla
  `Önerilmez` (kazanç kalmaz). Ardından varsa
  `yönetici olarak açınca`, `bir kısmı zaten sıkıştırılmış`. Sıkıştır listesinde duran bir klasör
  önerilerde görünmez; listeden kaldırılırsa geri gelir, sıkıştırılırsa bir sonraki taramaya kadar
  önerilmez. Bir sütun başlığına
  tıklamak listeyi o sütuna göre sıralar, aynı başlığa yeniden tıklamak sırayı çevirir; `Öneri`
  başlığı uygun olanları üste, önerilmeyenleri alta toplar. `Tüm önerilenleri seç`
  bütün `Uygun` satırları işaretler, `Seçimi temizle` işaretleri kaldırır; listenin altında
  işaretlilerin sayısı, boyutu ve tahmini kazancı yazar. İşaretlenenler
  `İşaretlileri listeye ekle` ile Sıkıştır listesine geçer; satırlara taramanın rakamları yazılır,
  yeniden ölçülmezler. `İşaretlileri korunanlara al` ise
  onları Korunanlar'a taşır: önerilerden ve Sıkıştır listesinden çıkarlar, sonraki taramalar da
  onları önermez. Son taramanın sonucu hatırlanır.
- **Hafıza sekmesi:** bu bilgisayarda açılan toplam yer, son sıkıştırmanın tarihi ve yapılan her
  işlem. Her işlem (bir `Sıkıştır` ya da `Geri aç` basışı) kapalı tek satırdır; açılınca kendi
  raporu görünür: diskteki önce ve sonra, dosya sayıları, boş alanın değişimi, yönetici olarak
  çalışıp çalışmadığı, başarısız dosyalar (önce hedefe göre, açılınca dosya dosya, sebebiyle) ve
  hedeflerin her biri. `Seçileni geri aç` seçili hedefi, işlemin başka bir satırı seçiliyse
  işlemin bütün hedeflerini geri açar; `Kaydı sil` aynı şekilde kaydı ve raporunu siler.
  `Geçmişi temizle` onay sorup bütün kayıtları ve raporları siler; liste, Korunanlar ve dosyalar kalır.
- **Gevşeyenler:** bir oyun ya da program güncellenince yazdığı dosyalar sıkışmamış olarak yeniden yazılır;
  `Ölç` bu durumda satıra "gevşemiş: N dosya" yazar. Hafıza sekmesindeki `Gevşeyenleri yeniden sıkıştır`,
  RomRedux'ün en son sıkıştırdığı hedefleri ölçer, gevşemiş olanları söyler ve onayla yeniden sıkıştırır
  (yalnızca açılmış dosyalar işlenir). `Haftada bir kendiliğinden` aynı işi pazar 12:00'de pencere açmadan
  yapar: Windows'ta Görev Zamanlayıcı, Mac'te LaunchAgent, Linux'ta crontab; elle `RomRedux --recompress`.
  Pencere açıkken bu çalışma hiçbir şey yapmaz.
  Raporlardan önce yazılmış kayıtlarda başarısız dosyaların adı ve sebebi yoktur; orada yalnızca
  hangi hedefte kaç dosyanın başarısız olduğu listelenir.
- **Korunanlar sekmesi:** hiçbir işlemin girmediği klasörler. `C:\Windows` ve `WindowsApps` sabittir.

## Yöntemler

| Yöntem | Kazanç | Hız |
|---|---|---|
| LZX | en çok | en yavaş |
| XPRESS16K | orta | orta |
| XPRESS8K | az | hızlı |
| XPRESS4K | en az | en hızlı |

## Bilinmesi gerekenler

- Yalnızca NTFS sürücülerde çalışır; ağ yolları kabul edilmez.
- Sıkıştırılmış bir dosyaya yazılırsa (örneğin bir güncelleme) Windows onu kendiliğinden açar;
  `Gevşeyenleri yeniden sıkıştır` bunları bulur (bkz. Hafıza sekmesi).
- Resim, arşiv gibi zaten sıkıştırılmış türler ve 4 KB'tan küçük dosyalar atlanır.
- Video ve müzik dosyalarına hiç dokunulmaz; `.wav` gibi sıkıştırılmamış ses de buna dahildir.
  `.ts` uzantısı 16 MB'tan büyükse video sayılır, küçükse kaynak kod (TypeScript) sayılıp işlenir.
- Yalnızca bulutta duran dosyalar (indirilmemiş OneDrive dosyaları gibi) atlanır; okumak onları indirirdi.
  Kısayol klasörlerinin (bağlantıların) içine girilmez.
- Tarama `Windows`, `ProgramData\Microsoft`, `AppData\Local\Temp`, `Packages` ve `Microsoft`
  klasörlerini önermez; istenirse elle eklenebilir.
- Başka bir programın açık tuttuğu dosyalar "kullanımda" diye bildirilir, gerisi yapılır. Windows
  sıkıştırırken dosyayı kilitler: o sırada başka bir program ona yazamaz, yazılan bir şey kaybolmaz.
- Seçilen klasörlerin içinden çalışan bir program varsa (örneğin açık bir oyun), `Sıkıştır` ve
  `Geri aç` başlamadan önce adını söyleyip sorar; en çok yeri program kapalıyken açar.
- Program Files gibi korumalı klasörler için uygulamadaki `Yönetici olarak yeniden başlat` düğmesi var.
- `Durdur` güvenlidir: her dosya ya bitmiştir ya da hiç dokunulmamıştır.
- `Duraklat` işi elindeki dosyalar bitince bekletir; `Devam et` kaldığı yerden sürdürür. Duraklatılan süre sayılmaz.
- Alttaki `Tema:` Sistem, Açık ya da Koyu seçer; uygulama yeniden açılınca gelir.
- `Geri aç` başlamadan önce sürücüde yer olup olmadığına bakar (gereken yer + 512 MB); yoksa hiç başlamaz.
- İşlem sürerken uygulama düşük öncelikte çalışır ve iki çekirdeği boş bırakır; bilgisayar kullanılabilir kalır.

## Güncelleme

- Uygulama açılışta bir kez GitHub'daki son sürüme bakar (`api.github.com/repos/hero-999-dev/RomRedux/releases/latest`).
  Bakılamazsa pencerenin altında gri bir not çıkar: bağlantı yoksa "GitHub'a ulaşılamadı", GitHub'ın girişsiz
  soru sınırı (saatte 60) dolmuşsa ne zaman yeniden denenebileceği. `Güncellemeye bak` aynı bakışı elle yapar.
- Yeni sürüm varsa üstte bir şerit çıkar: `Güncelle`, `Sürüm notları` (sürüm sayfasını açar), `Sonra`.
- `Güncelle` onay sorar, bu sistemin paketini indirir ve GitHub'ın verdiği SHA-256 özetiyle denetler; tutmazsa
  hiçbir dosyaya dokunmaz. Sonra dosyaları yerine koyar, yeni sürümü açar ve kendini kapatır. Liste, hafıza
  ve Korunanlar olduğu gibi kalır (onlar `RomRedux-Data\` ya da sistemin veri klasöründedir).
  - Windows: çalışan exe `RomRedux.exe.old` adını alır, yenisi yerine geçer; eski dosya bir sonraki açılışta silinir.
  - macOS: `RomRedux.app` içindeki her dosya önce yanına yazılır, sonra tek adımda eskinin yerine geçer.
  - Linux: `RomRedux` klasöründe aynı şekilde.
- Klasör yazılamıyorsa (Program Files, `/Applications` başka kullanıcınınsa, `/opt`) ya da `app\` gibi
  geliştirici derlemesinden çalışıyorsa indirme sayfası açılır.
- Açılışta uygulama kendi exe'sini sıkıştırır; güncelleme bunun bitmesini bekler, yeni exe'yi de yerine koymadan
  önce sıkıştırır.
- İşlem sürerken güncelleme başlamaz. Uygulamanın internete çıktığı tek yer budur; hiçbir veri gönderilmez
  (istek yalnızca sürüm numarasını taşıyan bir `User-Agent` ile gider).

## Dosyalar

```
RomRedux
├─ app\                    çalışan uygulama
│  ├─ RomRedux.exe         bunu çalıştır (.NET 10 Desktop Runtime ister)
│  ├─ RomRedux.dll         uygulamanın kendisi
│  └─ RomRedux-Data\       her bilgisayara bir klasör (depoda yok, ilk açılışta oluşur)
│     └─ <bilgisayar adı>\ memory.json (hafıza) ve reports\ (her işlemin raporu)
├─ src\                    kaynak, C# WinForms
│  ├─ Program.cs           giriş: güncelleme sonrası, --recompress, görev çubuğu kimliği, pencere
│  ├─ MainForm.cs          pencere: dört sekme, işlemler, rapor ağacı
│  ├─ Engine.cs            motor: ölç, sıkıştır, geri aç, bilgisayarı tara
│  ├─ Native.cs            Windows çağrıları (WOF)
│  ├─ Store.cs             hafıza dosyası, rapor dosyası, sayı biçimleri
│  ├─ DiskPanel.cs         disk çubukları
│  ├─ Update.cs            GitHub'dan güncelleme (Windows, Mac ve Linux ortak)
│  ├─ Lang.cs              pencerenin dili: lang\xx.json tabloları (Windows, Mac ve Linux ortak)
│  ├─ Recompress.cs        gevşeyen hedefler, --recompress ve haftalık görev (ortak)
│  └─ RomRedux.ico         simge, piksel bir küp
├─ cross\                  macOS ve Linux: Avalonia penceresi, MacNative, LinuxNative, öz-test
├─ tests\Test-Engine.ps1   motoru ve pencereyi geçici bir klasörde dener
├─ tools\Make-Icon.ps1     küpü çizer ve src\RomRedux.ico dosyasını yazar
├─ tools\Scan.ps1          bilgisayar taramasını pencere olmadan çalıştırır
├─ tools\package_cross.py  dört Mac ve Linux paketini üretir
├─ lang\                  çeviri tabloları: anahtar Türkçe metin, değer çevirisi; keys.json bütün anahtarlar
├─ tools\lang_keys.py     anahtarları koddan çıkarır, eksik ve bozuk ({0}, satır sonu) çevirileri listeler
├─ tools\build_web.py     RomRedux.html'den Vercel sayfasını (web\index.html) yazar
├─ vercel.json             Vercel: build_web.py çalışır, yalnızca web\ yayımlanır (.md dosyaları değil)
└─ RomRedux.html, README.md, README.tr.md, PROMPT.md, HANDOVER.md, TEST.md, LOG.md, MAC.md, MAC.tr.md
```

## Hafıza dosyaları

`app\RomRedux-Data\<bilgisayar adı>\memory.json` (exe'nin yanına yazılamıyorsa
`%LocalAppData%\RomRedux\memory.json`). 0.3.0'dan önceki sürümler hafızayı doğrudan exe'nin yanına
yazıyordu; o dosya raporlarıyla birlikte onu ilk açan bilgisayarın klasörüne taşınır:

| Alan | Ne tutar |
|---|---|
| `Algorithm` | Seçili yöntem (`Lzx`, `Xpress16K`, `Xpress8K`, `Xpress4K`). |
| `Targets` | Sıkıştır listesindeki yollar. |
| `Excluded` | Korunanlar'a eklenen yollar. |
| `History` | Her işlemin her hedefi için bir satır: zaman, işlem, yol, yöntem, önce ve sonra (bayt), dosya sayıları, süre, yarıda kalıp kalmadığı ve işlemin adı (`Run`). |
| `ScanDate`, `Suggestions` | Son taramanın tarihi ve bulduğu adaylar. |

Okunamayan bir hafıza dosyası silinmez: `memory.json.bad` olarak saklanır ve boş bir hafızayla başlanır.

`app\reports\<işlem>.txt`, işlem adı `yyyyMMdd-HHmmss-compress` ya da `-decompress`. Sekmeyle ayrılmış,
satır başına bir bilgi:

```
admin   1
free    C:\    <önceki boş bayt>    <sonraki boş bayt>
target  <hedef klasör>
fail    <sebep>    <dosya yolu>
```

Uygulama açıkken `memory.json` elle değiştirilmez: uygulama durumu bellekte tutar ve dosyanın üstüne yazar.

## Derleme

.NET 10 SDK ister. Uygulama kapalıyken, depo klasöründe:

```
dotnet publish src\RomRedux.csproj -c Release -o app
pwsh -File tests\Test-Engine.ps1
```

Uygulama açıksa önce başka bir klasöre derlenir, test o derlemeyle çalıştırılır ve dosyalar uygulama
kapanınca `app\` içine kopyalanır:

```
dotnet publish src\RomRedux.csproj -c Release -o $env:TEMP\romredux-stage
pwsh -File tests\Test-Engine.ps1 -Dll $env:TEMP\romredux-stage\RomRedux.dll
```

Sürümdeki tek dosyalık exe (.NET içinde):

```
dotnet publish src\RomRedux.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o <klasör>
```

Simge değişecekse: `pwsh -File tools\Make-Icon.ps1`, ardından yeniden derle; Mac ve Linux simgesi için
`pwsh -File tools\Make-Icon.ps1 -Preview cross\RomRedux.png`.

## Test

`pwsh -File tests\Test-Engine.ps1` — ayrıntısı `TEST.md` içinde. Yalnızca `%TEMP%\romredux-test`
klasörüne dokunur ve "All checks passed." ile biter. Mac ve Linux'ta `RomRedux --selftest`.

## Gizlilik

Depoda bu bilgisayara ait hiçbir şey yoktur: `app\RomRedux-Data\` (eski `app\memory.json`, `app\reports\`) ve derleme artıkları
(`src\bin`, `src\obj`) `.gitignore` ile dışarıda tutulur. Uygulama yalnızca GitHub'daki son sürüme
bakmak ve onayla güncellemeyi indirmek için internete çıkar, hiçbir yere veri göndermez; yazdığı tek yer
kendi hafıza ve rapor dosyalarıdır (güncellemede kendi program dosyaları).
