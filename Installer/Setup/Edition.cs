using System;
using System.IO;

namespace RabbidLab.Setup;

/// <summary>the release or Dev (-p:Dev=true); both can be on one computer, so nothing they own is shared</summary>
public static class Edition
{
#if DEV
    public static readonly bool Dev = true;
    public const string Name = "Rabbid Lab Dev";

    /// <summary>the service, and the entry in Settings > Apps</summary>
    public const string Id = "RabbidLabDev";

    public const int DefaultPort = 8421;

    // no "Rabbid Lab" in it, the release finds its own certificate by a subject with that in it
    public const string CertSubject = "CN=RabbidLab-Dev";

    /// <summary>release.json of the newest dev build</summary>
    public const string Updates = Downloads + "dev-latest/release.json";
#else
    public static readonly bool Dev = false;
    public const string Name = "Rabbid Lab";

    /// <summary>the service, and the entry in Settings > Apps</summary>
    public const string Id = "RabbidLab";

    public const int DefaultPort = 8420;
    public const string CertSubject = "CN=Rabbid Lab";

    /// <summary>release.json of the newest release</summary>
    public const string Updates = Repository + "/releases/latest/download/release.json";
#endif

    /// <summary>the last page's next step after a new installation</summary>
    public const string FirstSignIn = "Open Rabbid Lab to complete the setup. Create an administrator account, or connect Rabbid Lab to Active Directory.";

    public const string Repository = "https://github.com/Rabbid85/rabbidlab";

    /// <summary>nothing is downloaded from outside this address</summary>
    public const string Downloads = Repository + "/releases/download/";

    public static readonly string ProgramDir = Path.Combine(Folder(Environment.SpecialFolder.ProgramFiles), Name);
    public static readonly string DataDir = Path.Combine(Folder(Environment.SpecialFolder.CommonApplicationData), Name);

    public static readonly string StartMenuShortcut = Path.Combine(Folder(Environment.SpecialFolder.CommonPrograms), Name + ".lnk");
    public static readonly string DesktopShortcut = Path.Combine(Folder(Environment.SpecialFolder.CommonDesktopDirectory), Name + ".lnk");

    /// <summary>older versions made a Start menu folder and a .url on the desktop</summary>
    public static readonly string OldStartMenuDir = Path.Combine(Folder(Environment.SpecialFolder.CommonPrograms), Name);
    public static readonly string OldDesktopShortcut = Path.Combine(Folder(Environment.SpecialFolder.CommonDesktopDirectory), Name + ".url");

    private static string Folder(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);
}
