using System;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;

// the tests compile this too, and warn about Windows-only calls
#pragma warning disable CA1416

namespace RabbidLab.Client;

/// <summary>where a file came from and whose it is</summary>
internal static class FileOrigin
{
    // anybody can write megabytes in there
    private const int MostRead = 8192;

    /// <summary>the address it was downloaded from, or at least from where. Null when Windows didn't write it down</summary>
    public static string? Source(string path)
    {
        try
        {
            if (NativeFile.Open(path + ":Zone.Identifier", NativeFile.Read) is not { } mark)
            {
                return null;
            }

            using var stream = new FileStream(mark, FileAccess.Read);
            using var reader = new StreamReader(stream);
            var text = new char[MostRead];
            var length = reader.ReadBlock(text, 0, text.Length);
            return SourceIn(new string(text, 0, length).Split('\n'));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>DOMAIN\name</summary>
    public static string? Owner(string path)
    {
        try
        {
            var security = new FileInfo(path).GetAccessControl(AccessControlSections.Owner);
            return security.GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner ? AccountNames.Of(owner) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or SecurityException)
        {
            return null;
        }
    }

    private static string? SourceIn(string[] lines)
    {
        if (ValueOf(lines, "HostUrl") is { } address && address != "about:internet")
        {
            return address;
        }

        return ValueOf(lines, "ZoneId") switch
        {
            "1" => "another computer on the network",
            "3" => "the internet",
            "4" => "a restricted site",
            _ => null,
        };
    }

    private static string? ValueOf(string[] lines, string key) => lines
        .Select(line => line.Trim())
        .Where(line => line.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
        .Select(line => line.Substring(key.Length + 1).Trim())
        .FirstOrDefault(value => value.Length > 0);
}
