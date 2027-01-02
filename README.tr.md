<table>
<tr>
<td width="120"><img src="cross/RomRedux.png" alt="" width="96"></td>
<td><h1>RomRedux</h1><b>Oyunlarını ve programlarını bulundukları yerde küçültüp diskinde gigabaytlarca yer aç, hepsini eskisi gibi kullanmaya devam et.</b></td>
</tr>
</table>

[![indirme](https://img.shields.io/github/downloads/hero-999-dev/RomRedux/total?style=flat-square&label=indirme)](https://github.com/hero-999-dev/RomRedux/releases)
[![yıldız](https://img.shields.io/github/stars/hero-999-dev/RomRedux?style=flat-square&label=y%C4%B1ld%C4%B1z)](https://github.com/hero-999-dev/RomRedux/stargazers)
[![sürüm](https://img.shields.io/github/v/release/hero-999-dev/RomRedux?style=flat-square&label=s%C3%BCr%C3%BCm)](https://github.com/hero-999-dev/RomRedux/releases/latest)
![Windows · macOS · Linux](https://img.shields.io/badge/Windows%20%C2%B7%20macOS%20%C2%B7%20Linux-175ed0?style=flat-square)
[![Geliştiriciyi destekle](https://img.shields.io/badge/Geli%C5%9Ftiriciyi%20destekle-ffdd00?style=flat-square&logo=buymeacoffee&logoColor=000000)](https://buymeacoffee.com/hero999)

[**Son sürümü indir**](https://github.com/hero-999-dev/RomRedux/releases/latest) ·
[Sekiz dilde web kılavuzu](https://hero-999-dev.github.io/RomRedux/?lang=tr) · [English](README.md)

![Sıkıştır sekmesi: altı klasör, boyutları ve her yöntemin tahmini kazancı](docs/images/compress-tr.png)

## Ne yapar?

- **Yeri bulur:** Sürücülerini tarar, sıkıştırmaya değer klasörleri tahmini kazançlarıyla listeler.
- **Başlamadan gösterir:** Her yöntemin ne kadar yer açacağını görürsün. `Sıkıştır` düğmesine basmadan hiçbir şey değişmez.
- **Her şeyi yerinde bırakır:** Arşiv oluşturmaz, bir şeyi elle açman gerekmez. Oyunların ve programların aynı klasörden açılır.
- **Hatırlar:** Açtığın yeri grafikte gösterir. **Ne geri doldu?** hangi klasörlerin büyüdüğünü söyler.
- **Geri alır:** `Geri aç` dosyaları istediğin zaman normal hâline döndürür.

## Ne kadar yer açar?

**RomRedux 400 GB’lık bir diskte 69,9 GB yer açtı.** Bu, bütün diskin %17’si. Hiçbir dosya silinmedi.

| Tek bir Windows bilgisayarda ölçüldü | |
|---|---|
| Diskin boyutu | 400,7 GB |
| Sıkıştırılan | 85 klasör, toplam 139,4 GB |
| **Açılan yer** | **69,9 GB**, bu klasörlerin kapladığı yerin yaklaşık yarısı |
| Süre | Toplam 2 saat 4 dakika |

Üç adımda yapıldı:

| Adım | Açılan yer |
|---|---|
| 1. İlk 7 klasör | 16,1 GB |
| 2. Bu 7’si dahil 85 klasörün hepsi | 41,6 GB |
| 3. Aynı klasörler, bu kez yönetici olarak | 12,2 GB |
| **Toplam** | **69,9 GB** |

3. adım, `Program Files` içinde Windows’un yalnızca yöneticiye değiştirttiği dosyalara da ulaştı.

Sonuç klasörlerinde ne olduğuna bağlıdır, sende farklı çıkar. Programlar, birçok oyun ve proje dosyaları genellikle iyi küçülür. Videolar, resimler ve arşivler zaten
sıkıştırılmış olduğu için RomRedux onları atlar.

## Hangi dosyaları sıkıştırır, hangilerini sıkıştırmaz?

RomRedux bütün diski değil, yalnızca seçtiğin klasörleri işler. O klasörlerde de küçülmeyecek dosyaları olduğu gibi bırakır.

| ✓ Sıkıştırır | Örnekler |
|---|---|
| Programlar | `.exe` `.dll` `.so` |
| Yazı, kayıt ve kod dosyaları | `.txt` `.log` `.json` `.xml` `.js` `.cs` |
| Sıkıştırılmamış oyun ve resim dosyaları | `.bmp` `.tga` `.dds` `.tif` |

Aşağıdaki tabloda olmayan diğer türler de sıkıştırılır. Belgeler gibi bazıları az küçülür.

| ✕ Sıkıştırmaz | Örnekler |
|---|---|
| Videolar | `.mp4` `.mkv` `.avi` `.mov` `.webm` |
| Müzik ve ses | `.mp3` `.flac` `.wav` `.ogg` `.m4a` |
| Fotoğraflar | `.jpg` `.png` `.gif` `.webp` `.heic` |
| Arşivler | `.zip` `.rar` `.7z` `.gz` `.zst` |

Bunlara da dokunmaz: 4 KiB veya daha küçük dosyalar, yalnızca bulutta duran dosyalar, sistem klasörleri ve Korunanlar listesindekiler.

Yukarıdaki örnekte 400 GB’ın 139,4 GB’ı bu yüzden işlendi. Kalanı boş alan, sistem dosyaları, atlanan türler ve seçilmeyen klasörlerdi.

## Nasıl çalışır?

İşletim sisteminin kendi sıkıştırmasını kullanır. Dosyalar diskte daha az yer kaplar; bir program okuduğunda
sistem onları bellekte açar. Bu yüzden her program dosyaları açmaya devam edebilir.

1. **Tara** ya da klasörleri kendin ekle.
2. **Karşılaştır:** Tahmini kazançlara bakıp yöntemi seç. LZX en çok yeri açar, XPRESS4K en hızlısıdır.
3. **Sıkıştır.** İstediğin an duraklatabilir ya da durdurabilirsin.

Bir program ya da güncelleme dosyayı yeniden yazarsa o dosya normal boyutuna döner. RomRedux bunu sana
haber verebilir, klasörü yeniden sıkıştırabilirsin.

## Ekran görüntüleri

| Öneriler | Hafıza, koyu tema |
|---|---|
| ![Öneriler sekmesi: tahmini kazanca göre sıralı klasörler](docs/images/suggestions-tr.png) | ![Hafıza sekmesi: toplam kazanç grafiği ve geçmiş işlemler](docs/images/history-tr.png) |

Görüntüler Windows sürümünden, klasörler ve sayılar örnektir.

## Sistemler ve diller

Bu depodaki kaynak kod **0.7.10** sürümüne ait. İndirme bağlantısı yayımlanan son sürümü açar.

Windows’ta NTFS üzerinde WOF (`compact /exe` ile aynı yöntem), Mac’te Apple Silicon ve Intel
için APFS, Linux’ta x64 ve ARM64 için Btrfs kullanılır. Dosya koruması ve kurulum için
[macOS ve Linux bölümüne](#macos-ve-linux) bak.

Pencere sekiz dilde: Türkçe, English, Deutsch, Français, Italiano, Español, Polski, Português. İlk açılışta
sistemin dili seçilir (listede yoksa English); `Ayarlar` sekmesindeki `Dil` kutusu değiştirir ve seçimi hafızada
tutar. Rapor dosyaları her dilde Türkçe yazılır.

## Belgeler

| Dosya | İçinde ne var |
|---|---|
| `README.tr.md` | Bu dosya: kurulum, kullanım, kurallar, dosyalar, derleme. `README.md` İngilizcesi; GitHub'da o görünür. |
| [RomRedux-Guide.html](RomRedux-Guide.html) | [Web kılavuzunun](https://hero-999-dev.github.io/RomRedux/?lang=tr) dosyası. Kurulum, etkileşimli örnekler ve sorun giderme için sekiz dilde kullanıcı kılavuzu. Tek dosyayı indirip tarayıcıda açabilirsin. |
| `RomRedux.html` | Projenin görsel anlatımı: zihin haritaları, akışlar, pencerenin krokisi. Tarayıcıda çift tıkla açılır, internet istemez. |

## Kurulum (başka bir bilgisayara)

Gerekenler: 64 bit Windows 10 ya da 11, NTFS bir sürücü. GitHub'daki sürümün iki indirmesi de .NET 10'u içinde taşır:

- **`RomRedux-Setup.exe`** RomRedux'u yalnızca senin hesabına kurar, yönetici hakkı istemez. Başlat menüsüne ve Windows'un
  yüklü uygulamalar listesine ekler; oradan kaldırabilirsin. Masaüstüne kısayol isteyip istemediğini sorar.
- **`RomRedux-Windows.zip`** kurulum istemez: yazabildiğin bir klasöre çıkar ve `RomRedux.exe`yi çalıştır.

İkisi de uygulamanın içinden güncellenir. ZIP kopyası, güncellemeden sonra bir kez kurulu sürüme geçmek isteyip istemediğini
sorar. Kabul edersen program listeleri, geçmişi ve raporlarıyla taşınır, eski kopya silinir; kendi dosyaların kalır. Aynısını
sonra **Ayarlar → Bilgisayara kur** ile de yapabilirsin. Harici diskteki kopya olduğu gibi kalır.

Depodaki `app\` ise .NET 10 Desktop Runtime ister:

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
- İlk açılışta kısa bir tur kendiliğinden gelir.
- Kaldırmak için `Ayarlar`daki `RomRedux’u kaldır` düğmesini, kurulumla yüklediysen Windows'un yüklü uygulamalar listesini kullan; Windows'ta exe'nin yanındaki
  `Uninstall RomRedux.cmd`, Linux'ta `./uninstall.sh` aynı işi yapar. Önce sorar; sonra programı, ayarları, geçmişi,
  raporları, otomatik tekrarı, arka plan başlatmasını ve kısayolları siler. Klasördeki kendi dosyalarına dokunmaz.
  Sıkıştırılmış dosyalar öyle kalır ve RomRedux olmadan da açılır; eski hallerine dönsünler istersen önce `Geri aç`.
- Her bilgisayarın kendi hafızası olur: exe'nin yanında `RomRedux-Data\<bilgisayar adı>\` klasörü ilk
  açılışta oluşur ve depoya girmez. Aynı kopya (örneğin bir flash bellekte) birkaç bilgisayarda
  açılırsa her biri kendi klasörünü kullanır; listeler, geçmişler ve raporlar karışmaz.
- Kurulum dosyası da exe de imzalı değildir. Windows ilk açılışta "Windows kişisel bilgisayarınızı
  korudu" diyebilir (`Ek bilgi > Yine de çalıştır`); davranışa bakan bir güvenlik programı da
  durdurabilir.
- Depodaki `app\` klasörü kaynakla aynı sürümden derlenmiştir; istersen kendin de derleyebilirsin
  (aşağıda `Derleme`).

## macOS ve Linux

Windows'ta `python tools/package_cross.py <klasör>` komutuyla dört paketi üretebilirsin.
.NET 10 SDK ve [Mac imza aracı](#sürüm-arşivlerini-hazırlama) gerekir.

| Paket | Nerede çalışır |
|---|---|
| `RomRedux-macOS-AppleSilicon-App.tar.gz` | M1 ve sonrası Mac'ler |
| `RomRedux-macOS-Intel-App.tar.gz` | Intel Mac'ler |
| `RomRedux-Linux-x64.tar.gz` | Sıradan Linux bilgisayarlar |
| `RomRedux-Linux-arm64.tar.gz` | ARM Linux (Raspberry Pi 4/5 64 bit, ARM dizüstüler) |

Her paketin içinde `OKU-BENI.txt` (Türkçe) ve `README.txt` (İngilizce) adım adım kurulumu anlatır. Kısaca:

- **Mac (APFS).** `RomRedux.app`'i Uygulamalar'a taşı. Paketteki ücretsiz ad hoc imza
  paket bütünlüğünü denetler. Apple Developer ID imzası ve noter onayı yok. macOS ilk açılışı engelleyebilir.
  İndirdiğin paketi resmî sürüm sayfasındaki `SHA256SUMS.txt` ile karşılaştır. macOS uyarı verirse
  [Apple'ın açıklamasını](https://support.apple.com/tr-tr/102445) oku. Hasarlı veya zararlı olarak
  işaretlenen bir uygulamayı açma.
- **Mac’te 0.6.1’den geçiş.** **Güncellemeye bak** düğmesini kullan.
  Sorulduğunda resmî GitHub sayfasını açıp işlemcine uygun `-App.tar.gz` dosyasını indir. Devam
  eden işlemin bitmesini bekle ve RomRedux’u kapat. Finder’da eski uygulamayı ayrı bir klasöre taşı.
  Yeni uygulamayı bir bütün olarak kur. Klasörleri birleştirme ve yeni kopyayı doğrulayana kadar
  eski kopyayı sakla. `~/Library/Application Support/RomRedux` klasörünü olduğu yerde bırak.
  0.6.2’den sonraki GitHub güncellemelerini uygulama içinden alabilirsin.
- **Linux:** `tar xzf …`, `cd RomRedux`, `./RomRedux`. Yalnızca Btrfs (ext4 ve xfs dosya sıkıştırması
  bilmez). Sistem klasörleri için `sudo -E ./RomRedux`.
- **İlk iş öz-test:** `RomRedux --selftest`. Ana klasörde kendi yazdığı dosyalarla sıkıştırır, geri açar,
  her baytı, tarihleri ve izinleri denetler; `SONUÇ: hepsi tuttu.` yazmazsa gerçek klasörlerde kullanma.

Farklar: yöntemler Mac'te LZFSE, ZLIB ve LZVN; Linux'ta Zstd (Linux 6.15 ve sonrasında 1–15 seviye), Zlib, LZO. Dosya yerinde değiştirilmez; sıkışmış hali
yanına yazılır, bayt bayt karşılaştırılır, tek adımda yer değiştirir (Linux'ta sıkıştırmayı çekirdek
yerinde yapar). Linux'ta boyutlar yaklaşıktır (`≈`). "Yönetici olarak aç" yerine `sudo`.
Hafıza: Mac'te `~/Library/Application Support/RomRedux/`, Linux'ta `~/.local/share/RomRedux/`.
19.12.2026'da pencere ve öz-test kontrolleri Apple Silicon ve Intel Mac (APFS) ile Ubuntu x64 ve ARM64
(Btrfs) sanal makinelerinde geçici örneklerle tamamlandı. Intel Mac ilk denemede bir dosya
için “kullanımda” uyarısı verdi; tekrar ve kurtarma testleri iki sistemde de geçti. 24.12.2026'da 0.6.3 kodu,
üç Mac yöntemiyle birlikte, iki Mac türünde ve Linux x64 ile ARM64'te geçti.
02.01.2027'de yayımlanan 0.7.10 paketleri aynı dört sistemde öz testten geçti; RomRedux'u kaldırınca
kendisinden geriye bir şey kalmadı.

## Hızlı başlangıç

1. `Klasör ekle` veya `Dosya ekle` ile başla. Dosya ve klasörleri pencerenin ortasına da sürükleyebilirsin.
2. İşlem yapacağın satırların kutularını işaretle. Düğmelerin yanında işaretli satır sayısını, toplam boyutu
   ve tahmini kazancı görürsün. Bir satıra tıklamak, o satırı listeden kaldırmak için seçer.
   Artık bilgisayarda olmayan öğeler soluk durur, `Bulunamadı` yazar ve sayılmaz. Sürücüleri geri gelince yeniden
   sayılırlar; `Bulunamayanları kaldır` onları listeden çıkarır.
3. Düğmelerin üstünde bütün yöntemler yan yana, işaretli öğeler için tahmini boyutu ve kazancıyla durur. Açılışta hiçbiri işaretli değildir. Birini seçip
   `Sıkıştır`a bastığında işlem başlar. İki veya daha çok hedefte önce onay istenir; soruda toplam boyut ve
   tahmini kazanç, ölçülmeyen hedef varsa bunun uyarısı bulunur. Windows'ta Program Files
   altındaki klasörler için önce `Listeden kaldır`ın yanındaki `Yönetici olarak aç: korumalı klasörler için` düğmesini kullanabilirsin.
4. Sonucu `Hafıza` sekmesinde incele. Gerekirse orada kayda sağ tıklayıp `Seçileni geri aç` ile işlemi geri al.

Nereden başlayacağına karar vermek için `Öneriler` sekmesinde `Bilgisayarı tara`ya bas.
Önerileri incele ve `İşaretlileri listeye ekle` ile seçtiklerini aktar.

### Seçim özeti

Yeni bir klasör ya da dosya eklediğinde RomRedux dosyaları değiştirmeden ölçüm yapar. Sonraki
açılışlarda varsa önceki değerleri ölçüm tarihiyle gösterir. Değişiklikleri görmek için `Ölç`e bas.
Kayıtlı yerel hedeflerin her açılışta yeniden kontrol edilmesi için **Ayarlar** sekmesindeki `Açılışta ölç`
kutusunu işaretle. Bu ayar başlangıçta kapalıdır. `Durdur` ile ölçümü kesebilirsin.

RomRedux yerel profilde en fazla 512 ölçüm özetini yedi gün saklar. Yeniden ölçerken önce koruma
kurallarını ve dosyaların güncel bilgilerini kontrol eder. Eşleşme varsa önceki tahmini kullanır,
değişiklik varsa yeniden örnek alır. Sıkıştırma, geri açma ve otomatik tekrar her seferinde dosyaları
yeniden denetler. Önbelleğe örnek içerik veya klasördeki dosyaların listesi yazılmaz.


Toplam boyut, korunan klasörler hariç dosyaların sıkıştırma öncesi boyutudur. Üst klasör ve alt
klasörü birlikte işaretlersen içerikleri bir kez sayılır ve işlenir. Bir alt klasörün işlem
dışında kalması için onu `Korunanlar` listesine ekle.

`Diskte`, işaretli dosyaların gerçekten kapladığı yerdir. Altındaki satır sürücünün tamamını işaretliler,
korunan, diğer ve boş diye böler. İşaretliler bu satırda diskteki yerleriyle sayılır.

`Tahmini kazanç` bundan sonra açılabilecek alanı gösterir. RomRedux her hedefte en fazla
40 uygun dosyadan 256 KiB'lık parçalar okur. Büyük dosyalar daha sık seçilir ve her örnek, temsil
ettiği bayt kadar ağırlık taşır. Böylece çok sayıda küçük dosya tek bir büyük dosyanın önüne
geçemez, tersi de olmaz. Hedefin büyük bölümünü tutan bir dosya en çok 16 ayrı yerinden okunur.
Aynı örnekleri bellekte tüm yöntemlerle değerlendirir. Yöntemi değiştirdiğinde seçim toplamı ve Öneriler sekmesindeki tahminler
örnekler yeniden okunmadan güncellenir. Eski bir taramada yöntem bilgisi eksikse yeniden
tara veya seçtiğin klasörler için **Ölç** düğmesini kullan. Eksik ölçümde kısmi kazanç gösterilmez.

Windows'ta XPRESS için 4, 8 ve 16 KiB, LZX'in yaklaşık hesabı için 32 KiB bloklar kullanılır.
Mac'te LZFSE, ZLIB ve LZVN değerlendirilir. Linux'ta Zstd, Zlib ve LZO değerlendirilir. İsteğe bağlı Zstd veya
LZO kitaplığı yoksa o yöntem için yaklaşık hesap yapılır. İçerik, blokların diskteki yerleşimi
ve dosya sisteminin kullandığı ek alan sonucu etkiler. İki yöntem aynı tahmini verebilir.

## Ne yapar

- **Disk durumu:** her sürücünün doluluğu, boş ve toplam alanı; işlem sürerken de yenilenir.
- **Sıkıştır sekmesi:** klasör ya da dosya ekle (sürükleyip bırakmak da olur), `Ölç` ile gerçek
  boyutu ve diskte kapladığı yeri gör, `Sıkıştır` ile küçült, `Geri aç` ile eski haline döndür.
  İlerleme çubuğu, geçen ve kalan süre, o an işlenen dosya ve sonunda sonuç özeti gösterilir.
  `Son sıkıştırma` sütunu her satırın en son ne zaman sıkıştırıldığını gösterir.
  Windows’ta başlıklar arasındaki ayraçları sürükleyerek sütunları ayarlayabilirsin.
  Sıkıştır ve Öneriler tablolarında sağ dış kenar sabit kalır. Pencere genişliğini
  değiştirdiğinde sütunlar yeni alana uyum sağlar.
- **Öneriler sekmesi:** `Bilgisayarı tara` büyük klasörlere bakar ve
  sıkıştırmaya değer olanları tahmini kazançla sıralar. Windows’ta taranacak diskleri pencerenin üstünden
  işaretlersin; seçimin hatırlanır. NTFS diskler, harici olanlar da, işaretli başlar; taktığın disk birkaç saniyede görünür.
  NTFS olmayan disk işaretlenemez ve nedenini yazar. Tarama bitince hangi disklere bakıldığı ve
  her birinde kaç öneri bulunduğu yazar. Örneklemede büyük dosyalara daha çok
  ağırlık verilir. Dosyalar değişmez. En az bir yöntemle 200 MiB kazanç bekleniyorsa klasör
  listelenir. Seçili yöntemle hiç kazanç beklenmeyenler otomatik işaretlenmez. `Öneri` sütunundaki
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
- **İlerleme** satırı işlenen yolu, dosya sayısını, veri miktarını, hızı ve geçen süreyi gösterir.
  Yeterli ilerleme olduğunda tahmini kalan süre belirir. Duraklama süresi hesaba katılmaz.
- **Kazanç grafiği** için Hafıza sekmesinde `Toplam kazanç` ya da `İşlem başına değişim` görünümünü seç.
  İkincisinde her işlem bir sütundur; işlem yapılmayan günler yer kaplamaz.
  Son 7, 30 veya 90 günü ya da tüm geçmişi inceleyebilirsin. Değerleri görmek için fareyi grafiğin
  üzerine getir veya ok tuşlarını kullan. `Home` ilk, `End` son noktayı seçer. Geri açtığın dosyalar
  net kazancı azaltır. Grafik sakladığın işlem kayıtlarına dayanır ve kayıt silince güncellenir.
  Diskteki anlık boş alanı üstteki çubukta görebilirsin.
- **Hafıza sekmesinde** kayıtlı işlemlerin net kazancı, son sıkıştırmanın tarihi ve yapılan her
  işlem gösterilir. Her işlem (bir `Sıkıştır` ya da `Geri aç` basışı) kapalı tek satırdır; açılınca kendi
  raporu görünür: diskteki önce ve sonra, dosya sayıları, boş alanın değişimi, yönetici olarak
  çalışıp çalışmadığı, başarısız dosyalar (önce hedefe göre, açılınca dosya dosya, sebebiyle) ve
  hedeflerin her biri. Sağ tık menüsündeki `Seçileni geri aç` seçili hedefi, işlemin başka bir satırı seçiliyse
  işlemin bütün hedeflerini geri açar. `Kaydı sil` seçili kaydı, `Geçmişi temizle` onaydan sonra tüm kayıtları kaldırır.
  Bir raporu ancak son kaydı kaldırıldığında ve klasör, dosya kimliği ve içerik özeti eşleştiğinde siler.
  Eski sürümlerin doğrulanamayan raporları, değiştirdiğin dosyalar ve kişisel notlar yerinde kalır.
  Çok eski kayıtlarda her hedef için yalnızca başarısız dosya sayısı bulunur.
- **Hafıza → Ne geri doldu?** sıkıştırarak kazandığın yerin durup durmadığını söyler. Son tamamlanmış sıkıştırmadan
  beri ne kadar yerin geri dolduğunu, küçülen klasörlerin boşalttığını düşerek yazar; büyüyen klasörleri en çok büyüyenden başlayarak listeler.
  Yalnızca bakar. Aynı penceredeki **Yeniden sıkıştır** yeniden ölçer ve bir şey yazmadan önce sorar.
  Sonuç saklanır, sonraki basışta tarihiyle hemen açılır. **Değişenleri kontrol et** yalnızca o zamandan beri değişen
  klasörlere, **Baştan tara** bütün listeye bakar.
  **Ayrıntılar** bütün karşılaştırmayı gösterir; içindeki arama raporu bellekte süzer.
  İlerleme, **Durdur** ve kısa cevap Hafıza sekmesinde kalır.
  Geçerli korumaları uygular, yalnızca dosya üst verilerini ölçer, iç içe klasörleri bir kez sayar.
  Başlangıç kaydı yeterliyse Ayrıntılar dosya boyutlarını, diskte kaplanan yeri ve tasarruf değişimini ayrı gösterir.
  Örneğin dosyaların toplamı 2 MiB, diskteki boyut 3 MiB arttıysa tasarruf 1 MiB azalmıştır.
  Btrfs’te dosya boyutları ve sayıları gösterilir. Düzenlenen bir dosya hem sıkıştırılmış hem de
  sıkıştırılmamış bloklar içerebilir ve hâlâ sıkıştırılmış görünebilir. Blokları incelemek için
  [compsize](https://github.com/kilobyte/compsize) kullanılabilir. Eski kayıtlarda bazı ölçümler
  eksiktir. Koruma kapsamı değişirse veya klasör değiştirilirse karşılaştırma yapılamayabilir.
- **Ayarlar → Arka planda çalış** başlangıçta kapalıdır. Açarsan RomRedux oturum açılınca penceresiz
  başlar, pencereyi X ile kapatınca da saatin yanındaki simgede açık kalır. Açık pencereyle aynı kurallara uyar, bir şey bulursa bildirir, kendiliğinden
  sıkıştırmaz. Simgenin menüsünde **RomRedux’u aç** ve **Çıkış** var. Yönetici yetkisi olmadan çalışır.
  Bazı Linux masaüstleri bu simgeyi göstermez; `notify-send` varsa bildirim yine gelir.
  0.7.5’e kadar bunlar iki ayrı ayardı; biri açıksa yeni ayar açık gelir.
- **Ayarlar → Sağ tık menüsüne ekle** (Windows), Dosya Gezgini’nde klasörlerin menüsüne **RomRedux ile sıkıştır**
  satırını koyar. RomRedux bunu ilk açılışta bir kez sorar. Windows 11’de satır **Diğer seçenekleri göster**in altındadır.
  RomRedux klasörü ölçer; zaten sıkıştırılmışsa söyler, bir kısmı sıkıştırılmamış duruyorsa ne kadar olduğunu, değilse ne kadar
  yer açılacağını yazar. Sormadan sıkıştırmaz. İş sürerken gönderdiğin klasörler sıraya girer, teker teker yanıtlanır. RomRedux’u kaldırınca satır da silinir.
- **Ayarlar → Boştayken öner** başlangıçta açıktır. RomRedux açıkken 30 dakika giriş olmazsa
  listende duran, daha önce sıkıştırdığın yerel klasörlerin dosya bilgilerini kontrol eder.
  Bilgisayarı kullanmaya başladığında otomatik kontrolü durdurur. Boşta kalma süresi
  okunamazsa bekler. Otomatik tekrarı açmaz ve kendi kendine sıkıştırma başlatmaz.
  Windows ve Mac’te ölçülen tasarruf azalmışsa uygun adayları arar. Btrfs’te bunun yerine dosya sayılarına bakar:
  sıkıştırılmış dosyalar azalmış, sıkıştırılmamışlar artmış olmalıdır.
  Önermeden önce o klasördeki sıkıştırılmamış dosyalardan örnek okur ve yeniden sıkıştırmanın ne kazandıracağını
  tahmin eder. Kazanç yok denecek kadar azsa, örneğin eski dosyaların yerine videolar geldiyse, önermez.
  Sınır sağ tık menüsündekiyle aynıdır: klasörün %1’i, en az 1 MB, en çok 100 MB.
  Dosyalar kullanımda olduğu için okunamazsa da önermez; sonraki bir kontrolde yeniden bakar.
  Tek başına veri eklemek veya silmek öneri oluşturmaz. Birden çok değişiklik aynı
  belirtiyi verebilir. Öneri, alanın neden azaldığını kesin olarak göstermez.
  Eski bir kayıt eksikse ilk tam ölçüm sonraki karşılaştırmalar için yerel bir özet oluşturur.
  **İncele** ile listeyi yenile, istediğin klasörleri işaretle ve **Yeniden sıkıştır** ile onayla.
  Seçtiğin klasörlerde yeni dosyalar da işleme girebilir. Açılacak yer tahminden
  farklı olabilir. **Ertele** 6 saat bekletir; RomRedux’u kapatıp açsan da sürer. Saatin yanındaki simge yalnızca pencereyi açar, öneri orada bir satır olarak bekler. Windows’ta bildirime basınca **Ne geri doldu?** yeniden taramadan, kayıtlı sonuçla açılır. Oradaki **Yeniden sıkıştır** hangi klasörleri istediğini sorar ve yalnızca onlara bakar. Seçeneği kapatarak kontrolleri durdurabilirsin.
- **Ayarlar → Klasörleri izle** (Windows) başlangıçta kapalıdır. Açarsan sıkıştırdığın bir klasör değişince,
  örneğin bir oyun güncellenince, Windows bunu RomRedux’a haber verir. Klasör on dakika değişmez ve bilgisayar beş dakika
  boş kalırsa yalnızca o klasör kontrol edilir; yeniden sıkıştırmaya değerse bildirim gelir. Açınca
  **Arka planda çalış** da açılır; onu kapatırsan izleme de kapanır. Kendiliğinden sıkıştırmaz, güvenle çıkarılabilsinler diye harici diskleri izlemez. Yerel ölçümde
  arka plandaki kopya 20 klasörü izlerken yaklaşık 4 MB özel bellek kullandı.
  Açınca arka plandaki kopya sıkıştırdığın klasörlere bir kez, tek tek ve düşük öncelikle bakar; **Ne geri doldu?** elle
  taramadan hazır olur. RomRedux kapalıyken olan değişiklikler görülmediği için her oturum açılışından sonra yeniden bakar.
  RomRedux penceresi açıkken bekler, sonra kaldığı yerden sürer. Hafıza sekmesi ne kadarının bittiğini ve kaç klasörün değiştiğini yazar.
- Yeniden sıkıştırmayı boştayken çıkan öneri ve otomatik tekrar yapar; kendin başlatmak için **Sıkıştır** düğmesini kullan. Adayların toplamı yeni dosyaları
  ve daha önce atlananları da içerir. Tahmini kazancı görmek için **Ölç** düğmesini kullan.
  Otomatik tekrar **Ayarlar** sekmesindedir: kapalı (başlangıçta), pazar öğlen haftada bir ya da her
  gün öğlen. Windows’ta Görev Zamanlayıcı, Mac’te LaunchAgent, Linux’ta crontab ile çalışır. Elle başlatmak için `RomRedux --recompress` kullan.
  Pencere açıkken otomatik tekrar çalışmaz. İşlem, her dosya ele alındıysa 0, kayıt yapıldı ama
  bir dosya işlenemediyse 2, hiçbir şey yapılamadı ya da kaydedilemediyse 1 koduyla biter.
  Başka bir programın açık tuttuğu ya da işlem sırasında değişen dosya sonraki çalıştırmada
  yeniden denenir: hedef kayıtlı kalır, alan kaybı geçmişi ve boştayken öneri için önceki ölçüm
  başlangıç olmayı sürdürür. Başka bir nedenle reddedilen dosya, hedefi sen yeniden sıkıştırana
  kadar otomatik işlemi durdurur. Küçülmeyen dosya adı olmadan hatırlanır ve değişene ya da
  başka bir yöntem seçilene kadar otomatik işlemlerde atlanır. Elle sıkıştırma her dosyayı dener. Yeniden sıkıştırmaya katılacak hedefi **Sıkıştır**
  sekmesinde elle sıkıştırman gerekir. Kimliği kaydedilmemiş eski hedefler ve aynı yola gelen
  farklı dosya ya da klasörler atlanır. Alt klasörü geri açarsan üst klasör de otomatik
  işlemin dışında kalır. Yeniden dahil etmek için hedefi **Sıkıştır** sekmesinde açıkça
  seçip sıkıştır. Ölçüm bu izni vermez. Geri açtığın dosya veya klasör başka bir hedefe
  taşınsa bile kimliği doğrulanabildiği sürece atlanır. Geçmişten tek bir işlemi kaldırınca,
  eski bir iznin bu içeriğe uygulanmasını önlemek için ad ve yol olmadan nesne kimliği
  saklanabilir. Tüm geçmişi temizlemek bu kimlikleri ve tekrar izinlerini kaldırır.
  Her zaman atlanmasını istediğin klasörleri **Korunanlar** listesinde tut.
  Linux'ta görev listesi güvenilir biçimde okunamazsa değişiklik
  yapılmaz. RomRedux yalnızca bu kurulumun tam görev satırını yönetir.
- **Korunanlar sekmesi:** hiçbir işlemin girmediği klasörler. `C:\Windows` ve `WindowsApps` sabittir.
  Her klasörün yanında diskte kapladığı yer yazar; rakamlar sekme açıkken gelir. `≥` klasörün bir kısmının
  okunamadığını, `–` ölçülecek bir şey olmadığını gösterir. Yalnızca dosya adları ve boyutlar okunur.
  Klasör yolu ve kaydedilebilen dosya sistemi kimliği birlikte korunur. Aynı birimde adı değişen
  klasör ve eski yolu kullanan yeni klasör koruma altında kalır. İkinci sürücü harfi, Linux bağlama
  noktası veya aynı APFS adının farklı yazımı üzerinden de koruma uygulanır.

## Yöntemler

| Yöntem | Kazanç | Hız |
|---|---|---|
| LZX | en çok | en yavaş |
| XPRESS16K | orta | orta |
| XPRESS8K | az | hızlı |
| XPRESS4K | en az | en hızlı |

## Bilinmesi gerekenler

- Yalnızca NTFS sürücülerde çalışır (başka biçimdeki sürücü bunu pencerenin üstünde yazar); ağ yolları kabul edilmez.
- Windows’ta salt okunur aramalar özgün baytları [WOF üzerinden alır](https://learn.microsoft.com/en-us/windows/win32/api/wofapi/nf-wofapi-wofsetfiledatalocation).
  Yerel NTFS testinde dosyayı yazma yetkisiyle açmak, içeriği ve değişiklik zamanı aynı kalsa bile
  sıkıştırmayı kaldırabildi. Arama araçları kendi indekslerini ve önbelleklerini de yazabilir.
  Diğer klasörler ve Geri Dönüşüm Kutusu da diskte yer kaplar. Dosya boyutları ve tarihler bir
  değişikliğe hangi uygulamanın yol açtığını göstermez.
- İlk sıkıştırmada arşivler, sıkıştırılmış resim türleri ve 4 KiB veya daha küçük dosyalar atlanır.
- Sıkıştırma ve geri açma, bilinen ses ve video uzantılarını atlar. Buna `.wav`, `.midi` ve
  `.mxf` de dahildir. RomRedux dosya adına bakar. `.ts` için 16 MiB üzerini video sayar.
  Diğer türleri de korumak için klasörü Korunanlar'a ekle.
- Yalnızca bulutta duran dosyalar (indirilmemiş OneDrive dosyaları gibi) atlanır; okumak onları indirirdi.
  Kısayol klasörlerinin (bağlantıların) içine girilmez. Gizli veya salt okunur işaretli Windows dosyaları
  sıkışabilir. Bir klasörün tamamen işlem dışı kalması için Korunanlar'a ekle.
- `Windows` klasörü elle eklense bile hiç işlenmez. Tarama `ProgramData\Microsoft`, `AppData\Local\Temp`, `Packages` ve `Microsoft`
  klasörlerini önermez; bunlar istenirse elle eklenebilir.
- Windows, Linux ve macOS'ta RomRedux sıkıştırma veya geri açma sırasında kullanımda olduğunu
  algıladığı dosyayı 100, 200, 400 ve 800 ms arayla yeniden kontrol eder. Dosya başına toplam
  bekleme en fazla 1,5 saniyedir. Dosya serbest kalırsa yalnızca aynı ve değişmemiş dosyayla
  devam eder. Kilit sürerse “kullanımda” diye bildirip diğer dosyalara geçer.
  `Durdur` beklemeyi de keser. Erişim izni yoksa yeniden deneme yapılmaz.
- Seçilen klasörlerin içinden çalışan bir program varsa (örneğin açık bir oyun), `Sıkıştır` ve
  `Geri aç` başlamadan önce adını söyleyip sorar; en çok yeri program kapalıyken açar.
- Windows’ta seçilen klasörde DirectStorage kullanan bir oyun varsa (`dstorage.dll`), `Sıkıştır` klasörü adıyla
  gösterir ve başlamadan önce sorar. Böyle bir oyun sıkıştırılınca daha yavaş yüklenebilir, dışarıda bırakman önerilir.
- Program Files gibi korumalı klasörler için `Listeden kaldır`ın yanında `Yönetici olarak aç: korumalı klasörler için` düğmesi var.
- `Durdur` güvenlidir: her dosya ya bitmiştir ya da hiç dokunulmamıştır.
- `Duraklat` işi, ölçümü de, elindeki dosyalar bitince bekletir; `Devam et` kaldığı yerden sürdürür. Duraklatılan süre sayılmaz.
- Windows’ta `Ayarlar` Windows’un ne kadarını silinebilir gösterdiğini yazar. `Windows’ta temizle` Windows’un temizleme sayfasını açar;
  neyin silineceğini orada sen seçersin. Bu değere ve listeye İndirilenler klasörün de girer. RomRedux bu dosyaların hiçbirini silmez.
- `Ayarlar`daki `Rehber` uygulamanın tamamını konu konu anlatır. Yanındaki `Turu başlat` ve ilk ekrandaki
  `Adım adım rehber` nereye basacağını sırayla gösterir.
- `Ayarlar`daki `Tema:` Sistem, Açık ya da Koyu, `Dil:` sekiz dilden birini seçer. İkisi de hemen uygulanır; uygulama yeniden başlamaz.
- Seçilen klasörlerin diskleri üstte görünür. Diğer diskler için listeyi kaydır. Kısaltılmış klasör
  yollarını ve durum açıklamalarını tam okumak için imleci satırın üzerinde beklet.
- Kuyrukta beklerken dosya değişirse RomRedux o dosyayı atlar. Tekrar ölçüp işlemi yeniden başlat.
- Korunan klasöre üst dizindeki bir bağlantı üzerinden ulaşılsa da uygulama bu yolu atlar.
  Önizleme, elle başlatılan işlemler ve haftalık görev aynı kurala uyar. İç içe hedefler bir kez sayılır.
- `Geri aç` her diskte gereken alanı ve 512 MiB güvenlik payını denetler. Mac ve Linux'ta
  asıl dosyalar hâlâ dururken yazılacak geçici kopyalar da hesaba katılır. İki kopyada farklı
  düzenlemeler varsa ikisi de korunur ve pencere dosyaların yerini gösterir.
- İşlem sürerken uygulama düşük öncelikte çalışır ve iki çekirdeği boş bırakır; bilgisayar kullanılabilir kalır.
- **Lisanslar:** RomRedux’un kendisi [MIT lisansıyla](LICENSE) dağıtılır. `Ayarlar`daki `Lisanslar` düğmesi onu ve paketin taşıdığı bileşenlerin lisans
  metinlerini gösterir: her sistemde .NET; macOS ve Linux'ta ayrıca Avalonia, SkiaSharp, HarfBuzzSharp,
  MicroCom, Tmds.DBus ve Inter yazı tipi. Metinler programın içindedir; onlarsız bir kopya olmaz.

## Güncelleme

- Sürüm numarası `Ayarlar` sekmesinin sonundadır. RomRedux açılışta ve `Güncellemeye bak` düğmesine bastığında
  [resmî GitHub sürümlerini](https://github.com/hero-999-dev/RomRedux/releases/latest) denetler.
  GitHub'a ulaşılamazsa veya istek sınırı dolarsa `Ayarlar`da düğmenin altında bilgi verir.
- `Güncelle` onayını alır, ayarları kaydeder ve sistemine uygun paketi indirir. Sürüm, paket boyutu
  ya da GitHub'ın verdiği SHA-256 özeti uyuşmazsa kurulum durur. Klasörlerin, geçmişin ve
  Korunanlar listesi GitHub'a gönderilmez.
- 0.6.2 ile gelen güncelleyici Windows'ta EXE'yi yedek alarak değiştirir. Linux ve macOS'ta
  doğrulanmış uygulama klasörlerinin tamamı tek adımda yer değiştirir. Eski sürüm, yeni pencere
  sürümünü doğrulayana kadar saklanır. Açılış başarısız olursa uygulama önceki sürümü geri yüklemeyi
  dener. Kesinti olursa sonraki başarılı açılışta iki kopyayı doğrulayıp geçici dosyaları temizler.
- Yazma izni yoksa, `app\` gibi bir geliştirici derlemesi kullanıyorsan veya Mac ya da Linux
  uygulama klasörüne ek dosyalar konmuşsa uygulama GitHub indirme sayfasını açmayı önerir.
  Taşınabilir kopyayı taşırken `RomRedux-Data` klasörünü ve kişisel dosyalarını koru.
- Windows paketinde yayıncı imzası, macOS paketinde Developer ID imzası yok. SHA-256 değeriyle
  arşivin GitHub'daki dosyayla aynı olup olmadığını denetleyebilirsin.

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
│  ├─ SelectionPreview.cs  işaretli satırların boyutu ve tahmini kazancı
│  ├─ Native.cs            Windows çağrıları (WOF)
│  ├─ Store.cs             geçmiş, rapor doğrulama ve sayı biçimleri
│  ├─ Profile.cs           ayar kilidi, kayıt ve koruma kopyası
│  ├─ Protection.cs        yol ve dosya sistemi kimlikleri
│  ├─ DiskPanel.cs         disk çubukları ve taranacak disklerin seçimi
│  ├─ FolderWatch.cs       sıkıştırılmış klasörlerdeki değişikliği fark eder (Windows)
│  ├─ Update.cs            GitHub'dan güncelleme (Windows, Mac ve Linux ortak)
│  ├─ Lang.cs              pencerenin dili: lang\xx.json tabloları (Windows, Mac ve Linux ortak)
│  ├─ SpaceReview.cs       güncel ölçümü geçmiş kayıtlarla karşılaştırma (ortak)
│  ├─ ReviewStore.cs       saklanan sonuç ve izlemenin gördükleri (ortak)
│  ├─ IdleSavings.cs       boştayken kontrol, öneri ve onay doğrulaması (ortak)
│  ├─ SessionIdle.cs       işletim sisteminin son girişten beri geçen süre sayacı
│  ├─ Recompress.cs        uygun hedefler, --recompress ve haftalık görev (ortak)
│  └─ RomRedux.ico         simge, piksel bir küp
├─ cross\                  macOS ve Linux: Avalonia penceresi, MacNative, LinuxNative, öz-test
├─ tests\Test-Engine.ps1   motoru ve pencereyi geçici bir klasörde dener
├─ tools\notices.py        programların içine gömülen lisans metinlerini yazar (NOTICES.txt)
├─ tools\winget.py         yayımlanmış bir sürümün winget dosyalarını yazar ve denetler
├─ tools\Make-Icon.ps1     küpü çizer ve src\RomRedux.ico dosyasını yazar
├─ tools\Scan.ps1          bilgisayar taramasını pencere olmadan çalıştırır
├─ tools\package_cross.py  dört Mac ve Linux paketini üretir
├─ lang\                  çeviri tabloları: anahtar Türkçe metin, değer çevirisi; keys.json bütün anahtarlar
├─ tools\lang_keys.py     anahtarları koddan çıkarır, eksik ve bozuk ({0}, satır sonu) çevirileri listeler
├─ tools\build_web.py     RomRedux-Guide.html dosyasını doğrular ve yalnızca web\index.html yazar
├─ .github\workflows\pages.yml  GitHub Pages: build_web.py çalışır, yalnızca web\ yayımlanır
├─ vercel.json             aynı derleme, Vercel için
└─ RomRedux-Guide.html, RomRedux.html, README.md, README.tr.md
```

## Hafıza dosyaları

`app\RomRedux-Data\<bilgisayar adı>\memory.json` (exe'nin yanına yazılamıyorsa
`%LocalAppData%\RomRedux\memory.json`). 0.3.0'dan önceki sürümler hafızayı doğrudan exe'nin yanına
yazıyordu; o dosya raporlarıyla birlikte onu ilk açan bilgisayarın klasörüne taşınır:

| Alan | Ne tutar |
|---|---|
| `Algorithm` | Son seçilen yöntem; Öneriler ve otomatik tekrar bunu kullanır, pencere açılışta hiçbirini işaretlemez (`Lzx`, `Xpress16K`, `Xpress8K`, `Xpress4K`). |
| `Targets` | Sıkıştır listesindeki yollar. |
| `Excluded` | Korunanlar'a eklenen yollar. |
| `ProtectionFormat`, `ReportProofs` | Koruma kayıt biçimi ve yeni raporların kimlikleri ile SHA-256 özetleri. |
| `History` | Her işlemin her hedefi için bir satır: zaman, işlem, yol, yöntem, önce ve sonra (bayt), dosya sayıları, süre, yarıda kalıp kalmadığı ve işlemin adı (`Run`). |
| `History[].LogicalBytes`, `PackedFiles`, `Scope` | Karşılaştırma için boyut, sıkıştırılmış görünen dosya sayısı ve kapsamın özeti. Bu özellik tek tek dosya adlarını saklamaz. Eski kayıtlarda bu alanlar olmayabilir. |
| `ScanDate`, `Suggestions` | Son taramanın tarihi ve bulduğu adaylar. |
| `ScanDisks`, `WatchFolders` | Tarama için seçilen diskler ve sıkıştırılmış klasörlerin izlenip izlenmediği. |
| `SuggestWhenIdle`, `Measurements.Idle` | Boşta kontrol tercihi ve eski kayıtlara ait ilk başarılı ölçüm özetleri. Alt dosya adları veya içerikleri kaydedilmez. |

`memory.json.protection.json` korunan yolların ve klasör kimliklerinin ayrı kopyasıdır.
`review.json` son **Ne geri doldu?** sonucunu, `watching.json` izlemenin gördüklerini, `offers.json` bekleyen önerileri tutar; üçü de silinebilir,
yeni bir tarama onları yeniden yazar.
`memory.json.lock` oturumları sıraya alır ve yarım kalmış koruma değişikliklerini işaretler.
Yedek alırken uygulamayı kapatıp profil klasörünün tamamını birlikte kopyala.

- Kayıt başarısız olursa **Yeniden dene** ile kaydı doğrula. Başarıyı görmeden pencereyi kapatırsan
  özellikle disk tamamen yazmaya kapalıysa son değişiklik kaybolabilir.
- Diğer pencere ayarları değiştirdiyse bu pencereyi kapatıp yeniden aç.
- Hasarlı ayar dosyasını RomRedux `.bad` kopyasıyla saklar. Önceki kopyanın üzerine yazmaz.
  Kullanılabilen korumaları geri getirir ve haftalık çalışmayı da durdurur. **Korunanlar** sekmesinde
  listeyi gözden geçir, eksikleri ekle ve **Listeyi doğrula** ile onayla. Koruma kopyası yalnızca bu
  listeyi içerir. Hedefler ve geçmiş için kendi yedeğini sakla.

Raporlar profil klasörünün altındaki `reports\<işlem>.txt` dosyalarındadır. İşlem adı
`yyyyMMdd-HHmmss-compress` ya da `yyyyMMdd-HHmmss-decompress` ile başlar. Alanları sekme ayırır.

```
admin   1
free    C:\    <önceki boş bayt>    <sonraki boş bayt>
target  <hedef klasör>
fail    <sebep>    <dosya yolu>
```

Eşzamanlı değişiklik algılandığında eski pencere işlem yapmayı ve ayar yazmayı durdurur.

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

Windows’ta NTFS, Python 3.12+, PowerShell 7 ve .NET 10 SDK ile `python tools/test_local.py` çalıştır.
Paket içindeki haftalık işlemi ve güncelleyiciyi de sınamak için `--archive yol/RomRedux-Windows.zip` ekle.
Test kendi geçici klasöründe çalışır ve sonunda bu klasörü kaldırır. Mac ve Linux’ta `RomRedux --selftest`
kullan.

## Sürüm arşivlerini hazırlama

Windows'ta .NET 10, Python 3.11+ ve PowerShell 7 ile temiz kaynak klasöründe
`python tools/package_release.py <boş-çıktı-klasörü>` çalıştır. Windows ve ortak arayüz projelerinin
sürümü aynı olmalı. Komut Windows kurulumunu, beş arşivi ve `SHA256SUMS.txt` dosyasını yerel olarak üretir.
Kurulum (`setup/RomRedux.nsi`) için NSIS 3 gerekir: `makensis` PATH'te olsun ya da yolunu `ROMREDUX_MAKENSIS` değişkenine yaz. Windows ZIP'i
0.6.1'in beklediği `RomRedux/RomRedux.exe` yolunu, Mac ve Linux paketleri sürümle birlikte dosya
özetlerini içeren `RomRedux.files.json` kaydını taşır. Yalnızca iki Mac paketine ad hoc imza uygulanır.
Resmî apple-codesign 0.29.0 Windows x64 programını indir ve yolunu `ROMREDUX_RCODESIGN` değişkenine yaz. Sertifika veya Apple hesabı
gerekmez. Komut hiçbir şey yüklemez ve sürümü yayımlamaz.

## Gizlilik

Ayarlar, hedefler, raporlar ve kurtarma kayıtları bilgisayarında kalır. Mac ve Linux'ta seçilen
dosyanın yanında geçici bir kopya oluşabilir. Kurtarma hangi kopyanın güncel olduğunu doğrulayamazsa
ikisini de saklar. Sürüm kontrolü ve indirme için GitHub'a yapılan isteklerin tarayıcı kimliğinde
uygulamanın sürümü bulunur. Hedef listesi, dosya içerikleri ve geçmiş bu isteklere eklenmez.
