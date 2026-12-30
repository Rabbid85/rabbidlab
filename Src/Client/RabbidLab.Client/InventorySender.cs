using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace RabbidLab.Client;

/// <summary>sends the inventory once a day, after a job, and when Windows Update or Group Policy has something new</summary>
internal static class InventorySender
{
    private static readonly TimeSpan Daily = TimeSpan.FromHours(24);
    private static readonly TimeSpan Retry = TimeSpan.FromMinutes(30);

    private static readonly SentState Sent = Load();
    private static bool isWanted;
    private static DateTime gathered = DateTime.MinValue;

    // the news that went with the last try, so a server that refuses it isn't asked at every check-in
    private static string? triedNews;

    private static volatile WindowsUpdateScan? updates;
    private static Task? updateScan;
    private static volatile GroupPolicyReport? policy;
    private static Task? policyRead;

    private static string StateFile => Folder.File("inventory-state.txt");

    /// <summary>a job ran, so the next check-in reads everything again</summary>
    public static void Soon()
    {
        isWanted = true;
        Sent.UpdatesAsked = DateTime.MinValue;
        Sent.PolicyAsked = DateTime.MinValue;
    }

    /// <summary>runs after each check-in of an approved computer. A problem here isn't a failed check-in, so it never throws</summary>
    public static async Task Follow(CancellationToken stop)
    {
        try
        {
            StartUpdateScan();
            StartPolicyRead();
            await SendWhenDue(stop).ConfigureAwait(false);
        }
        catch (TaskCanceledException) when (!stop.IsCancellationRequested)
        {
            Problems.Note("inventory", "Could not upload the inventory. The connection to the server timed out.");
        }
        catch (Exception e) when (!stop.IsCancellationRequested)
        {
            // the real reason of a failed request is one deeper
            Problems.Note("inventory", $"Could not upload the inventory. {Errors.MessageOf(e.InnerException ?? e)}.");
        }
    }

    private static void StartUpdateScan()
    {
        if (DateTime.UtcNow - Sent.UpdatesAsked <= Daily)
        {
            return;
        }

        // it can hang for good, then nobody would notice the list gets old
        if (updateScan is { IsCompleted: false })
        {
            Problems.Note("windows-update", "The Windows Update scan for missing updates did not finish within a day. Starting a new scan.");
        }

        Sent.UpdatesAsked = DateTime.UtcNow;
        Save();
        updateScan = Task.Run(ScanUpdates);
    }

