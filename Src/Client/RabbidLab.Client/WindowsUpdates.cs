using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;

namespace RabbidLab.Client;

/// <summary>what Windows Update said, all from one scan</summary>
internal sealed class WindowsUpdateScan
{
    public WindowsUpdateScan(List<UpdateReport> missing, List<HistoryReport>? history)
    {
        Missing = missing;
        History = history;
        Checked = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
    }

    public List<UpdateReport> Missing { get; }

    /// <summary>null when it couldn't be read</summary>
    public List<HistoryReport>? History { get; }

    /// <summary>ISO 8601</summary>
    public string Checked { get; }
}

/// <summary>asks Windows Update, or the WSUS server this computer uses, what's missing. It never installs anything</summary>
internal static class WindowsUpdates
{
    // Windows Update's own IDs, the names are in the language of Windows
    private const string DefinitionUpdates = "e0789628-ce08-4437-be74-2495b842f43b";
    private const string Upgrades = "3689bdc8-b205-4af4-8d4a-a63924c5e9d5";
    private const string MicrosoftUpdate = "7971f918-a847-4430-9279-4a52d1efe18d";

    private const int ServiceById = 3;
    private const int Optional = 4;
    private const int Installation = 1;
    private const int MostHistoryRead = 300;
    private const int MostHistory = 100;

