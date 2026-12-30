using System;
using System.IO;
using System.Threading;

namespace RabbidLab.Imaging;

/// <summary>the SOFTWARE registry of a Windows that isn't running, loaded into this one's until it's disposed</summary>
internal sealed class SoftwareHive : IDisposable
{
    /// <summary>its key under HKEY_LOCAL_MACHINE</summary>
    public const string Name = "RabbidLabImage";

    private SoftwareHive()
    {
    }

    /// <summary>null when it can't be opened</summary>
    public static SoftwareHive? Load(string root)
    {
        var file = Path.Combine(root, @"Windows\System32\config\SOFTWARE");
        return new WindowsTool("reg.exe", $@"load HKLM\{Name} ""{file}""").Run() ? new SoftwareHive() : null;
    }

    public void Dispose()
    {
        for (var tries = 0; tries < 10; tries++)
        {
            if (new WindowsTool("reg.exe", $@"unload HKLM\{Name}").Run())
            {
                return;
            }

            Thread.Sleep(500);
        }
    }
}
