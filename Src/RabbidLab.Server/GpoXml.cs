using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace RabbidLab.Server;

/// <summary>Group Policy Preferences files, same as GPMC writes them</summary>
public static class GpoXml
{
    private const string AsrKey = @"SOFTWARE\Policies\Microsoft\Windows Defender\Windows Defender Exploit Guard\ASR";
    private const string LocalSystem = @"NT AUTHORITY\System";

    /// <summary>an immediate task that installs the client as SYSTEM, does nothing where it's already there</summary>
    public static byte[] InstallTask(string msiPath, ClientInstaller installer, DateTime now)
    {
        // GPP skips a task name it's seen before, and Server 2016 never cleans up, so each one gets its own
        var name = $"Install the Rabbid Lab client {now:yyyyMMdd-HHmmss}";

        return Bytes(new XElement(
            "ScheduledTasks",
            new XAttribute("clsid", "{CC63F200-7309-4ba0-B154-A71CD118DBCC}"),
            new XElement(
                "ImmediateTaskV2",
                new XAttribute("clsid", "{9756B581-76EC-4169-9AFC-0CA8D43ADB5F}"),
                new XAttribute("name", name),
                new XAttribute("image", "0"),
                new XAttribute("changed", Changed(now)),
                new XAttribute("uid", NewUid()),
                new XAttribute("userContext", "0"),
                new XAttribute("removePolicy", "0"),
                new XElement(
                    "Properties",
                    new XAttribute("action", "C"),
                    new XAttribute("name", name),
                    new XAttribute("runAs", LocalSystem),
                    new XAttribute("logonType", "S4U"),
                    TaskItself(InstallCommand(msiPath, installer))))));
    }

    /// <summary>stops Defender's attack surface rules from blocking the client</summary>
    public static byte[] AsrExclusions(string[] paths, DateTime now) => Bytes(new XElement(
        "RegistrySettings",
        new XAttribute("clsid", "{A3CCFC41-DFDB-43a5-8D26-0FE8B954DA51}"),
        RegistryItem(17, now, AsrKey, ("ExploitGuard_ASR_ASROnlyExclusions", "REG_DWORD", "00000001")),
        paths.Select(path => RegistryItem(7, now, $@"{AsrKey}\ASROnlyExclusions", (path, "REG_SZ", "0")))));

    private static string InstallCommand(string msiPath, ClientInstaller installer)
    {
        var command = $"/c if not exist \"{DirectoryTools.ClientExe}\" msiexec.exe /i \"{msiPath}\" /qn /norestart"
            + $" /l*v \"%windir%\\{InstallLog.File}\" SERVER={installer.Server}";
        return string.IsNullOrEmpty(installer.Fingerprint) ? command : $"{command} FINGERPRINT={installer.Fingerprint}";
    }

    private static XElement TaskItself(string arguments) => new(
        "Task",
        new XAttribute("version", "1.3"),
        new XElement(
            "RegistrationInfo",
            new XElement("Author", Product.Title),
            new XElement("Description", "Installs the Rabbid Lab client on computers that do not have it.")),
        new XElement(
            "Principals",
            new XElement(
                "Principal",
                new XAttribute("id", "Author"),
                new XElement("UserId", LocalSystem),
                new XElement("LogonType", "S4U"),
                new XElement("RunLevel", "HighestAvailable"))),
        TaskSettings(),
        new XElement(
            "Triggers",
            new XElement(
                "TimeTrigger",
                new XElement("StartBoundary", "%LocalTimeXmlEx%"),
                new XElement("EndBoundary", "%LocalTimeXmlEx%"),
                new XElement("Enabled", "true"))),
        new XElement(
            "Actions",
            new XAttribute("Context", "Author"),
            new XElement(
                "Exec",
                new XElement("Command", "cmd.exe"),
                new XElement("Arguments", arguments))));

    private static XElement TaskSettings() => new(
        "Settings",
        new XElement(
            "IdleSettings",
            new XElement("Duration", "PT10M"),
            new XElement("WaitTimeout", "PT1H"),
            new XElement("StopOnIdleEnd", "false"),
            new XElement("RestartOnIdle", "false")),
        new XElement("MultipleInstancesPolicy", "IgnoreNew"),
        new XElement("DisallowStartIfOnBatteries", "false"),
        new XElement("StopIfGoingOnBatteries", "false"),
        new XElement("AllowHardTerminate", "true"),
        new XElement("StartWhenAvailable", "true"),
        new XElement("RunOnlyIfNetworkAvailable", "false"),
        new XElement("AllowStartOnDemand", "true"),
        new XElement("Enabled", "true"),
        new XElement("Hidden", "false"),
        new XElement("RunOnlyIfIdle", "false"),
        new XElement("WakeToRun", "false"),
        new XElement("ExecutionTimeLimit", "PT1H"),
        new XElement("Priority", "7"),
        new XElement("DeleteExpiredTaskAfter", "PT0S"));

    private static XElement RegistryItem(int icon, DateTime now, string key, (string Name, string Type, string Data) value) => new(
        "Registry",
        new XAttribute("clsid", "{9CD4B2F4-923D-47f5-A062-E897DD1DAD50}"),
        new XAttribute("name", value.Name),
        new XAttribute("status", value.Name),
        new XAttribute("image", icon),
        new XAttribute("changed", Changed(now)),
        new XAttribute("uid", NewUid()),
        new XElement(
            "Properties",
            new XAttribute("action", "U"),
            new XAttribute("displayDecimal", value.Type == "REG_DWORD" ? "1" : "0"),
            new XAttribute("default", "0"),
            new XAttribute("hive", "HKEY_LOCAL_MACHINE"),
            new XAttribute("key", key),
            new XAttribute("name", value.Name),
            new XAttribute("type", value.Type),
            new XAttribute("value", value.Data)));

    private static string Changed(DateTime now) => now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static string NewUid() => $"{{{Guid.NewGuid().ToString().ToUpperInvariant()}}}";

    private static byte[] Bytes(XElement root)
    {
        var declaration = new XDeclaration("1.0", "utf-8", null);
        return Encoding.UTF8.GetBytes(declaration + root.ToString(SaveOptions.DisableFormatting));
    }
}
