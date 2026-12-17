# HANDOVER — projeye ilk kez bakan için

Bu dosya, RomRedux'u hiç görmemiş bir yapay zekânın ya da geliştiricinin on dakikada işe
başlayabilmesi için yazıldı. Kullanıcıya dönük anlatım `README.md`, geçmiş `LOG.md`, testler `TEST.md`,
görsel özet `RomRedux.html` içinde.

## 1. Bir bakışta

- **Ne:** Windows'un saydam dosya sıkıştırmasına (WOF, `compact /exe` ile aynı) bir pencere. Seçilen
  klasörleri yerinde küçültür, geri açar, bilgisayarı tarayıp sıkıştırmaya değer klasörleri önerir ve
  yaptığı her işlemi raporuyla hatırlar.
- **Ne değil:** arşivleyici değil, temizleyici değil; dosya silmez, taşımaz; internete yalnızca güncelleme için çıkar.
- **Teknoloji:** C# WinForms, .NET 10 (`net10.0-windows`), tek proje, NuGet paketi yok, yalnızca Windows.
- **Durum (2026-12-17):** sürüm 0.6.1 (sudo ile açılan Mac/Linux kopyası normal kullanıcının hafızasını kullanır; Duraklat, koyu tema, sıkı Mac/Linux penceresi; sekiz dil, gevşeyenleri yeniden sıkıştırma ve haftalık görev, kendini GitHub'dan günceller; depo herkese açık, sayfa Vercel'de), çalışıyor ve gerçek kullanımda denendi; testler geçiyor.
- **Dil:** belgeler Türkçe; arayüz sekiz dilde (kaynak Türkçe, `lang\xx.json`); koddaki yorumlar İngilizce.

## 2. Depo haritası

