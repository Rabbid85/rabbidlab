using System.ComponentModel;
using System.Diagnostics;

namespace RabbidLab.Server;

/// <summary>puts the client on the server itself, so it's in Devices like everything else</summary>
public interface IHereClient
{
    /// <summary>msiexec's exit code, null when it couldn't start</summary>
    Task<int?> Install(string server, string? fingerprint, CancellationToken stop);
}

public sealed class HereClient(DataFolder folder, ILogger<HereClient> log) : IHereClient
{
    public async Task<int?> Install(string server, string? fingerprint, CancellationToken stop)
    {
        var logs = Path.Combine(folder.Path, "Logs");
        Directory.CreateDirectory(logs);
        List<string> arguments =
        [
            "/i",
            ClientFiles.Msi,
            "/qn",
            "/norestart",
            $"SERVER={server}",
            "/l*v",
            Path.Combine(logs, "client-install.log"),
        ];
        if (!string.IsNullOrEmpty(fingerprint))
        {
            arguments.Add($"FINGERPRINT={fingerprint}");
        }

        try
        {
            var start = new ProcessStartInfo("msiexec.exe", arguments) { UseShellExecute = false, CreateNoWindow = true };
            using var installer = Process.Start(start);
            if (installer is null)
            {
                return null;
            }

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(TimeSpan.FromMinutes(5));
            await installer.WaitForExitAsync(limit.Token);
            return installer.ExitCode;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or OperationCanceledException)
        {
            log.LogWarning("Couldn't install the client on this server: {Problem}", e.Message);
            return null;
        }
    }
}
