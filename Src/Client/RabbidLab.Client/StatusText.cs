using System;
using System.Globalization;

namespace RabbidLab.Client;

/// <summary>what the window and the tray icon say about the state, never which server it is</summary>
internal static class StatusText
{
    /// <summary>the lab's own name on people's computers</summary>
    public static string LabName(Status status) => status.Lab?.Name is { Length: > 0 } name ? name : "Rabbid Lab";

    public static string Title(Status status)
    {
        if (status.Blocked)
        {
            return "Network blocked";
        }

        return status.State switch
        {
            Status.Connected => "Connected",
            Status.Waiting => "Waiting for approval",
            Status.Unreachable => "Cannot reach the server",
            Status.NoServer => "Not connected",
            Status.Refused => "The server is busy",
            Status.Removed => "Removed",
            Status.Rejected => "Rejected",
            Status.IdentityUnreadable => "Cannot read its credentials",
            _ => "Starting",
        };
    }

    /// <summary>the line under the ring</summary>
    public static string Lead(Status status)
    {
        if (status.Blocked)
        {
            return status.AdminUnblock ? BlockedWindow.AdminExplanation : BlockedWindow.Explanation;
        }

        return status.State switch
        {
            Status.Connected => $"Checked in at {TimeOf(status.CheckedIn)}",
            Status.Waiting => "An admin needs to approve this computer.",
            Status.Unreachable => WhyUnreachable(status.Problem ?? ""),
            Status.NoServer => "Connect to a server here. Or uninstall this client and install the one from the server's console, which already knows its server.",
            Status.Refused => "It tries again in a few minutes.",
            Status.Removed => "It was taken out of Devices. It reconnects by itself.",
            Status.Rejected => $"{LabName(status)} did not let this computer in. An admin can allow it again in Devices. It asks once a day.",
            Status.IdentityUnreadable => "Reinstall the client, or contact your IT team.",
            _ => "Waiting for the Rabbid Lab Client service to start.",
        };
    }

    // the service's own words can have the server's name in them
    private static string WhyUnreachable(string problem)
    {
        bool Says(string words) => problem.IndexOf(words, StringComparison.OrdinalIgnoreCase) >= 0;

        if (Says("does not match the fingerprint"))
        {
            return "The server's certificate does not match the one stored on this computer. An administrator needs to connect this computer again.";
        }
        if (Says("trust the server's certificate"))
        {
            return "Windows does not trust the server's certificate.";
        }
        if (Says("could not be resolved"))
        {
            return "The server's name was not found (DNS). Check this computer's network connection.";
        }
        if (Says("timed out"))
        {
            return "The connection to the server timed out.";
        }
        if (Says("(HTTP "))
        {
            return problem;
        }
        if (Says("http://"))
        {
            return "This computer is set to an http:// server address. The client connects only over https://.";
        }
        if (Says("actively refused") || Says("Unable to connect"))
        {
            return "The server is not accepting connections. It may be stopped or restarting.";
        }

        return "No answer from the server.";
    }

    private static string TimeOf(DateTime? utc) => utc?.ToLocalTime().ToString("h:mm tt", CultureInfo.CurrentCulture) ?? "";
}
