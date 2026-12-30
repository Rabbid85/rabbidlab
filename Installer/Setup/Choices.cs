using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace RabbidLab.Setup;

/// <summary>everything Setup asks: what it was installed with, then the answer file, then the command line</summary>
public sealed class Choices
{
    /// <summary>after an address whose name has to be added to DNS by hand</summary>
    public const string NeedsRecord = " (requires DNS record)";

    /// <summary>what people see on their computers, Contoso for Contoso Client; empty is Rabbid Lab's own name</summary>
    public string InstallName = "";
    public string InstallDir = Edition.ProgramDir;
    public int Port = Edition.DefaultPort;
    public bool Https = true;
    public bool Firewall = true;

    /// <summary>port 80 sends browsers on to the console; never in Dev, port 80 is the release's</summary>
    public bool Redirect = !Edition.Dev;

    /// <summary>part of the subject of a certificate that's already here; empty has Setup make one</summary>
    public string CertificateSubject = "";

    /// <summary>a second name for the console, rabbidlab or lab.home.lan</summary>
    public string ExtraName = "";
    public bool AddToDns;

    /// <summary>the second name already leads here</summary>
    public bool NameInDns;
    public bool StartMenu = true;
    public bool Desktop = true;

    /// <summary>excludes Rabbid Lab from Defender's attack surface reduction rules when they would block it</summary>
    public bool AllowInDefender = true;

    /// <summary>the answer file that was read, or null</summary>
    public string ConfigFile;

    /// <summary>it was named with /config=, not just found next to Setup</summary>
    public bool ConfigNamed;
    public bool Quiet;
    public bool AcceptLicense;
    public string Company;

    /// <summary>null on a new installation</summary>
    public string InstalledVersion;

    private string installedDir;

    public string Scheme => Https ? "https" : "http";

    public string LocalUrl => $"{Scheme}://localhost:{Port}/";

    /// <summary>rabbidlab.contoso.local for rabbidlab in that domain</summary>
    public string ExtraFullName
    {
        get
        {
            var isComplete = ExtraName.Length == 0 || ExtraName.Contains(".") || ThisComputer.Domain.Length == 0;
            return isComplete ? ExtraName : ExtraName + "." + ThisComputer.Domain;
        }
    }

    public static Choices Load(string[] args)
    {
        var choices = new Choices();
        choices.ReadInstalled();
        choices.ReadAnswerFile(CommandLine.ValueOf(args, "config"));
        foreach (var arg in args)
        {
            choices.ReadSwitch(arg);
        }

        choices.Redirect &= !Edition.Dev;

        // an update stays in its folder, whatever the answer file says
        if (choices.InstalledVersion != null && choices.installedDir != null)
        {
            choices.InstallDir = choices.installedDir;
        }

        return choices;
    }

    /// <summary>back to what it's installed with, for an update with the current settings</summary>
    public void UseInstalledSettings()
    {
        ReadInstalled();
        AddToDns = false;
    }

    /// <summary>why these answers don't work, or null; the last check before anything on the computer changes</summary>
    public string Problem()
    {
        if (Port < 1 || Port > 65535)
        {
            return $"Enter a port number between 1 and 65535. The default port is {Edition.DefaultPort}.";
        }

        // an update repairs whatever is in its folder
        if (InstalledVersion != null)
        {
            return null;
        }

        if (!IsFullPath(InstallDir))
        {
            return "Enter the full path of the folder, such as C:\\Program Files\\Rabbid Lab.";
        }

        if (ExtraName.Length > 0 && !IsDnsName(ExtraName))
        {
            return "The host name is not valid. Enter a name such as rabbidlab or lab.home.lan, or leave the field blank.";
        }

        return ProgramFolder.Problem(InstallDir) ?? InstallNameProblem(InstallName);
    }

