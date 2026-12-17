# MAC — macOS ve Linux sürümü

English: [MAC.md](MAC.md)

macOS'un dosya sıkıştırmasının nasıl çalıştığı, nerede dosya bozulabileceği ve RomRedux'un buna karşı
ne yaptığı; sonda Linux (Btrfs). Kaynaklar: Apple'ın açık kaynak çekirdeğindeki `decmpfs.h`,
`afsctool` aracının kaynak kodu, `getattrlist(2)` kılavuz sayfası, .NET 10 destek listesi.

## 1. macOS'ta şeffaf sıkıştırma nasıl çalışır

Windows'taki WOF'un karşılığı APFS'teki **decmpfs**. Apple sistem dosyalarını zaten böyle sıkıştırıyor;
biçim yıllardır aynı. Windows'tan farkı: **sıkıştırmayı yapan bir sistem çağrısı yok.** Dosyanın
sıkıştırılmış halini uygulamanın kendisi yazar; çekirdek yalnızca okurken açar.

Sıkıştırılmış bir dosya şöyle durur:

| Parça | İçerik |
|---|---|
| Veri bölümü | Boş (0 bayt) |
| `com.apple.decmpfs` ek bilgisi | 16 baytlık başlık: `cmpf` imzası (0x636d7066), sıkıştırma türü, asıl boyut (64 bit). Hepsi little-endian |
| `com.apple.ResourceFork` ek bilgisi | Sıkıştırılmış veri: 64 KB'lık parçalar, başta bir konum tablosu |
| Dosya bayrağı | `UF_COMPRESSED` (0x20) |