    /// <summary>takes minutes. Null when this Windows has no Windows Update, throws when nothing answered</summary>
    public static WindowsUpdateScan? Scan()
    {
        if (Type.GetTypeFromProgID("Microsoft.Update.Session") is not { } type)
        {
            return null;
        }

        dynamic session = Activator.CreateInstance(type);
        var found = new FoundUpdates();
        var hasAnswer = false;
        Exception? problem = null;
        foreach (var service in Services())
        {
            try
            {
                Search(session, service, found);
                hasAnswer = true;
            }
            catch (Exception e)
            {
                // the others can still answer
                problem ??= e;
            }
        }

        hasAnswer |= SearchAsServer(found);
        if (!hasAnswer)
        {
            throw problem ?? new InvalidOperationException("The Windows Update service is not available.");
        }

        var missing = found.Updates
            .OrderBy(update => update.Definition)
            .ThenBy(update => update.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new WindowsUpdateScan(missing, History(session.CreateUpdateSearcher()));
    }

    // the usual one (null), every registered one, and Microsoft Update. The usual one alone misses updates the Settings page shows
    private static List<string?> Services()
    {
        var services = new List<string?> { null };
        try
        {
            if (Type.GetTypeFromProgID("Microsoft.Update.ServiceManager") is { } type)
            {
                dynamic manager = Activator.CreateInstance(type);
                foreach (dynamic service in manager.Services)
                {
                    services.Add((string) service.ServiceID);
                }
            }
        }
        catch (Exception)
        {
            // the usual one is still asked
        }

        services.Add(MicrosoftUpdate);
        return services.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void Search(dynamic session, string? service, FoundUpdates found)
    {
        dynamic searcher = session.CreateUpdateSearcher();
        if (service is not null)
        {
            searcher.ServerSelection = ServiceById;
            searcher.ServiceID = service;
        }

        dynamic result = searcher.Search("IsInstalled=0 and IsHidden=0");
        foreach (dynamic update in result.Updates)
        {
            // the scan of Windows Server knows them only by title
            found.Titles.Add((string) update.Title);
            if (!found.Ids.Add((string) update.Identity.UpdateID) || (int) update.DeploymentAction == Optional)
            {
                continue;
            }

            if (Report(update) is UpdateReport report)
            {
                found.Updates.Add(report);
            }
        }
    }

    // null for a new version of Windows, that's a decision of its own
    private static UpdateReport? Report(dynamic update)
    {
        var report = new UpdateReport { Title = (string) update.Title };
        foreach (dynamic id in update.KBArticleIDs)
        {
            report.Kb = "KB" + (string) id;
            break;
        }

        // an update is in several: what kind it is, and the products it's for
        foreach (dynamic category in update.Categories)
        {
            var id = (string) category.CategoryID;
            if (IsSame(id, Upgrades))
            {
                return null;
            }

            report.Definition |= IsSame(id, DefinitionUpdates);
            if (report.Kind is null || IsSame((string) category.Type, "UpdateClassification"))
            {
                report.Kind = (string) category.Name;
            }
        }

        return report;
    }

    // Windows Server has a scan of its own that finds a few more. False when there's none, or it wouldn't answer
    private static bool SearchAsServer(FoundUpdates found)
    {
        try
        {
            using var operations = new ManagementClass(@"root\Microsoft\Windows\WindowsUpdate", "MSFT_WUOperations", null);
            using var arguments = operations.GetMethodParameters("ScanForUpdates");
            arguments["SearchCriteria"] = "IsInstalled=0";
            var options = new InvokeMethodOptions { Timeout = TimeSpan.FromMinutes(15) };
            using var result = operations.InvokeMethod("ScanForUpdates", arguments, options);
            foreach (var update in result?["Updates"] as ManagementBaseObject[] ?? Array.Empty<ManagementBaseObject>())
            {
                using (update)
                {
                    AddFromServer(update, found);
                }
            }

            return true;
        }
        catch (Exception e) when (Errors.IsNoAnswer(e) || e is InvalidCastException)
        {
            return false;
        }
    }

    private static void AddFromServer(ManagementBaseObject update, FoundUpdates found)
    {
        var title = update["Title"] as string;
        var id = update["UpdateID"] as string;
        if (string.IsNullOrWhiteSpace(title) || (id is not null && !found.Ids.Add(id)) || !found.Titles.Add(title!))
        {
            return;
        }

        var kb = update["KBArticleID"] as string;
        var report = new UpdateReport
        {
            Kb = string.IsNullOrEmpty(kb) ? "" : "KB" + kb,
            Title = title,
            Definition = IsDefinitionTitle(title!),
        };
        found.Updates.Add(report);
    }

    // the newest first, only the last try of each update and no antivirus definitions
    private static List<HistoryReport>? History(dynamic searcher)
    {
        try
        {
            var total = (int) searcher.GetTotalHistoryCount();
            var entries = new List<HistoryReport>();
            if (total <= 0)
            {
                return entries;
            }

            foreach (dynamic entry in searcher.QueryHistory(0, Math.Min(total, MostHistoryRead)))
            {
                var title = Inventory.Text((object) entry.Title);
                if (title is null || (int) entry.Operation != Installation || IsDefinitionTitle(title))
                {
                    continue;
                }

                var report = new HistoryReport
                {
                    Title = title,
                    Kb = Regex.Match(title, @"KB\d{6,8}").Value,
                    Date = ((DateTime) entry.Date).ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
                    Result = ResultName((int) entry.ResultCode),
                };
                entries.Add(report);
            }

            return entries
                .OrderByDescending(entry => entry.Date, StringComparer.Ordinal)
                .GroupBy(entry => entry.Kb.Length > 0 ? entry.Kb : entry.Title)
                .Select(tries => tries.First())
                .Take(MostHistory)
                .ToList();
        }
        catch (Exception)
        {
            return null;
        }
    }

    // 3 is installed with errors
    private static string ResultName(int code) => code switch
    {
        2 or 3 => "installed",
        4 => "failed",
        5 => "cancelled",
        _ => "pending",
    };

    private static bool IsDefinitionTitle(string title) =>
        title.IndexOf("Security Intelligence Update", StringComparison.OrdinalIgnoreCase) >= 0
        || title.IndexOf("Definition Update", StringComparison.OrdinalIgnoreCase) >= 0;

    private static bool IsSame(string? one, string? other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    private sealed class FoundUpdates
    {
        public HashSet<string> Ids { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Titles { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<UpdateReport> Updates { get; } = new();
    }
}
