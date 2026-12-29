using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace RabbidLab.Server;

public sealed record PackageRead(string Type, string? Name, string? Version, string? Publisher, string? ProductCode);

/// <summary>reads the name, version and product code out of an installer on a share</summary>
public static class InstallerFile
{
    public static async Task<(PackageRead? Read, string? Problem)> ReadAsync(string path, CancellationToken stop)
    {
        if (!OperatingSystem.IsWindows())
        {
            return (null, "The server can read installers only on Windows.");
        }
        if (PackageSettings.BadPath(path, "installer path") is { } problem)
        {
            return (null, problem);
        }

        // a dead share hangs for a minute, nobody waits that long
        var reading = Task.Run(() => Read(path.Trim()), stop);
        if (await Task.WhenAny(reading, Task.Delay(TimeSpan.FromSeconds(15), stop)) != reading)
        {
            return (null, "The share did not answer within 15 seconds.");
        }
        return await reading;
    }

    private static (PackageRead? Read, string? Problem) Read(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                var account = $"{Environment.UserDomainName}\\{Environment.MachineName}$";
                return (null, $"The server could not find {path}, or cannot read the share. It reads it as {account}.");
            }
            return path.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) ? ReadMsi(path) : ReadExe(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (null, $"The server could not read {path}: {e.Message.Trim()}");
        }
    }

    private static (PackageRead? Read, string? Problem) ReadExe(string path)
    {
        var info = FileVersionInfo.GetVersionInfo(path);
        return (new PackageRead(
            path.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase) ? DeviceApps.Script : DeviceApps.Exe,
            PlainText.Line(info.ProductName, 80),
            PlainText.Line(info.ProductVersion, 80),
            PlainText.Line(info.CompanyName, 80),
            null), null);
    }

    private static (PackageRead? Read, string? Problem) ReadMsi(string path)
    {
        // IntPtr.Zero opens it read only
        if (MsiOpenDatabaseW(path, IntPtr.Zero, out var database) != 0)
        {
            return (null, "The file is not a Windows Installer package the server can open.");
        }

        try
        {
            return (new PackageRead(
                DeviceApps.Msi,
                Property(database, "ProductName"),
                Property(database, "ProductVersion"),
                Property(database, "Manufacturer"),
                Property(database, "ProductCode")?.ToUpperInvariant()), null);
        }
        finally
        {
            MsiCloseHandle(database);
        }
    }

    private static string? Property(IntPtr database, string name)
    {
        if (MsiDatabaseOpenViewW(database, $"SELECT `Value` FROM `Property` WHERE `Property`='{name}'", out var view) != 0)
        {
            return null;
        }

        try
        {
            if (MsiViewExecute(view, IntPtr.Zero) != 0 || MsiViewFetch(view, out var record) != 0)
            {
                return null;
            }

            try
            {
                uint size = 512;
                var text = new StringBuilder((int)size);
                return MsiRecordGetStringW(record, 1, text, ref size) == 0 ? PlainText.Line(text.ToString(), 80) : null;
            }
            finally
            {
                MsiCloseHandle(record);
            }
        }
        finally
        {
            MsiCloseHandle(view);
        }
    }

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiOpenDatabaseW(string path, IntPtr persist, out IntPtr database);

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiDatabaseOpenViewW(IntPtr database, string query, out IntPtr view);

    [DllImport("msi.dll")]
    private static extern uint MsiViewExecute(IntPtr view, IntPtr record);

    [DllImport("msi.dll")]
    private static extern uint MsiViewFetch(IntPtr view, out IntPtr record);

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiRecordGetStringW(IntPtr record, uint field, StringBuilder value, ref uint size);

    [DllImport("msi.dll")]
    private static extern uint MsiCloseHandle(IntPtr handle);
}
