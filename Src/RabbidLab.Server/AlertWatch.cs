using System.Collections.Concurrent;
using RabbidLab.Updater;

namespace RabbidLab.Server;

/// <summary>every 30 seconds: computers that went quiet, updates, and people locking themselves out</summary>
public sealed class AlertWatch(
    Alerts alerts,
    Clients clients,
    Installs installs,
    DevicePolicies policies,
    UpdateEngine updates,
    ActivityLog activity,
    TimeProvider clock,
    ILogger<AlertWatch> log) : BackgroundService
{
    private const int SignInMinutes = 10;
    private const string NoAddress = "Unknown address";
    private const string DevicesPage = "seats";
    private const string UpdatesPage = "settings/updates";
    private const string SignInPage = "settings/signin";

    private readonly DateTime started = clock.GetUtcNow().UtcDateTime;

    // in the history as held already, not every 30 seconds
    private readonly HashSet<string> held = [];

    private readonly ConcurrentQueue<FailedSignIn> newFailures = new();
    private readonly ConcurrentQueue<FailedSignIn> newLocks = new();
    private readonly List<FailedSignIn> failures = [];
    private readonly Dictionary<string, DateTime> toldSignIns = new(StringComparer.OrdinalIgnoreCase);

    // for after quiet hours, by then the sign-ins themselves are long gone
    private readonly Dictionary<string, MailNote> heldSignIns = new(StringComparer.OrdinalIgnoreCase);

    private sealed record FailedSignIn(DateTime At, string Account, string From);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        Listen();
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await Round(stop);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning(e, "Looking for alerts failed");
            }
            await Task.Delay(TimeSpan.FromSeconds(30), clock, stop);
        }
    }

    public void Listen() => activity.Recorded += entry =>
    {
        var signIn = new FailedSignIn(Now, entry.By, entry.From ?? NoAddress);
        if (entry.Action == "signin.failed")
        {
            newFailures.Enqueue(signIn);
        }

        // a made-up name can lock too, nobody cares
        if (entry.Action == "signin.locked" && entry.By != SignIn.Unknown)
        {
            newLocks.Enqueue(signIn);
        }
    };

    public async Task Round(CancellationToken stop)
    {
        if (!alerts.Quiet(Now))
        {
            held.Clear();
        }

        await CheckComputers(stop);
        await CheckUpdate(stop);
        await CheckSignIns(stop);
    }

    private async Task CheckComputers(CancellationToken stop)
    {
        var rule = alerts.Rule(Alerts.Offline);
        if (!rule.On || rule.To.Count == 0)
        {
            alerts.SetOfflineTold([]);
            return;
        }

        // they reboot all the time while windows installs
        var installing = installs.Busy();
        var computers = clients.All().Where(client => client.Approved is not null && !installing.Contains(client.Id)).ToList();
        var told = alerts.OfflineTold();
        told.IntersectWith(computers.Select(client => client.Id));

        var notes = new List<MailNote>();
        foreach (var client in computers)
        {
            var minutes = policies.For(client).Offline;
            if (minutes == 0 || !IsPast(client.LastSeen, minutes))
            {
                if (told.Remove(client.Id) && rule.Back)
                {
                    notes.Add(BackNote(client));
                }
                continue;
            }

            // nobody could check in while we were down ourselves
            if (told.Contains(client.Id) || !IsPast(started, minutes))
            {
                continue;
            }

            var note = OfflineNote(client);
            if (!IsHeld(rule, Alerts.Offline, $"seat:{client.Id}", note))
            {
                told.Add(client.Id);
                notes.Add(note);
            }
        }

        alerts.SetOfflineTold(told);
        foreach (var note in notes)
        {
            await alerts.Send(Alerts.Offline, note, rule.To, stop);
        }
    }

    private bool IsPast(DateTime time, int minutes) => (Now - time).TotalMinutes >= minutes;

    private MailNote OfflineNote(Client client)
    {
        var title = $"{client.Computer} stopped checking in";
        var minutes = Math.Round((Now - client.LastSeen).TotalMinutes);
        var silent = $"No check-in for {minutes} minutes";
        List<AlertSection> sections =
        [
            new("🔴 What happened",
            [
                silent,
                client.User is null ? "No user signed in" : $"Signed-in user: {client.User}",
            ]),
            new("📍 Where", [client.Address ?? "Address unknown", client.Os ?? "Windows"]),
        ];
        const string line = "The client last checked in at {when}.";
        var card = new AlertCard("down", title, line, sections, Product.Lab, client.LastSeen, "offline")
        {
            Summary = $"{line} **{silent}**.",
            InSummary = [silent],
            Page = DevicesPage,
        };
        return new MailNote(title, "down", [("Computer", client.Computer), ("Last checked in", client.LastSeen.ToString("u"))], card);
    }

    private static MailNote BackNote(Client client)
    {
        const string line = "The client checked in again at {when}.";
        var title = $"{client.Computer} is checking in again";
        List<AlertSection> sections = [new("🟢 Now", ["Online", client.Address ?? "Address unknown"])];
        var card = new AlertCard("up", title, line, sections, Product.Lab, client.LastSeen, "online")
        {
            Summary = AlertCard.Bold(line, "checked in again"),
            Page = DevicesPage,
        };
        return new MailNote(title, "up", [("Computer", client.Computer)], card);
    }

    private async Task CheckUpdate(CancellationToken stop)
    {
        var state = updates.State;
        if (state.Status is UpdateStatus.Available or UpdateStatus.Waiting && state.Available is { } version)
        {
            await SendOnce(Alerts.UpdateReady, "ready", version, ReadyNote(state.Version, version), stop);
        }
        if (state.Status == UpdateStatus.Failed)
        {
            await SendOnce(Alerts.UpdateFailed, "failed", $"{state.Available} {state.Message}", FailedNote(state), stop);
        }
    }

    private async Task SendOnce(string key, string kind, string what, MailNote note, CancellationToken stop)
    {
        var rule = alerts.Rule(key);
        if (!rule.On || rule.To.Count == 0 || alerts.IsTold(kind, what) || IsHeld(rule, key, $"{kind}:{what}", note))
        {
            return;
        }
        alerts.SetTold(kind, what);
        await alerts.Send(key, note, rule.To, stop);
    }

    private static MailNote ReadyNote(string installed, string version)
    {
        var title = $"{Product.Title} {version} is available";
        List<AlertSection> sections =
        [
            new("🆕 What's new", [$"Version {version}", "Release notes are under What's new in the console"]),
        ];
        var line = $"Installed version: {installed}. Install the update in Settings > Updates.";
        var card = new AlertCard("up", title, line, sections, Product.Lab, Picture: "info")
        {
            Summary = AlertCard.Bold(line, "Settings > Updates"),
            Page = UpdatesPage,
        };
        return new MailNote(title, "note", [("Installed version", installed), ("Available version", version)], card);
    }

    private static MailNote FailedNote(UpdateState state)
    {
        var title = $"{Product.Title} {state.Available} failed to install";
        var line = $"Version {state.Version} is still installed.";
        List<AlertSection> sections = [new("🔴 Error", [state.Message], NeedsHeading: true)];
        var card = new AlertCard("down", title, line, sections, Product.Lab, Picture: "critical")
        {
            Summary = AlertCard.Bold(line, "still installed"),
            Page = UpdatesPage,
        };
        return new MailNote(title, "down", [("Installed version", state.Version), ("Error", state.Message)], card);
    }

    private async Task CheckSignIns(CancellationToken stop)
    {
        ReadFailures();

        var rule = alerts.Rule(Alerts.SignInFailing);
        if (!rule.On || rule.To.Count == 0)
        {
            newLocks.Clear();
            heldSignIns.Clear();
            return;
        }

        if (!alerts.Holds(Alerts.SignInFailing, Now))
        {
            foreach (var note in heldSignIns.Values)
            {
                await alerts.Send(Alerts.SignInFailing, note, rule.To, stop);
            }
            heldSignIns.Clear();
        }

        while (newLocks.TryDequeue(out var signIn))
        {
            await SendSignIn(rule, $"locked:{signIn.Account}", LockedNote(signIn), stop);
        }

        var failing = failures
            .GroupBy(signIn => signIn.Account, StringComparer.OrdinalIgnoreCase)
            .Where(account => account.Count() >= rule.Limit && !toldSignIns.ContainsKey(account.Key))
            .ToList();
        foreach (var account in failing)
        {
            toldSignIns[account.Key] = Now;
            await SendSignIn(rule, $"signin:{account.Key}", FailingNote(account.Key, [.. account]), stop);
        }
    }

    private void ReadFailures()
    {
        while (newFailures.TryDequeue(out var signIn))
        {
            failures.Add(signIn);
        }

        failures.RemoveAll(signIn => IsPast(signIn.At, SignInMinutes));
        foreach (var account in toldSignIns.Where(told => IsPast(told.Value, SignInMinutes)).Select(told => told.Key).ToList())
        {
            toldSignIns.Remove(account);
        }
    }

    private async Task SendSignIn(AlertSetting rule, string key, MailNote note, CancellationToken stop)
    {
        if (IsHeld(rule, Alerts.SignInFailing, key, note))
        {
            heldSignIns[key] = note;
            return;
        }
        await alerts.Send(Alerts.SignInFailing, note, rule.To, stop);
    }

    private MailNote LockedNote(FailedSignIn signIn)
    {
        const string line = "Unlock the account in Settings > Sign-in.";
        var title = $"{signIn.Account} is locked out after too many failed sign-ins";
        List<AlertSection> sections = [new("🔐 Last attempt from", [signIn.From], NeedsHeading: true)];
        var card = new AlertCard("down", title, line, sections, Product.Lab, Now, "critical")
        {
            Summary = AlertCard.Bold(line, "Settings > Sign-in"),
            Page = SignInPage,
        };
        return new MailNote(title, "down", [("Account", signIn.Account), ("Last attempt from", signIn.From)], card);
    }

    private MailNote FailingNote(string account, List<FailedSignIn> signIns)
    {
        var title = $"{signIns.Count} failed sign-ins for {account}";
        var from = signIns.Select(signIn => signIn.From).Distinct().ToList();
        List<string> listed = [.. from.Take(8)];
        List<AlertSection> sections = [new("🔐 From", listed, NeedsHeading: true)];
        var card = new AlertCard("warn", title, "In the 10 minutes before {when}.", sections, Product.Lab, Now, "warning")
        {
            Summary = $"In the 10 minutes before {{when}}, from {PlainText.Listed([.. listed.Select(address => $"**{address}**")])}.",
            InSummary = listed,
            Page = SignInPage,
        };
        return new MailNote(title, "warn", [("Account", account), ("From", string.Join(", ", from))], card);
    }

    private bool IsHeld(AlertSetting rule, string key, string what, MailNote note)
    {
        if (!alerts.Holds(key, Now))
        {
            return false;
        }
        if (held.Add(what))
        {
            alerts.Held(key, note.Subject, rule.To);
        }
        return true;
    }
}
