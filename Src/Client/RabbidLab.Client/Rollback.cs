using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.ServiceProcess;
using System.Text;
using System.Threading;

namespace RabbidLab.Client;

/// <summary>
/// goes back to the previous client when an update doesn't check in. That client is copied before the update, and a Windows task
/// runs the copy every 5 minutes until the new one is confirmed. It needs nothing from the new client or Windows Installer
/// </summary>
internal static class Rollback
{
    public const string Argument = "--rollback";
    public const string Try = "--try";
    private static readonly CheckInProof Proof = new();
    private static readonly Stopwatch Up = Stopwatch.StartNew();

    private static string StateFile => Folder.Kept("rollback.txt");

    // the computer's secret is in it, so it's in the folder users can't open
    private static string IdentityFile => Folder.Kept("identity.previous");
    private static string FailedFile => Folder.Kept("update-failed.txt");
    private static string CurrentIdentity => Folder.File("identity.dat");
    private static string ClientFolder => Path.GetDirectoryName(typeof(Rollback).Assembly.Location)!;

    /// <summary>the version this computer went back from, it isn't installed again by itself</summary>
    public static string? Failed
    {
        get
        {
            try
            {
                return File.Exists(FailedFile) ? File.ReadAllText(FailedFile).Trim() : null;
            }
            catch (Exception e) when (Errors.IsNoAccess(e))
            {
                return null;
            }
        }
    }

    /// <summary>keeps this client before an update and checks that the copy runs. Says why it can't, the update waits then</summary>
    public static string? Prepare(string to)
    {
        if (Folder.TryingOut)
        {
            return null;
        }

        try
        {
            using var only = Hold(TimeSpan.FromSeconds(30));
            if (only is null)
            {
                return "another update is being checked";
            }

            // this client was never confirmed, so the one kept before it is still the way back
            if (Read() is { Back: false } pending && pending.To == Agent.Version && PreviousClient.IsKept(ClientFolder))
            {
                pending.To = to;
                pending.Made = DateTime.UtcNow;
                pending.Looks = 0;
                pending.Looked = null;
                Write(pending);
                return RegisterTask();
            }

            PreviousClient.Keep(ClientFolder);
            File.Copy(CurrentIdentity, IdentityFile, overwrite: true);
            var settings = Settings.Read();
            var state = new RollbackState
            {
                From = Agent.Version,
                To = to,
                Folder = ClientFolder,
                Server = settings.Server,
                Fingerprint = settings.Fingerprint,
                Made = DateTime.UtcNow,
            };
            Write(state);

            var problem = PreviousClient.Runs(ClientFolder) ? RegisterTask() : "the kept copy did not run or could not reach the server";
            if (problem is not null)
            {
                Remove(ClientFolder);
            }

            return problem;
        }
        catch (Exception e) when (IsExpected(e))
        {
            return Errors.MessageOf(e);
        }
    }

    private static string? RegisterTask() =>
        RollbackTask.Register(PreviousClient.ProgramIn(ClientFolder)) ? null : "the Windows task could not be created";

    /// <summary>called after each round. A few minutes of check-ins and the update is confirmed, then the previous client goes</summary>
    public static void Confirm(Status status)
    {
        try
        {
            var works = Proof.Add(status.State is Status.Connected or Status.Waiting, Up.Elapsed) || status.State == Status.Rejected;
            if (!works || !File.Exists(StateFile))
            {
                return;
            }

            using var only = Hold(TimeSpan.FromSeconds(5));
            if (only is null)
            {
                return;
            }

            if (Read() is { } state && !RollbackPlan.Settles(state, Agent.Version, DateTime.UtcNow))
            {
                return;
            }

            Remove(ClientFolder);
            if (Version.TryParse(Failed, out var failed) && Version.TryParse(Agent.Version, out var mine) && mine >= failed)
            {
                File.Delete(FailedFile);
            }
        }
        catch (Exception)
        {
            // the next round does it
        }
    }

    /// <summary>before an uninstall the server ordered, nothing may put the client back</summary>
    public static void Cancel()
    {
        try
        {
            using var only = Hold(TimeSpan.FromSeconds(30));
            Remove(ClientFolder);
        }
        catch (Exception e) when (IsExpected(e))
        {
            // the task sees that uninstalling is allowed and stops by itself
        }
    }

    /// <summary>what the task runs, from the kept copy. Trying only checks that the copy runs and reaches the server</summary>
    public static int Run(bool trying)
    {
        try
        {
            var state = Read();
            if (trying)
            {
                return state is not null && Reaches(state) ? 0 : 1;
            }

            using var only = Hold(TimeSpan.Zero);
            if (only is null)
            {
                return 0;
            }

            if (state is null)
            {
                RollbackTask.Unregister();
                return 0;
            }

            Follow(state);
            return 0;
        }
        catch (Exception e) when (IsExpected(e))
        {
            Journal.Write($"The Rabbid Lab client could not be rolled back: {e.Message} It is tried again in {RollbackPlan.EveryMinutes} minutes.");
            return 1;
        }
    }

