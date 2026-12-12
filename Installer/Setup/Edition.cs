using System;
using System.IO;

namespace RabbidLab.Setup
{
    /// <summary>Release or Dev (-p:Dev=true, build.ps1 -Dev). Dev installs side by side with its own service, folders, port, shortcuts, firewall rule and cert, and never takes port 80.</summary>
    public static class Edition
    {
#if DEV
        public static readonly bool Dev = true;
        public const string Name = "Rabbid Lab Dev";
        /// <summary>The service's name, and the name of its entry in Settings > Apps.</summary>
        public const string Id = "RabbidLabDev";
        public const int DefaultPort = 8421;
        /// <summary>Without "Rabbid Lab" in it: the release looks for its certificate by a subject containing that.</summary>
        public const string CertSubject = "CN=RabbidLab-Dev";
        /// <summary>The newest dev build's manifest: the dev-latest pre-release's release.json (Installer\dev.sh).</summary>
        public const string Updates = Downloads + "dev-latest/release.json";
#else
        public static readonly bool Dev = false;
        public const string Name = "Rabbid Lab";
        public const string Id = "RabbidLab";
        public const int DefaultPort = 8420;
        public const string CertSubject = "CN=Rabbid Lab";
        /// <summary>The newest release's manifest: GitHub's own link to the newest release's files (Installer\publish.sh).</summary>
        public const string Updates = Repository + "/releases/latest/download/release.json";
#endif

        /// <summary>What an install with no saved answers (made by hand) is assumed to use: HTTPS.</summary>
        public const bool EarlierHttps = true;

        /// <summary>What to do once a new installation is done, on Setup's last page.</summary>
        public const string FirstSignIn = "Open Rabbid Lab to complete the setup. Create an administrator account, or connect Rabbid Lab to Active Directory.";

        /// <summary>GitHub repo the updates come from. Setup installs a newer release only if it carries the release signature.</summary>
        public const string Repository = "https://github.com/Rabbid85/rabbidlab";

        /// <summary>Where every release's files are: only a download under here is ever fetched.</summary>
        public const string Downloads = Repository + "/releases/download/";

        public static readonly string ProgramDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Name);
        public static readonly string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Name);
        /// <summary>The one shortcut in the Start menu, and the one on the desktop: each checks the service and opens the console.</summary>
        public static readonly string StartMenuShortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), Name + ".lnk");
        public static readonly string DesktopShortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), Name + ".lnk");
        /// <summary>Leftovers from before 1.1.40, removed when found: the four-shortcut Start menu folder and the desktop .url.</summary>
        public static readonly string OldStartMenuDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), Name);
        public static readonly string OldDesktopShortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), Name + ".url");
    }
}