    /// <summary>every address the console will have, and what kind it is</summary>
    public List<(string Url, string What)> Urls()
    {
        var urls = new List<(string, string)>();

        void Add(string host, string what) => urls.Add(($"{Scheme}://{host}:{Port}", what));

        if (ExtraName.Length > 0)
        {
            var missing = AddToDns || NameInDns ? "" : NeedsRecord;
            Add(ExtraName, "Host name" + missing);
            if (ExtraFullName != ExtraName)
            {
                Add(ExtraFullName, "Full host name" + missing);
            }
        }

        Add(ThisComputer.ShortName, "Computer name");
        if (ThisComputer.FullName != ThisComputer.ShortName)
        {
            Add(ThisComputer.FullName, "Full computer name");
        }

        foreach (var address in ThisComputer.Addresses())
        {
            Add(address, "IP address");
        }

        return urls;
    }

    /// <summary>40 characters on one line, the console has the same limit</summary>
    public static string InstallNameProblem(string name)
    {
        var isUsable = name.Trim().Length <= 40 && !name.Any(char.IsControl);
        return isUsable ? null : "The name on people's computers can be up to 40 characters on one line.";
    }

    public static bool IsDnsName(string name) => name.Length <= 253 && name.Split('.').All(IsDnsLabel);

    /// <summary>false for one Windows can't use too, such as a path pasted with its quotes</summary>
    public static bool IsFullPath(string folder)
    {
        try
        {
            return Path.IsPathRooted(folder);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static bool IsDnsLabel(string label)
    {
        return label.Length > 0
            && label.Length <= 63
            && label.All(letter => char.IsLetterOrDigit(letter) || letter == '-')
            && label[0] != '-'
            && label[label.Length - 1] != '-';
    }

    private void ReadInstalled()
    {
        using var saved = Registry.LocalMachine.OpenSubKey(Registration.SavedKey);
        if (saved == null)
        {
            return;
        }

        // an early version saved only some of these, and always used HTTPS
        bool IsOn(string name) => (saved.GetValue(name) as int? ?? 1) == 1;

        installedDir = saved.GetValue("InstallDir") as string;
        InstallDir = installedDir ?? InstallDir;
        InstalledVersion = saved.GetValue("Version") as string;
        Port = saved.GetValue("Port") as int? ?? Port;
        Https = IsOn("Https");
        Firewall = IsOn("Firewall");
        Redirect = IsOn("Redirect") && !Edition.Dev;
        StartMenu = IsOn("StartMenu");
        Desktop = IsOn("Desktop");
        CertificateSubject = saved.GetValue("CertificateSubject") as string ?? "";
        ExtraName = saved.GetValue("ExtraName") as string ?? "";
    }

    private void ReadAnswerFile(string named)
    {
        ConfigNamed = !string.IsNullOrEmpty(named);
        var file = ConfigNamed ? Path.GetFullPath(named) : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "RabbidLab.xml");
        if (File.Exists(file))
        {
            AnswerFile.Read(file, this);
            ConfigFile = file;
        }
        else if (ConfigNamed)
        {
            throw new FileNotFoundException($"The answer file {file} does not exist.");
        }
    }

    private void ReadSwitch(string arg)
    {
        var (name, value) = CommandLine.Split(arg);
        switch (name)
        {
            case "port":
                Port = int.TryParse(value, out var port) ? port : Port;
                break;
            case "http":
                Https = false;
                break;
            case "nofirewall":
                Firewall = false;
                break;
            case "noredirect":
                Redirect = false;
                break;
            case "certsubject":
                CertificateSubject = value;
                break;
            case "name":
                ExtraName = value.Trim().ToLowerInvariant();
                break;
            case "adddns":
                AddToDns = true;
                break;
            case "dir":
                InstallDir = value;
                break;
            case "installname":
                InstallName = value.Trim();
                break;
            case "nostartmenu":
                StartMenu = false;
                break;
            case "nodesktop":
                Desktop = false;
                break;
            case "desktop":
                Desktop = true;
                break;
            case "nodefender":
                AllowInDefender = false;
                break;
        }
    }
}