    private static void Follow(RollbackState state)
    {
        var service = Keeper.StateOf(ClientService.Name);
        var view = new RollbackView
        {
            Now = DateTime.UtcNow,
            Installed = PreviousClient.VersionIn(state.Folder),
            Service = service is not null,
            Running = service is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending,
            Unlocked = Removal.Allowed,
            Installing = Keeper.Installing(),
            Reachable = () => Reaches(state),
        };
        switch (RollbackPlan.Next(state, view))
        {
            case RollbackStep.Count:
                state.Looks++;
                state.Looked = DateTime.UtcNow;
                Write(state);
                break;
            case RollbackStep.RollBack:
                GoBack(state);
                break;
            case RollbackStep.Done:
                Remove(state.Folder);
                break;
        }
    }

    // a restart can cut this short, so every step has to be fine with being done twice
    private static void GoBack(RollbackState state)
    {
        var isFirstTry = !state.Back;
        state.Back = true;
        Write(state);

        // before anything else, or the previous client installs the same update again
        File.WriteAllText(FailedFile, state.To);
        if (isFirstTry)
        {
            Journal.Write($"Client {state.To} did not check in with the server after it was installed. The Rabbid Lab client is going back to {state.From}.");
            Problems.Note("update", $"Client {state.To} did not check in after it was installed, so this computer went back to {state.From}. It installs the next version. To try {state.To} again, use Update the client under Actions.");
        }

        PreviousClient.StopCurrent(state.Folder);
        PreviousClient.PutBack(state.Folder);
        if (File.Exists(IdentityFile))
        {
            File.Copy(IdentityFile, CurrentIdentity, overwrite: true);
        }

        RestoreServer(state);
        PreviousClient.StartServices(state.Folder);
    }

    // only when the new client lost or changed the address. Group Policy's is never touched
    private static void RestoreServer(RollbackState state)
    {
        var now = Settings.Read();
        if (state.Server is null || now.PolicyServer is not null)
        {
            return;
        }

        var isSame = now.Server == state.Server && now.Fingerprint == state.Fingerprint;
        if (isSame || (now.Server is not null && Answers(now.Server, now.Fingerprint)))
        {
            return;
        }

        using var installed = MachineKey.Create(Settings.InstalledKey);
        installed.SetValue("Server", state.Server);
        installed.SetValue("CertificateFingerprint", state.Fingerprint ?? "");
    }

    // as it was before the update, or as it's set now. The server's key could have changed since
    private static bool Reaches(RollbackState state)
    {
        if (state.Server is not null && Answers(state.Server, state.Fingerprint))
        {
            return true;
        }

        var now = Settings.Read();
        var isSame = now.Server == state.Server && now.Fingerprint == state.Fingerprint;
        return now.Server is not null && !isSame && Answers(now.Server, now.Fingerprint);
    }

    private static bool Answers(string server, string? fingerprint)
    {
        try
        {
            using var api = new ServerApi(server, fingerprint, TimeSpan.FromSeconds(20));
            var (code, _) = api.Get<Said>("api/health", null, CancellationToken.None).GetAwaiter().GetResult();
            return code == HttpStatusCode.OK;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or UriFormatException or IOException)
        {
            return false;
        }
    }

    private static RollbackState? Read() => File.Exists(StateFile) ? RollbackState.Parse(File.ReadAllText(StateFile)) : null;

    private static void Write(RollbackState state) => WholeFile.Write(StateFile, Encoding.UTF8.GetBytes(state.ToString()));

    // the task goes first, one without a state file only removes itself
    private static void Remove(string folder)
    {
        RollbackTask.Unregister();
        File.Delete(StateFile);
        File.Delete(IdentityFile);
        PreviousClient.Delete(folder);
    }

    // the task and the service take turns. Null when the other one has it
    private static IDisposable? Hold(TimeSpan wait)
    {
        var until = DateTime.UtcNow + wait;
        while (true)
        {
            try
            {
                return new FileStream(Folder.Kept("rollback.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTime.UtcNow < until)
            {
                Thread.Sleep(250);
            }
            catch (IOException)
            {
                return null;
            }
        }
    }

    private static bool IsExpected(Exception e) =>
        Errors.IsNoAccess(e)
        || e is InvalidOperationException or Win32Exception or COMException or CryptographicException
            or System.ServiceProcess.TimeoutException;
}
