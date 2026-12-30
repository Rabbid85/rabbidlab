using System.Text.RegularExpressions;
using static RabbidLab.Server.DeviceScripts;

namespace RabbidLab.Server;

/// <summary>add, remove or testpage. Way is only for add: ipp, url, tcpip, lpr or share</summary>
public sealed record PrinterForm(
    string? Action,
    string? Name,
    string? Way = null,
    string? Address = null,
    int? Port = null,
    string? Queue = null,
    string? Url = null,
    string? Share = null,
    string? Driver = null,
    string? Inf = null);

/// <summary>the scripts for a computer's printers. They run as SYSTEM, so a printer is there for everybody on it</summary>
public static partial class PrinterActions
{
    private const int RawPort = 9100;
    private const int MaxName = 200;
    private const int MaxAddress = 255;
    private const int MaxPath = 260;
    private const int MaxQueue = 100;
    private const int MaxUrl = 500;

    private const string StopIfInstalled =
        """if (Get-Printer -Name $name -ErrorAction SilentlyContinue) { "$name is already installed on this computer."; exit 0 }""";

    /// <summary>the step to run, or why there is none</summary>
    public static (JobStep? Step, string? Problem) Make(PrinterForm? form)
    {
        var name = form?.Name?.Trim() ?? "";
        switch (form?.Action)
        {
            // a shared printer has its own name already
            case "add" when form.Way == "share":
                return AddShare(form);
            case "add" or "remove" or "testpage" when !IsPlain(name, MaxName):
                return (null, "Enter a printer name.");
            case "add":
                return Add(form, name);
            case "remove":
                return (Remove(name), null);
            case "testpage":
                return (TestPage(name), null);
            default:
                return (null, "Specify an action for the printer.");
        }
    }

    private static (JobStep?, string?) Add(PrinterForm form, string name) => form.Way switch
    {
        "ipp" => AddByUrl(form, name, "-IppURL"),
        "url" => AddByUrl(form, name, "-DeviceURL"),
        "tcpip" or "lpr" => AddByPort(form, name),
        _ => (null, "Specify how to add the printer."),
    };

    private static (JobStep?, string?) AddByUrl(PrinterForm form, string name, string option)
    {
        var isIpp = form.Way == "ipp";
        var url = form.Url?.Trim() ?? "";
        var address = form.Address?.Trim() ?? "";
        if (isIpp && url.Length == 0 && IsHost(address))
        {
            url = $"http://{address}:631/ipp/print";
        }

        if (!IsPrinterUrl(url))
        {
            return (null, isIpp
                ? "Enter the printer's IP address, host name or IPP URL, for example http://192.168.3.20:631/ipp/print."
                : "Enter the printer's device URL, for example http://192.168.3.20:80/WebServices/Device.");
        }

        var step = Step($"Add the printer {name}", 5, $$"""
            $ErrorActionPreference = 'Stop'
            $name = {{Quote(name)}}
            {{StopIfInstalled}}
            Add-Printer -Name $name {{option}} {{Quote(url)}}
            "Added $name."
            """);
        return (step, null);
    }

    private static (JobStep?, string?) AddByPort(PrinterForm form, string name)
    {
        var address = form.Address?.Trim() ?? "";
        if (!IsHost(address))
        {
            return (null, "Enter the printer's IP address or host name, for example 192.168.3.20.");
        }

        var driver = form.Driver?.Trim() ?? "";
        if (!IsPlain(driver, MaxName))
        {
            return (null, "Select a driver.");
        }

        var inf = form.Inf?.Trim() ?? "";
        if (inf.Length > 0 && (!IsPlain(inf, MaxPath) || !inf.EndsWith(".inf", StringComparison.OrdinalIgnoreCase)))
        {
            return (null, @"The driver file must be an .inf file, for example \\server\drivers\hp\hpcu250u.inf.");
        }

        var queue = form.Queue?.Trim() ?? "";
        if (form.Way == "lpr" && !IsPlain(queue, MaxQueue))
        {
            return (null, "Enter the LPR queue name, for example lp or PASSTHRU.");
        }

        var (port, addPort) = form.Way == "lpr" ? LprPort(address, queue) : TcpPort(address, form.Port);
        var step = Step($"Add the printer {name}", 10, $$"""
            $ErrorActionPreference = 'Stop'
            $name = {{Quote(name)}}
            $driver = {{Quote(driver)}}
            {{StopIfInstalled}}
            {{(inf.Length > 0 ? AddDriver(inf) : "")}}
            if (-not (Get-PrinterDriver -Name $driver -ErrorAction SilentlyContinue)) { Add-PrinterDriver -Name $driver }
            if (-not (Get-PrinterPort -Name {{Quote(port)}} -ErrorAction SilentlyContinue)) { {{addPort}} }
            Add-Printer -Name $name -DriverName $driver -PortName {{Quote(port)}}
            "Added $name with $driver."
            """);
        return (step, null);
    }

