using System;
using System.Globalization;
using System.IO;

namespace RabbidLab.Client;

/// <summary>what Windows says about one drive, as text. A drive pulled out while it's read only leaves blanks</summary>
internal sealed class DriveFacts
{
    public DriveFacts(DriveInfo drive)
    {
        if (!drive.IsReady)
        {
            return;
        }

        Label = Read(() => drive.VolumeLabel);
        Format = Read(() => drive.DriveFormat);
        Free = Read(() => drive.AvailableFreeSpace.ToString(CultureInfo.InvariantCulture));
        Size = Read(() => drive.TotalSize.ToString(CultureInfo.InvariantCulture));
    }

    public string Label { get; } = "";
    public string Format { get; } = "";
    public string Free { get; } = "";
    public string Size { get; } = "";

    private static string Read(Func<string> read)
    {
        try
        {
            return read();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }
}
