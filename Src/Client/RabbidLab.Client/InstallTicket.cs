using System;

namespace RabbidLab.Client;

/// <summary>the imaging tool leaves this on a computer it just installed, so the first join needs no approval</summary>
internal static class InstallTicket
{
    private const string Key = Settings.InstalledKey + @"\Install";

    public static string? Read()
    {
        try
        {
            using var key = MachineKey.Open(Key);
            return key?.GetValue("Ticket") as string;
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            return null;
        }
    }

    /// <summary>it's good for one join</summary>
    public static void Forget()
    {
        try
        {
            MachineKey.Delete(Key);
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            // not the service
        }
    }
}
