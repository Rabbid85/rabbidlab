using System;
using System.Diagnostics.Eventing.Reader;

namespace RabbidLab.Setup;

/// <summary>reads the Windows event logs</summary>
internal static class WindowsEvents
{
    /// <summary>calls isLast for every event found until it says true; false when the log can't be read</summary>
    public static bool Read(string log, string query, bool newestFirst, Func<EventRecord, bool> isLast)
    {
        try
        {
            using var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, query) { ReverseDirection = newestFirst });
            while (true)
            {
                using var entry = reader.ReadEvent();
                if (entry == null || isLast(entry))
                {
                    return true;
                }
            }
        }
        catch (Exception e) when (e is EventLogException || e is UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>empty when the program that wrote it is gone</summary>
    public static string TextOf(EventRecord entry)
    {
        try
        {
            return entry.FormatDescription() ?? "";
        }
        catch (EventLogException)
        {
            return "";
        }
    }
}
