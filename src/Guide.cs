namespace RomRedux;

/// <summary>What the app does, in the window's language. Names of buttons and tabs come from their own texts, so they always match.</summary>
internal static class Guide
{
    internal static string Title => L.T("Rehber");
    internal static string Contents => L.T("Konular");

    internal static List<(string Title, string Text)> Sections(string profile)
    {
        string folder = Path.GetDirectoryName(profile) ?? "";
        var list = new List<(string Title, string Text)>
        {
            (L.T("Başlarken"), L.F("RomRedux seçtiğin klasörleri işletim sisteminin kendi yöntemiyle sıkıştırır. Dosyalar yerinde kalır, her programda eskisi gibi açılır ve diskte daha az yer kaplar.\n\n1. “{0}” sekmesinde “{1}” ya da “{2}” düğmesine bas. Sürükleyip bırakabilirsin de.\n2. İşlem yapılacak satırların kutularını işaretle.\n3. Bir yöntem seç ve “{0}” düğmesine bas.\n\nNereden başlayacağını bilmiyorsan “{3}” sekmesine bak. Bu rehberi “{4}” sekmesinde yeniden açabilirsin.", L.T("Sıkıştır"), L.T("Klasör ekle"), L.T("Dosya ekle"), L.T("Öneriler"), L.T("Ayarlar"))),
            (L.T("Ölçüm ve tahminler"), L.F("Eklediğin klasör kendiliğinden ölçülür. Ölçüm hiçbir dosyayı değiştirmez. Rakamları yenilemek için “{0}” düğmesine bas.\n\n• “{1}”: dosyaların asıl boyutu.\n• “{2}”: şu anda gerçekten kapladıkları yer.\n• “{3}”: bundan sonra açılabilecek yer. Örneklerden hesaplanır, sonuç biraz farklı çıkabilir.\n\nBilgisayarda olmayan bir öğe soluk durur ve “{4}” yazar; sayılmaz.", L.T("Ölç"), L.T("Toplam boyut"), L.T("Diskte"), L.T("Tahmini kazanç"), L.T("Bulunamadı"))),
            (L.T("Yöntemler"), L.T("Her yöntem, işaretli satırlar için tahmini boyutunu ve kazancını gösterir. Daha çok yer açan yöntem daha yavaş sıkıştırır. Yer açmak istiyorsan en çok kazandıranı, işin çabuk bitmesini istiyorsan hızlı olanı seç.\n\nAçılışta hiçbir yöntem seçili değildir. Son seçtiğin yöntemi öneriler ve otomatik tekrar da kullanır.")),
            (L.T("İşlem sürerken"), L.F("Bilgisayarı kullanmaya devam edebilirsin; RomRedux düşük öncelikte çalışır.\n\n• “{0}” elindeki dosyalar bitince bekler, “{1}” kaldığı yerden sürdürür.\n• “{2}” güvenlidir: her dosya ya bitmiştir ya da hiç dokunulmamıştır.\n• Başka bir programın açık tuttuğu dosya atlanır. En çok yeri, klasördeki programlar kapalıyken açarsın.\n\nSonunda ne kadar yer açıldığı yazar.", L.T("Duraklat"), L.T("Devam et"), L.T("Durdur"))),
            (L.T("Geri açma"), L.F("“{0}” işaretli satırlardaki dosyaları sıkıştırılmamış hallerine döndürür. Diskte yeterli boş yer olup olmadığına önce bakılır.\n\nEski bir işlemi geri almak için “{1}” sekmesinde kaydına sağ tıkla ve “{2}” seçeneğini kullan.", L.T("Geri aç"), L.T("Hafıza"), L.T("Seçileni geri aç"))),
            (L.T("Öneriler: nereden başlamalı?"), L.F("“{0}” büyük klasörlere bakar ve sıkıştırmaya değer olanları tahmini kazançla sıralar. Dosyalar değişmez.\n\n“{1}” yazan klasörler iyi adaydır. Sık değişen klasörlerde kazanç zamanla geri gider, çünkü yazılan dosya sıkıştırılmamış hale döner.\n\nİstediklerini işaretle ve “{2}” düğmesine bas. Hiç dokunulmasın istediklerin için “{3}” düğmesi var.", L.T("Bilgisayarı tara"), L.T("Uygun"), L.T("İşaretlileri listeye ekle"), L.T("İşaretlileri korunanlara al")) + (OperatingSystem.IsWindows() ? "\n\n" + L.T("Hangi disklerin taranacağını pencerenin üstündeki kutularla seçersin. NTFS olmayan disk seçilemez, çünkü Windows onu sıkıştıramaz. Takılı harici diskler de burada görünür ve taranır.") : "")),
            (L.T("Hafıza ve grafik"), L.F("“{0}” sekmesi yaptığın her işlemi saklar: önce ve sonra, dosya sayıları, süre ve işlenemeyen dosyalar sebebiyle. Ayrıntılar için satırı aç.\n\nGrafik toplam kazancı ya da işlem başına değişimi gösterir. “{1}” seçili kaydı, “{2}” bütün kayıtları siler. Kayıt silmek dosyalarına dokunmaz.", L.T("Hafıza"), L.T("Kaydı sil"), L.T("Geçmişi temizle"))),
            (L.T("Kazanç duruyor mu?"), L.F("“{0}” sekmesindeki “{1}” düğmesi son sıkıştırmadan beri ne kadar yerin geri dolduğunu ve büyüyen klasörleri gösterir. Yalnızca bakar.\n\nSıkıştırılabilecek dosya bulursa “{2}” düğmesi çıkar. Basınca yeniden ölçer ve bir şey yazmadan önce sana sorar.", L.T("Hafıza"), L.T("Ne geri doldu?"), L.T("Yeniden sıkıştır")) + (OperatingSystem.IsWindows() ? "\n\n" + L.F("Son sonuç saklanır ve hemen açılır. “{0}” bütün listeye yeniden bakar. “{1}” açıksa yalnızca değişen klasörleri de kontrol edebilirsin.", L.T("Baştan tara"), L.T("Klasörleri izle")) : "")),
            (L.T("Boştayken öneri"), L.F("“{0}” açıksa RomRedux, bilgisayar 30 dakika boş kalınca daha önce sıkıştırdığın klasörleri kontrol eder. Sıkıştırma azalmışsa bir öneri gösterir. Kendiliğinden sıkıştırmaz.\n\n“{1}” ile klasörleri seçip onaylarsın, “{2}” öneriyi 6 saat bekletir.", L.T("Boştayken öner"), L.T("İncele"), L.T("Ertele")) + (OperatingSystem.IsWindows() ? "\n\n" + L.F("“{0}” açıksa sıkıştırdığın bir klasör değişince, örneğin bir oyun güncellenince, yalnızca o klasör kontrol edilir ve bu kadar uzun beklenmez. Bu ayar kapalı gelir ve çok az RAM kullanır.", L.T("Klasörleri izle")) : "")),
            (L.T("Otomatik tekrar"), L.F("“{0}” sekmesindeki “{1}” seçeneği daha önce sıkıştırdığın klasörleri her pazar ya da her gün saat 12.00’de yeniden sıkıştırır. Başlangıçta kapalıdır.\n\nO saatte RomRedux penceresi açıksa çalışmaz. Geri açtığın klasörlere dokunmaz.", L.T("Ayarlar"), L.T("Yeniden sıkıştır"))),
            (L.T("Arka planda çalışma"), L.F("“{0}” açıksa oturum açılınca RomRedux penceresiz başlar. Pencereyi kapatınca da saatin yanındaki simgede açık kalır.\n\nBaşlangıçta kapalıdır. Simgeye tıklayınca pencere açılır. Tamamen kapatmak için simgenin menüsünden “{1}” seçeneğini kullan.", L.T("Arka planda çalış"), L.T("Çıkış"))),
            (L.T("Korunan klasörler"), L.F("“{0}” sekmesindeki klasörlere hiçbir işlem girmez: ölçüm, sıkıştırma, geri açma ve otomatik tekrar onları atlar. Sistem klasörleri baştan listededir ve kaldırılamaz.\n\nListedeki bir klasörün yalnızca bir alt klasörü dışarıda kalsın istersen o alt klasörü buraya ekle.", L.T("Korunanlar"))),
            (L.T("Atlanan dosyalar"), L.T("RomRedux kazanç getirmeyecek ya da dokunulması riskli dosyaları atlar:\n\n• arşivler, sıkıştırılmış resimler, ses ve video\n• 4 KiB veya daha küçük dosyalar\n• yalnızca bulutta duran dosyalar\n• kullanımda olan ya da işlem sırasında değişen dosyalar\n\nBağlantı klasörlerinin içine girilmez. Kazanç getirmeyen dosya olduğu gibi kalır.")),
            (L.T("Yönetici hakkı"), L.T("Bazı klasörler, örneğin Program Files altındakiler, yönetici hakkı ister. Erişilemeyen dosyalar atlanır ve raporda yazar.\n\nİşlem sonunda gerek olursa RomRedux yeniden yönetici olarak açılmayı önerir. Kendi klasörlerin için buna gerek yoktur.")),
            (L.T("Güncellemeler"), L.F("“{0}” sekmesindeki “{1}” düğmesi yeni sürüm olup olmadığına bakar. Yeni sürüm varsa üstte bir satır çıkar. “{2}” düğmesine basmadan hiçbir şey inmez.\n\nİndirilen paket kurulmadan önce doğrulanır. Ayarların ve geçmişin yerinde kalır.", L.T("Ayarlar"), L.T("Güncellemeye bak"), L.T("Güncelle"))),
            (L.T("Kayıtlar nerede?"), L.F("Listelerin, ayarların, geçmişin ve raporların bu klasörde durur:\n{0}\n\nKayıtların bilgisayarından çıkmaz. İnternete yalnızca güncelleme için bağlanılır.", folder)),
            (L.T("RomRedux’u kaldırma"), L.F("“{0}” sekmesindeki “{1}” düğmesi programı, ayarları, geçmişi, raporları, otomatik tekrarı ve kısayolları siler. Önce sorar.\n\nSıkıştırılmış dosyaların öyle kalır ve RomRedux olmadan da açılır. Eski hallerine dönsünler istersen önce “{2}” düğmesini kullan.", L.T("Ayarlar"), L.T("RomRedux’u kaldır"), L.T("Geri aç"))),
        };
        if (OperatingSystem.IsWindows())
        {
            int skipped = list.FindIndex(s => s.Title == L.T("Atlanan dosyalar"));
            list[skipped] = (list[skipped].Title, list[skipped].Text + "\n\n" + L.T("DirectStorage kullanan oyunlar atlanmaz, ama sıkıştırılınca daha yavaş yüklenebilir. RomRedux böyle bir oyun bulursa başlamadan önce sorar."));
            list.Insert(list.FindIndex(s => s.Title == L.T("Korunan klasörler")), (ShellMenu.Title, ShellMenu.Hint + "\n\n" +
                L.F("• Klasör zaten sıkıştırılmışsa RomRedux bunu söyler; yapacak bir şey yoktur.\n• Önceden sıkıştırılmış ama bir kısmı sıkıştırılmamış duruyorsa ne kadar olduğunu yazar ve yeniden sıkıştırmayı önerir.\n• Hiç sıkıştırılmamışsa sıkıştırmayı önerir.\n\nSatırı “{0}” sekmesinden açıp kapatabilirsin.", L.T("Ayarlar"))));
            skipped = list.FindIndex(s => s.Title == L.T("Atlanan dosyalar"));
            list.Insert(skipped + 1, (TempFiles.Title, L.F("“{0}” sekmesi Windows’un ne kadarını silinebilir gösterdiğini yazar.", L.T("Ayarlar")) + "\n\n" + TempFiles.Hint));
        }
        // The Mac package holds the app alone.
        if (!OperatingSystem.IsMacOS())
            list[^1] = (list[^1].Title, list[^1].Text + "\n\n" + L.F("Program klasöründeki “{0}” dosyası da aynı işi yapar.", OperatingSystem.IsWindows() ? Uninstall.WindowsFile : "uninstall.sh"));
        return list;
    }
}
