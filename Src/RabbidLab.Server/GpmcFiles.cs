using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace RabbidLab.Server;

/// <summary>GPMC's backup folders, read without GPMC</summary>
public static class GpmcFiles
{
    public static IReadOnlyList<GpmcBackup> Backups(string folder) =>
        Directory.Exists(folder) ? [.. Directory.EnumerateDirectories(folder).Select(ReadBackup).OfType<GpmcBackup>()] : [];

    // null when it isn't a backup, or not one we can read
    private static GpmcBackup? ReadBackup(string folder)
    {
        var path = Path.Combine(folder, "bkupInfo.xml");
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var info = XDocument.Load(path).Root!;
            if (Field(info, "ID") is not { } id || Field(info, "GPOGuid") is not { } gpo)
            {
                return null;
            }

            return new GpmcBackup(
                id.ToUpperInvariant(),
                gpo.ToUpperInvariant(),
                Field(info, "GPODisplayName") ?? gpo,
                ReadTime(Field(info, "BackupTime")) ?? Directory.GetCreationTimeUtc(folder),
                Field(info, "Comment"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or XmlException)
        {
            return null;
        }
    }

    private static string? Field(XElement info, string name) =>
        PlainText.Trimmed(info.Elements().FirstOrDefault(element => element.Name.LocalName == name)?.Value);

    private static DateTime? ReadTime(string? value)
    {
        const DateTimeStyles Utc = DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal;
        return DateTime.TryParse(value, CultureInfo.InvariantCulture, Utc, out var time) ? time : null;
    }
}
