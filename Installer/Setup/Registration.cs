using System;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace RabbidLab.Setup;

/// <summary>the entry in Settings > Apps, and the answers the next Setup starts from</summary>
internal static class Registration
{
    /// <summary>the console reads these too, so the names stay</summary>
    public const string SavedKey = @"SOFTWARE\Rabbid\" + Edition.Name;

    private const string VendorKey = @"SOFTWARE\Rabbid";
    private const string AppsKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + Edition.Id;

    public static void Save(Choices choices, DnsAliases aliases)
    {
        // an update keeps the name the console last gave it
        var isNamed = choices.InstalledVersion == null && choices.InstallName.Trim().Length > 0;
        SaveApp(choices, isNamed);
        SaveAnswers(choices, isNamed, aliases);
    }

    public static void Remove()
    {
        Registry.LocalMachine.DeleteSubKeyTree(AppsKey, throwOnMissingSubKey: false);
        Registry.LocalMachine.DeleteSubKeyTree(SavedKey, throwOnMissingSubKey: false);
        if (IsVendorKeyEmpty())
        {
            Registry.LocalMachine.DeleteSubKey(VendorKey, throwOnMissingSubKey: false);
        }
    }

    // the entries already in the log stay
    public static void RemoveEventSources()
    {
        var sources = Edition.Dev ? new[] { Edition.Name } : new[] { "RabbidLab.Server", "Rabbid Lab", "RabbidLab" };
        foreach (var source in sources)
        {
            var key = @"SYSTEM\CurrentControlSet\Services\EventLog\Application\" + source;
            Registry.LocalMachine.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
        }
    }

    private static void SaveApp(Choices choices, bool isNamed)
    {
        var setup = ProgramFolder.Setup(choices.InstallDir);
        using var key = Registry.LocalMachine.CreateSubKey(AppsKey);
        var name = isNamed
            ? $"{choices.InstallName.Trim()} Server ({Edition.Name})"
            : key.GetValue("DisplayName") as string ?? $"{Edition.Name} Server";

        key.SetValue("DisplayName", name);
        key.SetValue("DisplayVersion", Engine.Version);
        key.SetValue("Publisher", "Rabbid");
        key.SetValue("DisplayIcon", ProgramFolder.Icon(choices.InstallDir));
        key.SetValue("InstallLocation", choices.InstallDir);
        key.SetValue("UninstallString", $"\"{setup}\" /uninstall");
        key.SetValue("QuietUninstallString", $"\"{setup}\" /uninstall /quiet");
        key.SetValue("URLInfoAbout", Edition.Repository);
        key.SetValue("HelpLink", Edition.Repository + "/issues");
        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
        key.SetValue("EstimatedSize", (int) (FolderSize(choices.InstallDir) / 1024), RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    private static void SaveAnswers(Choices choices, bool isNamed, DnsAliases aliases)
    {
        using var key = Registry.LocalMachine.CreateSubKey(SavedKey);

        void SaveYesNo(string name, bool value) => key.SetValue(name, value ? 1 : 0, RegistryValueKind.DWord);

        key.SetValue("Version", Engine.Version);
        key.SetValue("InstallDir", choices.InstallDir);
        key.SetValue("Port", choices.Port, RegistryValueKind.DWord);
        SaveYesNo("Https", choices.Https);
        SaveYesNo("Firewall", choices.Firewall);
        SaveYesNo("Redirect", choices.Redirect);
        SaveYesNo("StartMenu", choices.StartMenu);
        SaveYesNo("Desktop", choices.Desktop);
        key.SetValue("CertificateSubject", choices.CertificateSubject);
        key.SetValue("ExtraName", choices.ExtraName);

        if (aliases.Added != null)
        {
            key.SetValue("DnsAlias", aliases.Added);
        }
        else if (aliases.IsPreviousGone)
        {
            key.DeleteValue("DnsAlias", throwOnMissingValue: false);
        }

        // the console moves it into its own settings when it first starts
        if (isNamed)
        {
            key.SetValue("InstallName", choices.InstallName.Trim());
        }
    }

    private static bool IsVendorKeyEmpty()
    {
        using var vendor = Registry.LocalMachine.OpenSubKey(VendorKey);
        return vendor != null && vendor.SubKeyCount == 0 && vendor.ValueCount == 0;
    }

    private static long FolderSize(string folder) =>
        new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length);
}
