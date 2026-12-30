using System;
using System.IO;
using System.Security;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RabbidLab.Client;

/// <summary>old clients turned their icon on in the taskbar settings, this turns it off once</summary>
internal sealed class TaskbarSwitch
{
    private const string DoneValue = "TaskbarIcon";
    private const string ShownValue = "IsPromoted";
    private const int MostTries = 12;

    private int tries;
    private bool isDone;

    /// <summary>true when it changed, Windows only looks when the icon is added again</summary>
    public bool TurnOff()
    {
        if (isDone)
        {
            return false;
        }

        try
        {
            using var ours = Registry.CurrentUser.CreateSubKey(Tray.UserKey);
            using var icons = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings");

            // only Windows 11 has the switch
            if (icons is null || ours.GetValue(DoneValue) is string)
            {
                isDone = true;
                return false;
            }

            var found = 0;
            var changed = 0;
            foreach (var name in icons.GetSubKeyNames())
            {
                using var icon = icons.OpenSubKey(name, writable: true);
                if (!IsOurs(icon))
                {
                    continue;
                }

                found++;
                if (icon!.GetValue(ShownValue) is 1)
                {
                    icon.SetValue(ShownValue, 0, RegistryValueKind.DWord);
                    changed++;
                }
            }

            // Windows takes a moment to list a new icon
            if (found == 0 && tries++ < MostTries)
            {
                return false;
            }

            ours.SetValue(DoneValue, "left to Windows", RegistryValueKind.String);
            isDone = true;
            return changed > 0;
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            isDone = true;
            return false;
        }
    }

    // Windows writes the start of the path as an id, so only the end can be compared
    private static bool IsOurs(RegistryKey? icon)
    {
        var program = Application.ExecutablePath;
        var folder = Path.GetFileName(Path.GetDirectoryName(program) ?? "");
        var end = "\\" + Path.Combine(folder, Path.GetFileName(program));
        return icon?.GetValue("ExecutablePath") is string path && path.EndsWith(end, StringComparison.OrdinalIgnoreCase);
    }
}