    private static void ScanUpdates()
    {
        try
        {
            updates = WindowsUpdates.Scan() ?? updates;
        }
        catch (Exception e)
        {
            Problems.Note("windows-update", $"Windows Update scan failed: {e.Message.Trim()} (0x{e.HResult:X8})");
            Sent.UpdatesAsked = DateTime.UtcNow - Daily + Retry;
            Save();
        }

        // hundreds of COM objects, and the service hardly ever collects by itself
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    private static void StartPolicyRead()
    {
        if (policyRead is { IsCompleted: false } || DateTime.UtcNow - Sent.PolicyAsked <= Daily)
        {
            return;
        }

        Sent.PolicyAsked = DateTime.UtcNow;
        Save();
        policyRead = Task.Run(() =>
        {
            try
            {
                policy = GroupPolicy.Read();
            }
            catch (Exception e)
            {
                Problems.Note("group policy", $"Could not read Group Policy: {e.Message}");
            }
        });
    }

    private static async Task SendWhenDue(CancellationToken stop)
    {
        var now = DateTime.UtcNow;
        var settings = Settings.Read();
        var hasNews = (updates is not null && updates.Checked != Sent.Updates) || (policy is not null && policy.Checked != Sent.Policy);
        var news = $"{updates?.Checked} {policy?.Checked}";
        var isDue = isWanted || hasNews || Sent.Server != settings.Server || now - Sent.At >= Daily;
        var isTooSoon = now - gathered < Retry && !isWanted && (!hasNews || news == triedNews);
        if (settings.Server is null || !isDue || isTooSoon)
        {
            return;
        }

        gathered = now;
        triedNews = news;
        isWanted = false;
        if (Identity.Load() is not { } identity || identity.Server != settings.Server)
        {
            return;
        }

        var report = Inventory.Gather(updates, policy);
        var fingerprint = InventoryFingerprint.Of(report);
        using var api = new ServerApi(settings.Server, settings.Fingerprint, TimeSpan.FromSeconds(60));
        if (fingerprint == Sent.Fingerprint && Sent.Server == settings.Server && !hasNews)
        {
            var (same, _) = await api.Post<CheckInAnswer>("api/clients/inventory/same", new Nothing(), identity.Key, stop)
                .ConfigureAwait(false);
            if (same == HttpStatusCode.OK)
            {
                Sent.At = now;
                Save();
                return;
            }
        }

        var (code, _) = await api.Post<CheckInAnswer>("api/clients/inventory", report, identity.Key, stop).ConfigureAwait(false);
        if (code != HttpStatusCode.OK)
        {
            Problems.Note("inventory", $"Could not upload the inventory. The server returned HTTP {(int) code}.");
            return;
        }

        Sent.At = now;
        Sent.Fingerprint = fingerprint;
        Sent.Server = settings.Server;
        Sent.Updates = report.MissingChecked;
        Sent.Policy = report.GroupPolicy?.Checked;
        Save();

        var printers = Count(report.Printers?.Count ?? 0, "printer");
        var disks = Count(report.Disks.Count, "disk");
        Logbook.Add("monitor", "ok", "Sent the inventory", $"{report.Software.Count} apps, {printers} and {disks}.");
        Logbook.Hardware(report.Manufacturer, report.Model, report.Serial);
    }

    private static string Count(int number, string thing) => number == 1 ? $"1 {thing}" : $"{number} {thing}s";

    private static SentState Load()
    {
        var values = new Dictionary<string, string>();
        try
        {
            if (File.Exists(StateFile))
            {
                foreach (var line in File.ReadAllLines(StateFile))
                {
                    var parts = line.Split(new[] { '=' }, 2);
                    values[parts[0]] = parts[parts.Length - 1];
                }
            }
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            // sent again, as on a new computer
        }

        return new SentState
        {
            At = Time(values, "sent"),
            Fingerprint = Text(values, "as"),
            Server = Text(values, "to"),
            Updates = Text(values, "missing"),
            Policy = Text(values, "policy"),
            UpdatesAsked = Time(values, "asked"),
            PolicyAsked = Time(values, "policyAsked"),
        };
    }

    private static string? Text(Dictionary<string, string> values, string name) =>
        values.TryGetValue(name, out var value) && value.Length > 0 ? value : null;

    private static DateTime Time(Dictionary<string, string> values, string name) =>
        DateTime.TryParse(Text(values, name), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time)
            ? time.ToUniversalTime()
            : DateTime.MinValue;

    private static void Save()
    {
        var lines = new[]
        {
            $"sent={TextOf(Sent.At)}",
            $"as={Sent.Fingerprint}",
            $"to={Sent.Server}",
            $"missing={Sent.Updates}",
            $"policy={Sent.Policy}",
            $"asked={TextOf(Sent.UpdatesAsked)}",
            $"policyAsked={TextOf(Sent.PolicyAsked)}",
        };
        try
        {
            File.WriteAllLines(StateFile, lines);
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            // still in memory
        }
    }

    private static string TextOf(DateTime time) => time == DateTime.MinValue ? "" : time.ToString("o", CultureInfo.InvariantCulture);

    /// <summary>what the server has, and when Windows was last asked. In a file, so a restart doesn't send it all again</summary>
    private sealed class SentState
    {
        public DateTime At { get; set; }
        public string? Fingerprint { get; set; }
        public string? Server { get; set; }
        public string? Updates { get; set; }
        public string? Policy { get; set; }
        public DateTime UpdatesAsked { get; set; }
        public DateTime PolicyAsked { get; set; }
    }
}