Türler: zlib 3/4, LZVN 7/8, **LZFSE 11/12** (tek sayı: veri başlığın içinde, çift sayı: resource fork'ta).
RomRedux **LZFSE** kullanır (Windows'taki LZX'e en yakın oran, macOS 10.11'den beri var).

LZFSE resource fork'u: `n` parça için `n+1` tane 32 bitlik konum; ilki `(n+1)*4` (tablonun hemen
arkası), sonuncusu verinin sonu. Her parça 64 KB'lık bloğun LZFSE çıktısı. Tek parçalı ve sıkışmış hali
3786 baytı geçmeyen dosyalar resource fork'suz, doğrudan başlığın arkasına yazılır (tür 11).

Sınırlar: 2 GB'tan büyük dosya bu biçimle sıkıştırılamaz; sıkışınca küçülmeyen dosya bırakılır.

## 2. Dosya nerede bozulabilir — ve önlemi

`afsctool` dosyayı yerinde değiştiriyor: önce veriyi siliyor, sonra sıkıştırılmış halini yazıyor.
Arada bir şey ters giderse dosyanın tek kopyası bellekte kalıyor; geri okuma denetimi de isteğe bağlı.
RomRedux bunu yapmaz.

**RomRedux'un yolu (her dosya için):**

1. Dosyanın kimliği, boyutu, değişme tarihi not edilir; dosya okunur.
2. Aynı klasörde gizli bir geçici dosya açılır, sıkıştırılmış hali **ona** yazılır. Asıl dosyaya
   dokunulmaz.
3. Geçici dosya çekirdeğin kendisi tarafından açılarak geri okunur, asıl dosyayla **bayt bayt**
   karşılaştırılır. Tek bayt farkta geçici dosya silinir, asıl dosya olduğu gibi kalır, raporda
   "doğrulanamadı" yazar. Biçimde benim yapacağım her hata burada yakalanır.
4. Sahip, izinler, ACL, bütün ek bilgiler (karantina, etiketler, imza bilgisi), tarihler geçici dosyaya
   kopyalanır.
5. Asıl dosyanın boyutuna, değişme tarihine ve durum tarihine (ctime: izin, sahip ya da ek bilgi
   değişince de değişir) yeniden bakılır; biri değişmişse iş bırakılır.
   Bu andan sonra RomRedux iki dosyayı da bir daha açmaz; çekirdeğin bildirimi (`kqueue`, yalnızca-olay
   tutamağıyla) iki dosyaya yazılan her şeyi haber verir ve bu haber hep başka bir programındır. Dosyayı
   açık tutan program var mı diye de bakılır (`proc_listpidspath`).
6. İki dosya **tek adımda** yer değiştirir (`renamex_np`, `RENAME_SWAP`). Elektrik kesilirse ya eski ya
   yeni dosya vardır, yarım dosya olmaz.
7. Yer değiştikten sonra: eski dosyaya yazıldıysa, boyutu ya da tarihi değiştiyse ya da onu hâlâ açık
   tutan bir program varsa geri değiştirilir ve dosya "kullanımda" diye atlanır. Yeni dosya da bir
   programın elindeyse ikisinden de vazgeçilmez: asıl dosya yanında saklanır, raporda yazar; yarım iş
   kaydı onu, onu tutan program kalmayınca yerine koyar. Bunların hiçbiri yoksa eski dosya silinir.

Her geçici dosya, oluşmadan önce bir yarım iş kaydına yazılır. Açılışta ve her işten sonra bu kayıt
okunur: hâlâ bir programın açık tuttuğu kopyaya dokunulmaz, sonraki açılışa kalır; önceki bir
çökmeden kalan geçici dosyalar silinir; yer değiştirmenin hemen önünde asıl dosyaya
yazılmışsa daha yeni olan kopya adına geri konur. Ne yapıldığı pencerede yazar.

**Geri açma** aynı yolla: dosya çekirdekten açık haliyle okunur, düz bir geçici dosyaya yazılır,
karşılaştırılır, yer değiştirir.

**Sıkıştırılmış dosyaya sonradan yazmak güvenli:** macOS dosyayı yazmadan önce kendisi açar (Windows
gibi).

## 3. Hiç dokunulmayacak dosyalar

| Durum | Neden |
|---|---|
| Sabit bağlantılı (hard link) dosyalar | Yer değiştirme bağlantıyı koparır, iki ayrı kopya olur |
| **APFS klonları** (Finder'da çoğaltılmış, ortak blokları olan dosyalar) | Klonu yeniden yazmak yer **kaplar**. `getattrlist` ile "özel boyut" okunur; dosyanın blokları paylaşılıyorsa atlanır |
| iCloud'da duran dosyalar (`SF_DATALESS`), `~/Library/Mobile Documents`, `~/Library/CloudStorage` | Okumak dosyayı indirir |
| Zaten sıkıştırılmış (`UF_COMPRESSED`) | İş yok |
| Kilitli (`uchg`), değiştirilemez bayraklı dosyalar | Kullanıcı kilitlemiş |
| Kendi resource fork'u olan eski Mac dosyaları | Üzerine yazılırdı |
| Başka bir kullanıcıya ait dosyalar (yönetici değilken) | Sahiplik geri verilemez |
| 2 GB üstü, 4 KB altı dosyalar | Biçim sınırı / kazanç yok |
| Video, müzik, resim, arşivler | Windows'taki liste aynen |
| `/System`, `/Library/Apple`, `/private/var/vm`, `/Volumes`, `.Trashes`, `.Spotlight-V100`, `.fseventsd`, Time Machine yedekleri | Sistemin ya da başka disklerin |

## 4. macOS'a özgü durumlar

- **Sistem diski salt okunur:** macOS 11'den beri `/System` mühürlü; zaten yazılamaz. Kullanıcı verisi
  `/System/Volumes/Data` üzerinde, `/Applications`, `/Users` oraya bağlı. Tarama `/Applications`,
  `/Users`, `/Library`, `/opt` (Homebrew), `/usr/local`'dan başlar; `/System/Volumes/Data` ayrıca
  gezilmez (aynı dosyalar iki kez sayılmasın).
- **Gizlilik izinleri (TCC):** `Mail`, `Messages`, `Safari` gibi klasörler "Tam Disk Erişimi" olmadan
  okunamaz; okunamayan dosya atlanır, raporda görünür. `/Applications` içindeki programları değiştirmek
  için macOS 13'ten beri **"Uygulama Yönetimi"** izni gerekir; verilmezse o dosyalar "erişim reddedildi"
  olur. İzinler imzaya bağlı: imzasız (ad-hoc) her yeni sürümde izin yeniden istenebilir.
- **App Store uygulamaları** `root`'a ait; yalnızca yönetici olarak çalışınca sıkışır (Windows'taki
  Program Files gibi).
- **Uygulama imzaları bozulmaz:** imza dosyanın içeriğine bakar, içerik aynı kalıyor. Çalışan bir
  programın dosyasını değiştirmek de güvenli; çalışan kopya eski dosyayı kullanmaya devam eder.
- **Boşalan yer hemen görünmeyebilir:** Time Machine'in yerel anlık görüntüleri eski blokları tutar.
  Yer, anlık görüntüler silinince açılır (macOS bunları kendisi siler; elle `tmutil`). Rapor bunu söyler.
- **Time Machine sonraki yedekte** sıkıştırılan dosyaları yeniden yedekler (dosyalar yeni sayılır);
  ilk yedek uzun sürebilir.
- **Spotlight** değişen dosyaları yeniden dizinler; işten sonra kısa bir süre işlemci kullanımı artar.
- **Disk boyutu ölçümü:** `getattrlist` ile tek çağrıda ayrılan boyut, bayraklar, bağlantı sayısı,
  özel boyut. (`stat`'ın Intel ve Apple Silicon'da sembol adı farklı; `getattrlist`'te bu sorun yok.)
- **Sıkıştırma kütüphanesi:** macOS'un kendi `libcompression`'ı (`COMPRESSION_LZFSE`), kurulum gerekmez.
- **Tahmin:** Windows'ta 32 KB'lık parçalar, macOS'ta 64 KB; tarama tahmini buna göre hesaplanır.
- **Yönetici:** Windows'taki "Yönetici olarak yeniden başlat" düğmesi yok; `sudo` ile açılan uygulama
  pencerede yönetici olduğunu söyler. `sudo`'yu çalıştıran kullanıcının listesini ve geçmişini kullanır (ikisi için tek
  hafıza); oraya yazdığı dosyaları o kullanıcıya geri verir.

## 5. Sürüm ve paketleme

- **.NET 10** (uzun destekli) ile derlenir ve uygulamanın içine gömülür; Mac'e ayrıca .NET kurulmaz.
  Microsoft'un .NET 10 listesinde macOS **15, 26, 27** var (arm64 ve x64); 14'ün desteği 2026-09-14'te
  bitti. Paketteki dosyalar en az macOS 12 ister; 12–14'te açılabilir ama denenmedi.
- **Arayüz:** Avalonia 12, kodla kurulu (XAML yok); dört sekme ve metinler Windows'takiyle aynı.
- **İki paket:** `RomRedux-macOS-AppleSilicon.tar.gz` (arm64) ve `RomRedux-macOS-Intel.tar.gz` (x64);
  içlerinde `RomRedux.app` ve `OKU-BENI.txt`. Windows'ta yapılan zip çalıştırılabilir dosyaları
  unutur; tar unutmaz. `python tools/package_cross.py <klasör>` dört paketi (Linux dahil) birden üretir.
- **İmza:** .NET'in başlatıcısı ad-hoc imzalı gelir; paketin tamamı imzalı değil, Apple geliştirici
  hesabı yok. İlk açılıştan önce Terminal'de:
  `xattr -dr com.apple.quarantine /Applications/RomRedux.app` ve
  `codesign --force --deep -s - /Applications/RomRedux.app`.
- **Hafıza dosyası:** `~/Library/Application Support/RomRedux/memory.json` (paketin içine yazmak imzayı
  bozardı); raporlar yanındaki `reports/` içinde, yarım iş kaydı `pending.txt`.

## 6. Proje düzeni

| Yol | İçerik |
|---|---|
| `src\Update.cs` | Güncelleme; Mac'te `RomRedux.app`, Linux'ta `romredux.desktop` bulunan klasör yerinde güncellenir, `open -n` / doğrudan yeniden açılır |
| `src\Lang.cs`, `lang\*.json`, `src\Recompress.cs` | Pencerenin dili ve gevşeyen hedefler; **ortak**. Haftalık görev Mac'te `~/Library/LaunchAgents/io.github.hero-999-dev.romredux.recompress.plist`, Linux'ta crontab satırı (`# RomRedux recompress`) |
| `src\Engine.cs`, `src\Store.cs` | Motor ve hafıza; Windows uygulamasıyla **ortak**, `cross` projesine bağlantıyla girer (kopya yok) |
| `src\Native.cs` | Windows (WOF); Windows uygulamasının davranışı değişmedi |
| `cross\MacNative.cs` | decmpfs: LZFSE yazma, doğrulama, `renamex_np` ile yer değiştirme |
| `cross\LinuxNative.cs` | Btrfs (8. bölüm) |
| `cross\Unix.cs` | İki sistemin ortak çağrıları: dosya bilgisi, izin, sahip, geçici dosya, yarım iş kaydı |
| `cross\Mounts.cs` | Bağlı diskler ve dosya sistemi türü |
| `cross\Platform.cs` | Sisteme göre değişen metinler, yöntemler, retler, diskler |
| `cross\MainWindow.cs`, `cross\Controls.cs` | Avalonia penceresi, tablo, disk çubukları, iletiler |
| `cross\SelfTest.cs` | `--selftest` |
| `cross\RomRedux.Cross.csproj` | Çalışma zamanı kimliği sistemi seçer: `osx-*` → MAC, `linux-*` → LINUX, yoksa Windows (yalnızca pencereyi burada denemek için) |
| `tools\package_cross.py` | Dört paketi Windows'ta üretir |

Her sistem aynı `Native` yüzünü sağlar: sıkıştır, geri aç, diskteki boyut, inceleme, korunan klasörler,
tarama başlangıçları, "konteyner" klasörler, parça boyutu.

## 7. Test

- Windows'ta: `tests\Test-Engine.ps1` bölünmeden sonra da geçiyor; `cross` projesinin Windows derlemesi
  `--selftest` ile WOF üzerinde geçti.
- Mac'te ve Linux'ta: **öz-test** `RomRedux --selftest [klasör]` (klasör verilmezse ana klasörde
  `romredux-selftest`). Altında bir `run-…` klasörü açar; büyük ve küçük metin, rastgele veri, çok
  küçük, boş ve Türkçe adlı alt klasörde bir dosya yazar (izinler 0640, değişme tarihi bir gün önce).
  Sıkıştırır; içerik özetini, değişme zamanını, izinleri ve sıkışmış görünmeyi denetler; geri açar,
  yine denetler; yanında geçici kopya ve yarım iş kaydı kalmadığına bakar. Hepsi tutarsa
  `SONUÇ: hepsi tuttu.` yazar, klasörünü siler, çıkış kodu 0. Tutmazsa klasörü inceleme için bırakır
  (1); klasör o sistemde kabul edilmiyorsa 2.
- Pencere ve öz-test 14.12.2026'da GitHub'ın macOS (Apple Silicon, Intel; APFS) ve Ubuntu (Btrfs
  disk görüntüsü) makinelerinde çalıştı ve geçti; ext4 doğru reddedildi. Arm64 Linux ve gerçek bir
  kullanıcının klasörleri denenmedi. Gerçek klasörlerden önce: öz-test, sonra tek bir küçük
  klasör, sonra Hafıza raporu.

## 8. Linux: Btrfs

ext4 ve xfs dosya sıkıştırması bilmez; Linux sürümü yalnızca **Btrfs** diskleri kabul eder.

- **Sıkıştırma yerinde ve çekirdeğin işi:** `BTRFS_IOC_DEFRAG_RANGE` sıkıştırma bayrağıyla; çekirdek
  veriyi kendisi yeniden yazar, içerik uygulamadan geçmez. Ardından `fdatasync` ve `FIEMAP` ile
  kapsamların gerçekten sıkışık olduğuna bakılır. Yöntemler: Zstd, Zlib, LZO.
- **Geri açma** Mac'teki gibi: düz bir geçici dosyaya (`FS_NOCOMP_FL` bayraklı) yazılır, karşılaştırılır;
  sahip, izin, ek bilgiler (veri ve sahipten sonra, yoksa çekirdek yetenek bilgisini siler) ve tarihler
  kopyalanır; açık tutan program yoksa `renameat2(RENAME_EXCHANGE)` ile tek adımda yer değiştirir.
  Doğrulamadan sonra `inotify` iki dosyayı izler (açma, yazma); `/proc` yer değiştirmeden hemen önce
  bir kez daha, önbelleksiz taranır. Yer değiştikten sonraki kural Mac'teki gibi (2. bölüm, 7. adım).
- **Atlananlar:** anlık görüntüyle (snapshot) ya da `cp --reflink` ile blok paylaşan dosyalar (yeniden
  yazmak yer kaplar), `NOCOW` dosyalar (sanal diskler, veritabanları), değiştirilemez ya da
  yalnızca-eklenir bayraklılar, açık tutulan dosyalar (`/proc/*/fd`).
- **Boyutlar yaklaşık:** Btrfs dosya başına sıkışık boyutu söylemez; kazanç boş alanın değişiminden
  dosyalara paylaştırılır, rakamların önünde `≈` durur. `Ölç` "N / M dosya sıkıştırılmış" yazar.
- **Korunanlar:** `/proc`, `/sys`, `/dev`, `/run`, `/boot`, `/etc`, `/bin`, `/usr/bin`, `/tmp`,
  `/var/log`, `/var/cache`, `/.snapshots`, takas dosyaları, çöp kutusu ve benzerleri.
- **Paketler:** `RomRedux-Linux-x64.tar.gz`, `RomRedux-Linux-arm64.tar.gz`; içlerinde `RomRedux`
  klasörü, `romredux.desktop`, simge, `OKU-BENI.txt`. .NET 10'un listesindeki dağıtımlar (Fedora 43/44,
  openSUSE Leap 16, Ubuntu 22.04+, Debian 13, RHEL 8+…), glibc 2.27 ya da yenisi.
- **Hafıza dosyası:** `~/.local/share/RomRedux/memory.json`. Sistem klasörleri için `sudo -E ./RomRedux`.
