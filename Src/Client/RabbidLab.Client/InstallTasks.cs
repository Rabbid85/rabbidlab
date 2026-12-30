using System;
using System.Runtime.InteropServices;

namespace RabbidLab.Client;

/// <summary>Server 2016 keeps the deploy GPO's install tasks after they ran</summary>
internal static class InstallTasks
{
    private const string Prefix = "Install the Rabbid Lab client";
    private const int WithHidden = 1;
    private const int Running = 4;

    /// <summary>deletes the ones that aren't running</summary>
    public static void Clear()
    {
        if (Type.GetTypeFromProgID("Schedule.Service") is not { } type)
        {
            return;
        }

        try
        {
            dynamic scheduler = Activator.CreateInstance(type);
            try
            {
                scheduler.Connect();
                DeleteFrom(scheduler.GetFolder("\\"));
            }
            finally
            {
                Marshal.FinalReleaseComObject(scheduler);
            }
        }
        catch (Exception)
        {
            // left for the next time the service starts
        }
    }

    private static void DeleteFrom(dynamic folder)
    {
        foreach (dynamic task in folder.GetTasks(WithHidden))
        {
            string name = task.Name;
            if (name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) && (int) task.State != Running)
            {
                folder.DeleteTask(name, 0);
            }
        }
    }
}
