using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using System.Windows.Forms;

namespace RabbidLab.Client;

/// <summary>starts this program once more, Windows asks for an administrator first</summary>
internal static class Elevation
{
    public static bool IsAdministrator()
    {
        using var person = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(person).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>throws Win32Exception when they say no</summary>
    public static Process Start(string arguments) =>
        Process.Start(new ProcessStartInfo(Application.ExecutablePath, arguments) { Verb = "runas", UseShellExecute = true })!;

    /// <summary>nothing happens when they say no</summary>
    public static void TryStart(string arguments)
    {
        try
        {
            using var elevated = Start(arguments);
        }
        catch (Win32Exception)
        {
            // they said no
        }
    }
}
