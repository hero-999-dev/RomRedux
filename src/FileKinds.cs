namespace RomRedux;

/// <summary>What the app compresses and what it leaves alone, for the settings. The rules themselves are in Engine.</summary>
internal static class FileKinds
{
    internal static string Title => L.T("Hangi dosyalar?");
    internal static string Lead => L.T("RomRedux bütün diski değil, yalnızca seçtiğin klasörleri işler. O klasörlerde de küçülmeyecek dosyaları olduğu gibi bırakır.");
    internal static string Yes => L.T("Sıkıştırır");
    internal static string No => L.T("Sıkıştırmaz");

    internal static string YesList => string.Join("\n",
        "• " + L.T("Programlar") + ": .exe .dll .so",
        "• " + L.T("Yazı, kayıt ve kod dosyaları") + ": .txt .log .json .xml .js .cs",
        "• " + L.T("Sıkıştırılmamış oyun ve resim dosyaları") + ": .bmp .tga .dds .tif",
        "• " + L.T("Öbür listede olmayan diğer türler. Belgeler gibi bazıları az küçülür."));

    internal static string NoList => string.Join("\n",
        "• " + L.T("Videolar") + ": .mp4 .mkv .avi .mov",
        "• " + L.T("Müzik ve ses") + ": .mp3 .flac .wav .m4a",
        "• " + L.T("Fotoğraflar") + ": .jpg .png .gif .webp .heic",
        "• " + L.T("Arşivler") + ": .zip .rar .7z .gz",
        "• " + L.T("4 KiB veya daha küçük dosyalar, yalnızca bulutta duran dosyalar, sistem klasörleri ve Korunanlar listesindekiler"));
}