| Yol | İçerik |
|---|---|
| `src\Program.cs` | Giriş. Sırası önemli: tr-TR kültürü → görev çubuğu kimliği → pencere. |
| `src\MainForm.cs` | Bütün pencere (~1000 satır): dört sekme, işlemlerin başlatılması, özetler, rapor ağacı. |
| `src\Engine.cs` | Motor: `Measure`, `Compress`, `Decompress`, `Suggest` ve dosya kuralları. Pencereden bağımsız. |
| `src\Native.cs` | P/Invoke: `WofSetFileDataLocation`, `DeviceIoControl(FSCTL_DELETE_EXTERNAL_BACKING)`, `GetCompressedFileSizeW`, `SetCurrentProcessExplicitAppUserModelID`. |
| `src\Store.cs` | `Memory` (JSON hafıza), `HistoryEntry`, `RunReport` (rapor dosyası), `Fmt` (bayt, yüzde, süre). |
| `src\Update.cs` | `Updater`: GitHub'daki son sürüm, SHA-256 denetimi, dosya değişimi, yeniden açılış. Windows ve `cross` ortak. Sürüm paketlerinin adları buradaki `AssetName` ile aynı kalmalı. |
| `src\DiskPanel.cs` | Elle çizilen disk çubukları. |
| `src\RomRedux.ico` | Piksel küp; `tools\Make-Icon.ps1` üretir, exe'ye gömülür. |
| `tests\Test-Engine.ps1` | Tek test betiği: motor + pencere, geçici klasörde. |
| `tools\Scan.ps1` | Taramayı pencere olmadan çalıştırır (dll'in bir kopyasını yükler). |
| `app\` | Yayınlanmış uygulama. `RomRedux-Data\<bilgisayar adı>\` (içinde `memory.json` ve `reports\`) burada oluşur ve depoya girmez. |
| `cross\` | macOS ve Linux sürümü (Avalonia). `Engine.cs` ve `Store.cs`'i `src`'den bağlantıyla alır; her sistemin kendi `Native` sınıfı var. Bkz. `MAC.md`. |
| `tools\package_cross.py` | Dört Mac ve Linux paketini Windows'ta üretir. |

## 3. Mimari

```
Program.Main
  └─ MainForm (arayüz iş parçacığı)
       ├─ Memory            app\RomRedux-Data\<bilgisayar>\memory.json  ←→  bellekteki durum
       ├─ DiskPanel         sürücü çubukları (5 sn'de bir yenilenir)
       ├─ Timer 200 ms      motorun sayaçlarını okur → ilerleme satırı
       └─ RunAsync / RunScanAsync
            └─ Task.Run → Engine (her işlem için yeni nesne)
                 ├─ Scan      hedefleri dolaşır, dosyaları sayar
                 ├─ Worth     bu dosya denenmeye değer mi
                 ├─ Run       Parallel.ForEach → Native.Compress / Native.Decompress
                 └─ Suggest   aday klasörler + kazanç tahmini
```

- Motor arayüzü tanımaz. Pencere ilerlemeyi `Engine`'in herkese açık alanlarından okur (`Phase`,
  `CurrentFile`, `Working`, `TotalBytes`, `DoneBytes`, `TotalFiles`, `DoneFiles`, `ScannedFiles`); olay yok.
- Bir işlem bitince `RunAsync` arayüz iş parçacığına döner: satırları günceller, raporu yazar, geçmişe
  hedef başına bir satır ekler, hafızayı kaydeder, ağaçları yeniden doldurur.
- Aynı anda tek iş: `busy` bayrağı; `SetBusy` düğmeleri kapatır, yalnızca `Durdur` açık kalır.

## 4. Değişmez kurallar (bozma)

Bunların her biri ya veri güvenliği ya da sahibinin açık isteğidir.

1. **Dosya içeriği hiçbir zaman değişmez.** Yalnızca WOF çağrıları kullanılır; test, işlemden önce ve
   sonra SHA-256 özetlerini karşılaştırır.
2. **Korunan yollara girilmez:** Windows klasörü, `Program Files\WindowsApps`, kullanıcının
   `Korunanlar` listesi, `$Recycle.Bin`, `System Volume Information`. Ölçmede, sıkıştırmada, geri açmada
   ve taramada aynı `IsProtected` kullanılır. Eşleşme klasör sınırındadır (`C:\Windows2` korunmaz).
3. **Video ve müziğe dokunulmaz** (`PoorExtensions`), sıkıştırılmamış ses (`.wav`, `.aiff`) dahil.
   `.ts` 16 MB'tan büyükse video, küçükse TypeScript.
4. **Bağlantılar izlenmez, buluttaki dosyalar okunmaz** (`Flat`: `ReparsePoint`, `Offline`, `0x400000`).
   Okumak dosyayı indirirdi.
5. **Tarama hiçbir dosyayı değiştirmez**; yalnızca örnek okur.
6. **İptal güvenlidir:** her dosya ya bitmiştir ya dokunulmamıştır; yapılanlar raporlanır.
7. **Geri açma yer yoksa başlamaz** (gereken + 512 MB).
8. **Bilgisayara ait veri depoya girmez:** `app\RomRedux-Data\`, eski `app\memory.json` ve `app\reports\`, `src\obj`, `src\bin`
   `.gitignore` içindedir. Kaynağa, testlere ve belgelere gerçek kullanıcı yolu, ad, e-posta yazılmaz;
   örnek gerekiyorsa `C:\Örnek Klasör` gibi uydurma yol kullanılır.
9. **Bir rapor yolu `reports` klasöründen çıkamaz** (`ReportFile` yalnızca dosya adını alır; hafıza
   dosyası elle değiştirilebilir).

## 5. Motorun ayrıntıları

- `Worth(path, length, onDisk)`: `length > 4096`, `onDisk >= length` (zaten sıkıştırılmış değil),
  uzantı `PoorExtensions` içinde değil, büyük `.ts` değil.
- Sonuç eşlemesi `Compress` içinde HRESULT'a, `Decompress` içinde Win32 hatasına göre yapılır; sebep
  metinleri (`erişim reddedildi`, `kullanımda`, `artık yok`, `hata …`) rapor dosyasına ve ağaca aynen
  gider. `Engine.DeniedReason` pencerede yönetici önerisini tetikler: metni değiştirirsen ikisini birlikte değiştir.
- `Errors` en çok 20 satır tutar (sonuç özetindeki örnekler için); tam liste `TargetResult.Failures` içinde.
- İş parçacığı sayısı `çekirdek − 2`; işlem süresince süreç önceliği `BelowNormal`.
- `Suggest`:
  - `Container` düzenli ifadesi "kap" klasörleri tanır (Program Files, ProgramData, Users, AppData…);
    kendileri değil çocukları aday olur. `NeverSuggested` Windows'un çalışma klasörlerini eler.
  - Örnekleme: ağırlıklı rezervuar (`anahtar = ln(u) / boyut`, en büyük 40 anahtar kalır) → büyük
    dosyaların seçilme şansı boyutuyla orantılı.
  - Tahmin: örnekten 32 KB'a hizalı bir yerden en çok 256 KB okunur, 32 KB'lık bağımsız bloklar
    Deflate ile sıkıştırılır (Windows da bloklarla çalışır), kazanç 4 KB'lık kümelere yuvarlanır.
    Deflate, LZX'in yerine geçen bir ölçüdür; testte gerçek LZX kazancının ±%30'u içinde kalması istenir.
  - `MinGain` (200 MB) iki kez uygulanır: önce sıkıştırılabilir bayta, sonra tahmine.

## 6. Veri biçimleri

- `memory.json`: `Algorithm`, `Targets`, `Excluded`, `History[]`, `ScanDate`, `Suggestions[]`. Geçici
  dosyaya yazılıp üstüne taşınır. Bozuksa `.bad` olarak saklanır.
- `HistoryEntry.Run`: işlemin adı ve rapor dosyasının adı (`yyyyMMdd-HHmmss-compress`). Boşsa satır
  raporlardan öncedir; `Memory.Runs()` bu satırları işlem türü ve 5 saniyelik yakınlıkla gruplar.
- Rapor (`reports\<ad>.txt`): sekmeyle ayrılmış `admin`, `free`, `target`, `fail` satırları; bilinmeyen
  satır atlanır, yani biçime alan eklemek eski sürümleri bozmaz.

## 7. Pencerenin bilinmesi gereken davranışları

- Rapor ağacı tembel dolar: her düğümün altında `Pending` etiketli boş bir çocuk durur, `BeforeExpand`
  içinde `OpenNode` gerçek içeriği koyar. Büyük başarısız listeleri (on binlerce dosya) bu yüzden
  pencereyi yavaşlatmaz.
- Raporu olmayan işlemde (`report == null`) `FailureNode`, dosya adları yerine geçmiş satırlarından
  "hedef · N dosya" listeler.
- Öneri kararı (`Verdict`): son 14 günde değişen pay < %20 `Uygun`, < %50 `Kısmen`, üstü `Önerilmez`.
  `Tüm önerilenleri seç` yalnızca `Uygun` satırları işaretler; `Kısmen` bilerek dışarıda.
- Sıkıştır listesindeki bir klasör önerilerde gösterilmez; sıkıştırılan klasör önerilerden silinir.
- Önerilerden listeye eklenen satır yeniden ölçülmez (`AddTargets(…, measure: false)`).
- `Native.NameForTaskbar("RomRedux.App")` `Main`'in başında kalmalı: görev çubuğu, kimliği olmayan bir
  pencereyi exe yoluna göre gruplayıp o yol için hatırladığı eski (simgesiz) kaydı gösteriyordu.

## 8. Tuzaklar

- **Uygulama açıkken `app\` içine derlenmez** (dosyalar kilitli). Önce başka klasöre derle, testi
  `-Dll` ile o derlemede çalıştır, uygulama kapanınca kopyala ve dll özetini karşılaştır. Uygulama
  yönetici olarak açılmışsa dışarıdan kapatılamaz; sahibinin kapatması beklenir.
- **Uygulama açıkken `memory.json` yazılmaz:** uygulama durumu bellekte tutar ve üstüne yazar.
- **Testte pencereden işlem çalıştırmak** için önce
  `SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext())` gerekir;
  yoksa işlemin sonu pencerenin iş parçacığına dönmez ve ağaç hata verir.
- **Testler tr-TR biçimini bekler** (`5,33 GB`); betik kültürü kendisi ayarlar.
- **PowerShell betiklerinde Türkçe metin varsa** dosya UTF-8 olmalı; testler PowerShell 7 (`pwsh`) ister.
- **Kabukta ters eğik çizgi:** yol içeren satırları `sed` ya da heredoc ile değiştirme; çizgiler kaybolur.
- Exe imzasızdır; davranışa bakan güvenlik yazılımları tepki verebilir (bu projede görülmedi, denenmedi).

## 9. Sahibiyle çalışırken

- Türkçe yazar, kısa ve doğrudan cevap ister.
- Klasör adı verip "uygulamada güncelle" derse listeye eklemeyi değil **sıkıştırmayı** kasteder.
- Okunmayan bir sütun ya da çelişkili bir satır gördüğünde söyler; düzeltme, metni kullanıcının
  gözünden yeniden yazmaktır (örnek: `Öneri` sütunu, eski kayıtlardaki başarısız dosyalar).
- GitHub'a ancak istendiğinde gönderilir; her gönderimden önce ağaç ve mesajlar kişisel veri için taranır.

## 10. Doğrulanmış ve doğrulanmamış

Doğrulanmış: `tests\Test-Engine.ps1` (bkz. `TEST.md`); bir bilgisayarda gerçek kullanım (doksan kadar
klasör, yönetici olarak ve olmadan); görev çubuğu simgesi yönetici olmadan.

Doğrulanmamış:

- Yeni sekmelerin düğmelerine gerçek fareyle tıklama ve klasör seçme penceresi (test, pencerenin kendi
  yöntemlerini çağırır).
- Görev çubuğu simgesi uygulama yönetici olarak açıldığında.
- İkinci bir bilgisayarda kurulum.
- Mac ve Linux sürümü: pencere ve öz-test 14.12.2026'da GitHub'ın macOS (Apple Silicon, Intel) ve
  Ubuntu (Btrfs) makinelerinde çalıştı ve geçti; gerçek bir kullanıcının klasörlerinde kullanılmadı.
  İlk iş orada `--selftest`.
- Güvenlik yazılımlarının imzasız exe'ye tepkisi.
- "Bilgisayar hafızası olacak" isteğinin yorumu (uygulamanın bu bilgisayarda yaptıklarını hatırlaması
  olarak anlaşıldı; sahibi doğrulamadı).

## 11. Bir değişikliği baştan sona yapmak

1. İlgili kaynağı oku; motor değişiyorsa 4. bölümdeki kurallara bak.
2. Değiştir; arayüz metni Türkçe ve `L.T`/`L.F` içinde, yorum İngilizce. Yeni ya da değişen metin için
   `python tools\lang_keys.py --write` çalıştır, yedi `lang\xx.json` tablosuna çevirisini ekle,
   `python tools\lang_keys.py --check` temiz çıkmalı. Test pencereyi Türkçe açar (`ROMREDUX_LANG=tr`).
3. Başka klasöre derle: `dotnet publish src\RomRedux.csproj -c Release -o $env:TEMP\romredux-stage`
4. Test: `pwsh -File tests\Test-Engine.ps1 -Dll $env:TEMP\romredux-stage\RomRedux.dll`; davranış
   değiştiyse testi de güncelle. Pencere değiştiyse `%TEMP%\romredux-test\window-0..3.png` çizimlerine bak.
5. Uygulama kapalıyken dört dosyayı (`RomRedux.exe`, `.dll`, `.deps.json`, `.runtimeconfig.json`)
   `app\` içine kopyala, dll özetini karşılaştır.
6. `src\Engine.cs` ya da `src\Store.cs` değiştiyse `cross` projesini de derle (`-r osx-arm64`,
   `-r linux-x64`); ikisi de oradan derlenir.
7. `README.md` (İngilizce) ve `README.tr.md`'yi birlikte, gerekiyorsa `TEST.md`, `MAC.md` + `MAC.tr.md` ve `RomRedux.html`'i güncelle; `LOG.md`'ye isteği ve yapılanı yaz.
