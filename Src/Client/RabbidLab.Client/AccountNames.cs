using System;
using System.Collections.Generic;
using System.Security.Principal;

// the tests compile this too, and warn about Windows-only calls
#pragma warning disable CA1416

namespace RabbidLab.Client;

/// <summary>who a SID is, Windows is only asked once for each</summary>
internal static class AccountNames
{
    private const int MostKept = 500;

    // its domain can be out of reach right now
    private static readonly TimeSpan AskAgain = TimeSpan.FromMinutes(1);
    private static readonly Dictionary<string, string> Known = new();
    private static readonly Dictionary<string, DateTime> Unknown = new();

    /// <summary>DOMAIN\name, or just the SID when Windows doesn't know it</summary>
    public static string Of(SecurityIdentifier sid)
    {
        lock (Known)
        {
            if (Known.TryGetValue(sid.Value, out var known))
            {
                return known;
            }
            if (Unknown.TryGetValue(sid.Value, out var asked) && DateTime.UtcNow - asked < AskAgain)
            {
                return sid.Value;
            }
        }

        // a domain that doesn't answer takes a while, nobody else waits for it
        var name = Ask(sid);
        lock (Known)
        {
            if (Known.Count + Unknown.Count > MostKept)
            {
                Known.Clear();
                Unknown.Clear();
            }

            if (name is null)
            {
                Unknown[sid.Value] = DateTime.UtcNow;
            }
            else
            {
                Known[sid.Value] = name;
            }
        }

        return name ?? sid.Value;
    }

    /// <summary>the SID as Windows sends it with an event, null when there is none</summary>
    public static string? Of(byte[]? sid)
    {
        try
        {
            return sid is { Length: > 0 } ? Of(new SecurityIdentifier(sid, 0)) : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string? Ask(SecurityIdentifier sid)
    {
        try
        {
            return sid.Translate(typeof(NTAccount)).Value;
        }
        catch (SystemException)
        {
            return null;
        }
    }
}