    private static (string Name, string Command) TcpPort(string address, int? wanted)
    {
        var number = wanted is > 0 and < 65536 ? wanted.Value : RawPort;
        var name = number == RawPort ? $"IP_{address}" : $"IP_{address}_{number}";
        return (name, $"Add-PrinterPort -Name {Quote(name)} -PrinterHostAddress {Quote(address)} -PortNumber {number}");
    }

    private static (string Name, string Command) LprPort(string address, string queue)
    {
        var name = $"LPR_{address}_{queue}";
        var command = $"Add-PrinterPort -Name {Quote(name)} -LprHostAddress {Quote(address)} -LprQueueName {Quote(queue)} -LprByteCounting";
        return (name, command);
    }

    // 259 is already there, 3010 wants a restart
    private static string AddDriver(string inf) => $$"""
        $said = & { $ErrorActionPreference = 'Continue'; pnputil.exe /add-driver {{Quote(inf)}} /install 2>&1 | Out-String }
        if ($LASTEXITCODE -ne 0 -and $LASTEXITCODE -ne 259 -and $LASTEXITCODE -ne 3010) { $said; "pnputil could not add the driver file (exit code $LASTEXITCODE)."; exit 1 }
        """;

    // for the whole computer, and Windows only shows it after the spooler restarts
    private static (JobStep?, string?) AddShare(PrinterForm form)
    {
        var share = form.Share?.Trim() ?? "";
        if (!SharePath().IsMatch(share))
        {
            return (null, @"Enter the shared printer as \\server\printer.");
        }

        var step = Step($"Add the printer {share}", 10, $$"""
            $ErrorActionPreference = 'Stop'
            $share = {{Quote(share)}}
            Start-Process rundll32.exe -ArgumentList "printui.dll,PrintUIEntry /ga /n`"$share`"" -Wait
            Restart-Service -Name Spooler -Force
            "Added $share for all users on this computer. Users get it at their next sign-in."
            """);
        return (step, null);
    }

    private static JobStep Remove(string name) => Step($"Remove the printer {name}", 5, $$"""
        $ErrorActionPreference = 'Stop'
        $name = {{Quote(name)}}
        if ($name.StartsWith('\\')) {
            Start-Process rundll32.exe -ArgumentList "printui.dll,PrintUIEntry /gd /n`"$name`"" -Wait
            Restart-Service -Name Spooler -Force
            "Removed $name from this computer. It is removed for each user at their next sign-in."
            exit 0
        }
        if (-not (Get-Printer -Name $name -ErrorAction SilentlyContinue)) { "No printer named $name on this computer."; exit 1 }
        Remove-Printer -Name $name
        "Removed $name."
        """);

    private static JobStep TestPage(string name) => Step($"Print a test page on {name}", 3, $$"""
        $ErrorActionPreference = 'Stop'
        $name = {{Quote(name)}}
        $printer = Get-CimInstance Win32_Printer | Where-Object { $_.Name -eq $name } | Select-Object -First 1
        if (-not $printer) { "No printer named $name on this computer."; exit 1 }
        $result = Invoke-CimMethod -InputObject $printer -MethodName PrintTestPage
        if ($result.ReturnValue -ne 0) { "Windows could not print the test page (error $($result.ReturnValue))."; exit 1 }
        "Sent a test page to $name."
        """);

    private static JobStep Step(string title, int minutes, string text) => new()
    {
        Title = title,
        Language = PowerShell,
        Minutes = minutes,
        Text = Clean(text),
    };

    private static bool IsPlain(string text, int longest) => text.Length > 0 && text.Length <= longest && !text.Any(char.IsControl);

    private static bool IsHost(string text) => IsPlain(text, MaxAddress) && HostOrIp().IsMatch(text);

    private static bool IsPrinterUrl(string text) =>
        text.Length <= MaxUrl
        && !text.Any(char.IsControl)
        && Uri.TryCreate(text, UriKind.Absolute, out var url)
        && url.Scheme is "http" or "https" or "ipp" or "ipps";

    [GeneratedRegex(@"^([A-Za-z0-9]([A-Za-z0-9\-\.]{0,251}[A-Za-z0-9])?|\[?[0-9A-Fa-f:\.]{2,45}\]?)$")]
    private static partial Regex HostOrIp();

    [GeneratedRegex(@"^\\\\[^\\/:*?""<>|\s][^\\/:*?""<>|]{0,253}\\[^\\/:*?""<>|]{1,256}$")]
    private static partial Regex SharePath();
}
