using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;

namespace RabbidLab.Client;

/// <summary>the Windows task that runs the kept client, as SYSTEM, on battery too</summary>
internal static class RollbackTask
{
    private const string TaskName = "Rabbid Lab Client Rollback";
    private const int CreateOrUpdate = 6;
    private const int ServiceAccount = 5;

    internal static string TaskXml(string program, DateTime from) => $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo><Description>Puts the previous Rabbid Lab client back if an update does not check in with the server. Removed once the update is confirmed.</Description></RegistrationInfo>
  <Triggers>
    <TimeTrigger><Repetition><Interval>PT{RollbackPlan.EveryMinutes}M</Interval></Repetition><StartBoundary>{from:yyyy-MM-ddTHH:mm:ss}</StartBoundary></TimeTrigger>
    <BootTrigger><Repetition><Interval>PT{RollbackPlan.EveryMinutes}M</Interval></Repetition><Delay>PT5M</Delay></BootTrigger>
  </Triggers>
  <Principals><Principal id=""System""><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <StartWhenAvailable>true</StartWhenAvailable>
    <ExecutionTimeLimit>PT15M</ExecutionTimeLimit>
  </Settings>
  <Actions Context=""System""><Exec><Command>{SecurityElement.Escape(program)}</Command><Arguments>{Rollback.Argument}</Arguments></Exec></Actions>
</Task>";

    /// <summary>false when Windows didn't take it</summary>
    public static bool Register(string program) => WithScheduler(folder =>
    {
        var xml = TaskXml(program, DateTime.Now.AddMinutes(RollbackPlan.EveryMinutes));
        folder.RegisterTask(TaskName, xml, CreateOrUpdate, null, null, ServiceAccount);
        return (bool) folder.GetTask(TaskName).Enabled;
    });

    public static void Unregister()
    {
        WithScheduler(folder =>
        {
            folder.DeleteTask(TaskName, 0);
            return true;
        });
    }

    private static bool WithScheduler(Func<dynamic, bool> work)
    {
        if (Type.GetTypeFromProgID("Schedule.Service") is not { } type)
        {
            return false;
        }

        dynamic scheduler = Activator.CreateInstance(type);
        try
        {
            scheduler.Connect();
            return work(scheduler.GetFolder("\\"));
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            // no such task to delete, or Windows refused
            return false;
        }
        finally
        {
            Marshal.FinalReleaseComObject(scheduler);
        }
    }
}
