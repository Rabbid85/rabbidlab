using System;
using System.IO;
using System.Runtime.InteropServices;

namespace RabbidLab.Setup;

/// <summary>the Start menu and desktop shortcuts; both check the service first, then open the console</summary>
internal static class Shortcuts
{
    private const int IconsChanged = 0x08000000;

    public static void Create(Choices choices, SetupLog log)
    {
        Remove();
        if (choices.StartMenu)
        {
            Write(Edition.StartMenuShortcut, choices);
            log.Write("Created the Start menu shortcut.");
        }

        if (choices.Desktop)
        {
            Write(Edition.DesktopShortcut, choices);
            log.Write("Created a desktop shortcut.");
        }

        // explorer shows the old version's icon until it's told
        SHChangeNotify(IconsChanged, 0, IntPtr.Zero, IntPtr.Zero);
    }

    public static void Remove()
    {
        if (Directory.Exists(Edition.OldStartMenuDir))
        {
            Directory.Delete(Edition.OldStartMenuDir, recursive: true);
        }

        foreach (var shortcut in new[] { Edition.StartMenuShortcut, Edition.DesktopShortcut, Edition.OldDesktopShortcut })
        {
            if (File.Exists(shortcut))
            {
                File.Delete(shortcut);
            }
        }
    }

    private static void Write(string path, Choices choices)
    {
        const int minimized = 7;
        var server = ProgramFolder.Server(choices.InstallDir);

        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic link = shell.CreateShortcut(path);
        link.TargetPath = server;
        link.Arguments = $"--open {choices.LocalUrl}";
        link.Description = $"Open {Edition.Name}";
        link.WorkingDirectory = Path.GetDirectoryName(server);
        link.WindowStyle = minimized;
        link.IconLocation = ProgramFolder.Icon(choices.InstallDir) + ",0";
        link.Save();
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
}
