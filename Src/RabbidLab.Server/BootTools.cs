using System.Diagnostics;
using System.Text;
using Microsoft.Win32;

namespace RabbidLab.Server;

/// <summary>what making boot media does outside Rabbid Lab, the tests have their own</summary>
public interface IBootTools
{
    /// <summary>only on Windows, and not in a container</summary>
    bool Supported { get; }

    /// <summary>the ADK's folder, null until its Deployment Tools and the Windows PE add-on are both there</summary>
    string? Adk();

    /// <summary>fingerprint of the HTTPS key the media trusts, null when the console has no certificate</summary>
    string? Key();

    /// <summary>folder of the imaging tool that goes on the media</summary>
    string? Tool();

    Task Download(string url, string to, CancellationToken stop);

    /// <summary>signed by Microsoft, and the signature is good</summary>
    Task<bool> FromMicrosoft(string file, CancellationToken stop);

    /// <summary>run a program and read each line it writes, gives back its exit code</summary>
    Task<int> Run(string program, string arguments, Action<string> line, TimeSpan limit, CancellationToken stop);

    /// <summary>a new folder only administrators can open. No spaces in its path, the ADK's scripts choke on them</summary>
    string WorkFolder();
}

/// <summary>the real ones on this server</summary>
public sealed class BootTools(IConfiguration config, IHttpClientFactory http) : IBootTools
{
    private const string KitsKey = @"SOFTWARE\Microsoft\Windows Kits\Installed Roots";

    public bool Supported => OperatingSystem.IsWindows() && !Product.InContainer;

    public string? Adk()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        using var registry = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
        using var roots = registry.OpenSubKey(KitsKey);
        if (roots?.GetValue("KitsRoot10") is not string kits)
        {
            return null;
        }

        var adk = Path.Combine(kits, "Assessment and Deployment Kit");
        var hasTools = File.Exists(Path.Combine(adk, "Deployment Tools", "DandISetEnv.bat"));
        var hasWindowsPe = File.Exists(Path.Combine(adk, "Windows Preinstallation Environment", "copype.cmd"));
        return hasTools && hasWindowsPe ? adk : null;
    }

    public string? Key() => ClientFiles.KeyFingerprint(config);

    public string? Tool()
    {
        var tool = Path.Combine(AppContext.BaseDirectory, "Imaging");
        return File.Exists(Path.Combine(tool, "RabbidLab-Imaging.exe")) ? tool : null;
    }

    public async Task Download(string url, string to, CancellationToken stop)
    {
        using var client = http.CreateClient();
        client.Timeout = TimeSpan.FromMinutes(10);
        await using var from = await client.GetStreamAsync(url, stop);
        await using var file = File.Create(to);
        await from.CopyToAsync(file, stop);
    }

    public async Task<bool> FromMicrosoft(string file, CancellationToken stop)
    {
        var script = $"$s = Get-AuthenticodeSignature -LiteralPath {DeviceScripts.Quote(file)}; "
            + "\"$($s.Status)|$($s.SignerCertificate.Subject)\"";
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");

        var output = "";
        var arguments = $"-NoProfile -NonInteractive -EncodedCommand {encoded}";
        await Run(powershell, arguments, line => output += line, TimeSpan.FromMinutes(2), stop);
        return output.StartsWith("Valid|", StringComparison.Ordinal)
            && output.Contains("O=Microsoft Corporation,", StringComparison.Ordinal);
    }

    public async Task<int> Run(string program, string arguments, Action<string> line, TimeSpan limit, CancellationToken stop)
    {
        var start = new ProcessStartInfo(program, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = new Process { StartInfo = start };

        // output and errors come in on two threads
        var gate = new Lock();
        void Read(object _, DataReceivedEventArgs e)
        {
            if (e.Data is not null)
            {
                lock (gate)
                {
                    line(e.Data);
                }
            }
        }

        process.OutputDataReceived += Read;
        process.ErrorDataReceived += Read;
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(limit);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
        return process.ExitCode;
    }

    public string WorkFolder()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var path = Path.Combine(windows, "Temp", $"rlboot-{Guid.NewGuid():N}");
        DataFolder.CreateLocked(path);
        return path;
    }
}
