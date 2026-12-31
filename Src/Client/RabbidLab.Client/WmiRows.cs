using System;
using System.Collections.Generic;
using System.Management;

namespace RabbidLab.Client;

/// <summary>rows of a WMI query, let go of as soon as they're read</summary>
internal static class WmiRows
{
    // WMI can hang for good, and the check-ins wait behind it
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(2);

    public static void Read(string space, string query, Action<ManagementBaseObject> use)
    {
        var scope = new ManagementScope(space, new ConnectionOptions { Timeout = Limit });
        var options = new EnumerationOptions
        {
            Timeout = Limit,
            Rewindable = false,
        };
        foreach (var row in Of(scope, query, options))
        {
            use(row);
        }
    }

    /// <summary>each row only lasts until the next one</summary>
    public static IEnumerable<ManagementBaseObject> Of(ManagementScope scope, string query, EnumerationOptions options)
    {
        using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery(query), options);
        using var rows = searcher.Get();
        foreach (var row in rows)
        {
            try
            {
                yield return row;
            }
            finally
            {
                // not using, that calls the Dispose of Component and Windows keeps the row in memory
                row.Dispose();
            }
        }
    }
}
