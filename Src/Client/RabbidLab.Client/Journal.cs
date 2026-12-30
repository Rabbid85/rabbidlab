using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using System.Threading;

namespace RabbidLab.Client;

/// <summary>warnings in Windows' Application log</summary>
internal static class Journal
{
    private const string Source = "Rabbid Lab Client";
    private const int EventId = 4100;

    public static void Write(string message)
    {
        try
        {
            // the first time takes an administrator
            if (!EventLog.SourceExists(Source))
            {
                EventLog.CreateEventSource(Source, "Application");
            }

            EventLog.WriteEntry(Source, message, EventLogEntryType.Warning, EventId);
        }
        catch (Exception e) when (e is SecurityException or InvalidOperationException or ArgumentException or Win32Exception)
        {
            // a full log is no reason to stop
        }
    }

    /// <summary>one check-in from here, the service could be gone before its next one</summary>
    public static void TellServer()
    {
        try
        {
            new Agent().Round(CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            // the service tells it, if it's still here in a minute
        }
    }
}
