using System.IO;
using System.IO.Compression;
using System.Reflection;

namespace RabbidLab.Setup;

/// <summary>what build.ps1 packed into this exe</summary>
internal static class Payload
{
    public static Stream Open(string name) => Assembly.GetExecutingAssembly().GetManifestResourceStream(name);

    /// <summary>the console's files; null in the uninstaller, which has none</summary>
    public static ZipArchive Program()
    {
        var packed = Open("payload.zip");
        return packed == null ? null : new ZipArchive(packed, ZipArchiveMode.Read);
    }
}
