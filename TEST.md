# TEST — RomRedux nasıl denenir

Tek bir betik var: `tests\Test-Engine.ps1`. Derlenmiş `RomRedux.dll` dosyasını PowerShell'e yükler,
motoru gerçek dosyalar üzerinde çalıştırır, pencereyi ekranın dışında açıp kendi yöntemlerini çağırır.
Fareyle tıklamaz.

## Çalıştırma

Gerekenler: Windows, PowerShell 7 (`pwsh`), .NET 10 (çalışma zamanı; derlemek için SDK), `%TEMP%`
klasörünün NTFS bir sürücüde olması.

```
pwsh -File tests\Test-Engine.ps1
```

`app\RomRedux.dll` dosyasını dener. Uygulama açıkken ya da yeni bir derlemeyi kurmadan önce denemek için:

```
dotnet publish src\RomRedux.csproj -c Release -o $env:TEMP\romredux-stage
pwsh -File tests\Test-Engine.ps1 -Dll $env:TEMP\romredux-stage\RomRedux.dll
```

Sonuç: her denetim için `ok` ya da `FAIL` satırı; hepsi geçerse son satır `All checks passed.`, yoksa
`FAILED: N check(s)` ve çıkış kodu 1.

Mac ve Linux sürümünün kendi denemesi uygulamanın içindedir:

```
RomRedux --selftest [klasör]
```

Klasör verilmezse ana klasörde `romredux-selftest`. Kendi yazdığı altı dosyayı sıkıştırır ve geri
açar; her adımda içerik özeti, değişme zamanı ve izinler aynı mı, metin sıkışmış mı, rastgele veri
olduğu gibi mi, yanında geçici kopya ya da yarım iş kaydı kalmış mı bakar. `SONUÇ: hepsi tuttu.` ve
çıkış kodu 0; tutmazsa 1 ve klasör inceleme için kalır; klasör o sistemde kabul edilmiyorsa (APFS ya da
Btrfs değil) 2. Windows'ta `cross` projesinin çalışma zamanı kimliği verilmemiş derlemesiyle WOF
üzerinde de çalışır. Ayrıntısı `MAC.md` 7. bölüm.

## Neye dokunur

