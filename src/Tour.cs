namespace RomRedux;

/// <summary>The short tour over the real window: at the first start, and again from Settings. Both apps show these steps.</summary>
internal static class Tour
{
    internal enum Spot { None, Disks, Scan, Work, History, Protected, Guide }

    internal sealed record Step(string Title, string Text, int Tab, Spot Spot);

    /// <summary>On the first screen, where nobody knows yet what a tour is about.</summary>
    internal static string Name => L.T("Adım adım rehber");
    internal static string Start => L.T("Turu başlat");
    internal static string Skip => L.T("Turu atla");
    internal static string Back => L.T("Geri");
    internal static string Next => L.T("İleri");
    internal static string Done => L.T("Başla");

    internal static Step[] Steps()
    {
        string disks = L.T("Her diskin ne kadar dolu olduğu burada yazar.");
        if (OperatingSystem.IsWindows()) disks += " " + L.T("Taranacak diskleri kutularından seçersin.") + " " + L.T("Windows yalnızca NTFS biçimli diskleri sıkıştırabilir. Diskin başka biçimdeyse satırında yazar.");
        return
        [
            new(L.T("RomRedux’a hoş geldin"), L.T("Bu kısa tur nereye basacağını pencerenin üzerinde gösterir. İstediğin an atlayabilirsin."), 0, Spot.None),
            new(L.T("Disklerin"), disks, 0, Spot.Disks),
            new(L.T("Nereden başlamalı?"), L.F("“{0}” büyük klasörleri bulur ve her birinin ne kadar yer açacağını yazar. Hiçbir dosyayı değiştirmez.", L.T("Bilgisayarı tara")), 1, Spot.Scan),
            new(L.T("Seç, kazancı gör, sıkıştır"), L.F("Klasörünü buraya ekle ya da sürükle. RomRedux önce ölçer, sonra yöntemleri kazançlarıyla yan yana gösterir. Sen “{0}” düğmesine basmadan hiçbir dosya değişmez.", L.T("Sıkıştır")), 0, Spot.Work),
            new(L.T("Geri almak kolay"), L.F("Yaptığın her işlem burada durur. Bir satıra sağ tıklayıp “{0}” dersen dosyalar sıkıştırılmamış haline döner.", L.T("Seçileni geri aç")), 2, Spot.History),
            new(L.T("Dokunulmayacak klasörler"), L.T("RomRedux buradaki klasörlere hiç girmez. Sistem klasörleri baştan listededir; kendi klasörlerini de ekleyebilirsin."), 3, Spot.Protected),
            new(L.T("Hepsi bu"), L.F("Bu turu ve konu konu anlatan “{0}”i burada bulursun.", L.T("Rehber")), 4, Spot.Guide),
        ];
    }
}
