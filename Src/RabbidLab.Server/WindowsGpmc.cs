using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace RabbidLab.Server;

/// <summary>GPMC's COM engine, signed in for the network only like runas /netonly</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsGpmc : IGpmc
{
    private const string Engine = "GPMgmt.GPM";

    private const int AccessDenied = unchecked((int) 0x80070005);
    private const int DirectoryAccessDenied = unchecked((int) 0x80072098);
    private const int LogonFailure = unchecked((int) 0x8007052E);

    public bool Here => Type.GetTypeFromProgID(Engine) is not null;

    public Task<string> Report(GpmcTarget target, string gpo, bool isHtml) =>
        Run(target, (_, constants, domain) =>
        {
            dynamic report = domain.GetGPO(gpo).GenerateReport(isHtml ? constants.ReportHTML : constants.ReportXML);
            return (string) report.Result;
        });

    public Task<string> Create(GpmcTarget target, string name) =>
        Run(target, (_, _, domain) =>
        {
            dynamic created = domain.CreateGPO();
            created.DisplayName = name;
            return (string) created.ID;
        });

    public Task<string> Copy(GpmcTarget target, string gpo, string name) =>
        Run(target, (_, _, domain) =>
        {
            dynamic copy = domain.GetGPO(gpo).CopyTo(0, domain).Result;
            copy.DisplayName = name;
            return (string) copy.ID;
        });

    public Task Delete(GpmcTarget target, string gpo) =>
        Run(target, (_, _, domain) =>
        {
            domain.GetGPO(gpo).Delete();
            return true;
        });

    public Task<GpmcBackup> Backup(GpmcTarget target, string gpo, string folder, string comment) =>
        Run(target, (_, _, domain) =>
        {
            dynamic backup = domain.GetGPO(gpo).Backup(folder, comment).Result;
            return new GpmcBackup(
                ((string) backup.ID).ToUpperInvariant(),
                ((string) backup.GPOID).ToUpperInvariant(),
                (string) backup.GPODisplayName,
                ((DateTime) backup.Timestamp).ToUniversalTime(),
                PlainText.Trimmed((string) backup.Comment));
        });

    public Task<string> Restore(GpmcTarget target, string folder, string backup) =>
        Run(target, (engine, constants, domain) =>
        {
            dynamic kept = engine.GetBackupDir(folder).GetBackup(backup);
            dynamic restored = domain.RestoreGPO(kept, constants.DoNotValidateDC).Result;
            return (string) restored.ID;
        });

    public Task SetApply(GpmcTarget target, string gpo, string trustee, bool apply) =>
        Run(target, (engine, constants, domain) =>
        {
            dynamic policy = domain.GetGPO(gpo);
            dynamic security = policy.GetSecurityInfo();
            security.RemoveTrustee(trustee);
            security.Add(engine.CreatePermission(trustee, apply ? constants.PermGPOApply : constants.PermGPORead, false));
            policy.SetSecurityInfo(security);
            return true;
        });

    public IReadOnlyList<GpmcBackup> Backups(string folder) => GpmcFiles.Backups(folder);

    // COM wants a single-threaded apartment here, so every job gets a thread
    private static Task<T> Run<T>(GpmcTarget target, Func<dynamic, dynamic, dynamic, T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                done.SetResult(RunAs(target, () => RunEngine(target, work)));
            }
            catch (Exception e)
            {
                done.SetException(Explain(e));
            }
        })
        {
            IsBackground = true,
            Name = "Group Policy",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static T RunAs<T>(GpmcTarget target, Func<T> work) =>
        target.Username.Length == 0
            ? work()
            : NetworkLogon.Run(target.Username, target.Password, work, "Windows could not sign in with those credentials.");

    private static T RunEngine<T>(GpmcTarget target, Func<dynamic, dynamic, dynamic, T> work)
    {
        dynamic engine = Activator.CreateInstance(Type.GetTypeFromProgID(Engine, true)!)!;
        dynamic constants = engine.GetConstants();
        dynamic domain = engine.GetDomain(target.Domain, target.Host, constants.UseAnyDC);
        try
        {
            return work(engine, constants, domain);
        }
        finally
        {
            // has to happen on this thread, the garbage collector would do it on its own
            Release(domain);
            Release(constants);
            Release(engine);
        }
    }

    private static void Release(object value)
    {
        if (Marshal.IsComObject(value))
        {
            Marshal.FinalReleaseComObject(value);
        }
    }

    private static Exception Explain(Exception e) => e switch
    {
        ToolProblem => e,
        COMException { HResult: AccessDenied or DirectoryAccessDenied } => new GpmcDenied(e.Message),
        UnauthorizedAccessException => new GpmcDenied(e.Message),
        COMException { HResult: LogonFailure } =>
            new ToolProblem("Windows rejected the sign-in. The username or password is incorrect."),
        COMException => new ToolProblem($"Group Policy Management returned an error: {e.Message.Trim()}"),
        _ => new ToolProblem($"Group Policy Management could not complete the operation: {e.Message}"),
    };
}
