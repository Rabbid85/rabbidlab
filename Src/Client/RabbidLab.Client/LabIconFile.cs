using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace RabbidLab.Client;

/// <summary>keeps the lab's own icon in a file for the tray and the window</summary>
internal static class LabIconFile
{
    private const string PngPrefix = "data:image/png;base64,";
    private const int Largest = 256 * 1024;

    /// <summary>fetches the icon when its hash changed</summary>
    public static async Task Follow(ServerApi api, Identity identity, string? hash, CancellationToken stop)
    {
        if (Logbook.HasIcon(hash))
        {
            return;
        }

        try
        {
            string? icon = null;
            if (hash is not null)
            {
                var (code, answer) = await api.Get<LabIcon>("api/clients/lab-icon", identity.Key, stop).ConfigureAwait(false);
                if (code != HttpStatusCode.OK)
                {
                    return;
                }

                icon = answer?.Icon;
            }

            Save(icon);
            Logbook.IconSaved(hash);
        }
        catch (Exception e) when (Errors.IsNoAccess(e) || e is HttpRequestException or TaskCanceledException or FormatException)
        {
            // the next check-in tries again
        }
    }

    // without a file the window draws its own mark. It does that for an SVG too
    private static void Save(string? icon)
    {
        var png = icon is not null && icon.StartsWith(PngPrefix, StringComparison.Ordinal)
            ? Convert.FromBase64String(icon.Substring(PngPrefix.Length))
            : Array.Empty<byte>();
        if (png.Length is > 0 and <= Largest)
        {
            File.WriteAllBytes(Logbook.IconFile, png);
        }
        else
        {
            File.Delete(Logbook.IconFile);
        }
    }
}