Yalnızca `%TEMP%\romredux-test` klasörüne; her çalıştırmada silip yeniden kurar. Deneme verisi .NET
çalışma zamanının kendi dll dosyalarının kopyalarıdır (40'ı `data\`, 5'i `data\keep\`), bir `.zip` ve
küçük bir `.txt`. Uygulamanın `memory.json` dosyasına, listesine ve gerçek klasörlere dokunmaz; dll'in
bir kopyasını yüklediği için uygulamanın dosyasını kilitlemez.

## Neyi dener

| Bölüm | Denetimler |
|---|---|
| Her yöntem tek dosyada | XPRESS4K, XPRESS8K, XPRESS16K ve LZX dosyayı küçültür; sıra LZX < 16K < 8K < 4K. |
| Klasörü sıkıştır, `keep\` dışarıda | 40 dll sıkışır, zip ve küçük dosya atlanır, başarısız yok; dışlanan klasör sayılmaz ve diskte değişmez; video, müzik ve sıkıştırılmamış ses alınmaz; büyük `.ts` video, küçük `.ts` kaynak sayılır; diskte en az %20 küçülme; ilerleme sayaçları sona varır; **dosya özetleri (SHA-256) aynı**; yeni bir ölçüm işlemin sonucuyla uyuşur; ikinci çalıştırmada yapılacak iş kalmaz. |
| Başka programın açık tuttuğu dosya | O dosya `kullanımda` sebebiyle başarısız sayılır, gerisi yapılır; dosya adı ve sebebi saklanır. |
| Geri aç | Her şey düz boyutuna döner, başarısız yok, özetler aynı. |
| Aday taraması | Yalnızca veri klasörü önerilir; korunan klasör sayılmaz; **tahmin gerçek LZX kazancının ±%30'u içinde**; yalnızca az önce yazılan dosya "son 14 günde değişmiş" sayılır; korunan klasör hiç önerilmez; en küçük kazancın altındaki klasör önerilmez; tarama hiçbir dosyayı değiştirmez; durdurulan tarama bildirilir. |
| Başlamadan durdurma | İptal bildirilir, hiçbir dosyaya dokunulmaz. |
| Korunan yollar | Dokuz yol tek tek (`C:\Windows` korunur, `C:\Windows2` korunmaz, `WindowsApps`, eklenen klasör ve altı, `$Recycle.Bin`…); korunan klasörün içindeki hedefe girilmez. |
| Hafıza dosyası | Kaydedilip aynı okunur (Türkçe harfli yol dahil); tarama sonucu hatırlanır; okunamayan dosya `.bad` olarak kalır; geçmiş satırları işlemlere doğru gruplanır; raporu olmayan işlem `null` döner. |
| Pencere | Dört sekme açılır ve PNG'ye çizilir (`window-0..3.png`). |
| Öneriler | En büyük tahminden başlar ve Sıkıştır listesindeki klasörü göstermez; `Öneri`, `Boyut`, `Klasör` başlıklarıyla sıralama ve sıranın çevrilmesi; "tümünü seç" yalnızca `Uygun` olanı işaretler; işaretler sıralamada korunur; işaretlilerin toplam satırı; elle işaret toplamı değiştirir; temizle; işaretli öneri listeye taramanın rakamlarıyla geçer ve yeniden ölçülmez; listede olan öneri olmaktan çıkar, listeden çıkınca geri gelir; işaretliler Korunanlar'a taşınır. |
| Pencereden bir işlem ve raporu | Eski geçmiş satırı kapalı tek işlemdir; `Son sıkıştırma` sütunu; raporu olmayan eski işlem adların tutulmadığını söyler ve hedefi sayısıyla gösterir; işlem rapor dosyası yazar; raporda boş alan ve başarısız dosya sebebiyle durur; yeni işlem en üstte ve kapalıdır; özet satırı son sıkıştırmayı söyler; açılınca toplamlar, boş alan, yönetici bilgisi; başarısızlar hedefe, sonra dosyaya göre açılır; her hedefin kendi satırı; kaydı silmek rapor dosyasını da siler. |
| Simge | Pencere küpü 16 ve 48 pikselde taşır. |

## Neyi denemez

- Gerçek fare tıklamaları, sürükle-bırak, klasör ve dosya seçme pencereleri, onay kutuları.
- `Yönetici olarak yeniden başlat` ve yönetici olarak çalışma; Program Files gibi gerçek korumalı klasörler.
- Görev çubuğu simgesi.
- Bütün bilgisayarın taranması (test yalnızca geçici klasörü tarar; gerçek tarama için `tools\Scan.ps1`).
- `Geri aç` için yer yokken verilen ret (dolu disk gerekir).
- NTFS olmayan sürücü ve ağ yolu retleri.
- Çok büyük klasörlerde süre ve bellek.

## Elle bakılacaklar

Bir sürümü "tamam" demeden önce, gerçek pencerede:

1. `app\RomRedux.exe` açılır; başlıkta ve görev çubuğunda küp görünür; disk çubukları doğrudur.
2. Küçük bir deneme klasörü sürüklenir: satır eklenir ve kendiliğinden ölçülür.
3. `Sıkıştır`: ilerleme çubuğu, yüzde, kalan süre ve işlenen dosya akar; sonunda özet yazılır; `Durum`
   "sıkıştırıldı", `Son sıkıştırma` bugünün tarihi olur.
4. `Hafıza`: yeni işlem en üstte kapalı durur; açılınca rapor görünür.
5. `Seçileni geri aç`: sorar, geri açar; `Sıkıştır` listesinde `Son sıkıştırma` "geri açıldı" olur.
6. `Öneriler > Bilgisayarı tara`: durum satırı akar, `Durdur` çalışır; bittiğinde adaylar gelir; sütun
   başlığına tıklamak sıralar.
7. `Korunanlar > Klasör ekle`: eklenen klasör bir sonraki taramada önerilmez.
8. İşlem sürerken pencere kapatılır: sorar; "Evet" denince durur ve kapanır.
9. Yönetici değilken şerit görünür; düğme Windows onayından sonra uygulamayı yönetici olarak yeniden açar.

## Gerçek kullanımdan ölçümler

Tek bir bilgisayardan, 2026-11-16; başka bilgisayarda farklı çıkar.

- İlk gerçek tarama: 1,48 milyon dosya yaklaşık 4 dakikada, 110 aday.
- Tahminin isabeti: yedi klasör için tahmin 15,4 GB, gerçek 16,12 GB (her biri yaklaşık ±%25 içinde).
- Yedi klasör, LZX, pencere olmadan: 27 dakikada 16,12 GB, başarısız yok.
- Pencereden ilk büyük işlem: 85 klasör, 1 saat 8 dakika, 41,62 GB; yönetici olmadan çalıştığı için
  Program Files altındaki yaklaşık 54 bin dosya "erişim reddedildi" ile kaldı. Yönetici olarak yinelenince
  12,18 GB daha açıldı, 1 dosya başarısız kaldı (büyük olasılıkla başka bir programın açık tuttuğu bir dosya).

## Son çalıştırma

2026-11-16: `All checks passed.` (depodaki `app\` derlemesiyle aynı kaynaktan).
