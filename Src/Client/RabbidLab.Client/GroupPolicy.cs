using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace RabbidLab.Client;

/// <summary>what Group Policy did here, from gpresult and the event logs. It only reads</summary>
internal static class GroupPolicy
{
    // Group Policy itself, the first of the extensions
    private const string Infrastructure = "{00000000-0000-0000-0000-000000000000}";
    private const int MostGpos = 60;
    private const DateTimeStyles Utc = DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal;

    public static GroupPolicyReport Read()
    {
        var report = new GroupPolicyReport
        {
            Checked = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
            Computer = Results("computer", null),
        };
        if (DomainUser() is { } user)
        {
            report.User = Results("user", user);
        }

        if (report.Computer is not null)
        {
            report.Computer.Dc = DomainController();
        }

        report.Errors = GroupPolicyErrors.Read(LastRefresh(report).AddMinutes(-10));
        report.Local = LocalPolicy.Read();
        return report;
    }

    // local accounts have no Group Policy of their own
    private static string? DomainUser() => (Machine.Users() ?? "")
        .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
        .Select(user => user.Trim())
        .FirstOrDefault(user => user.Contains('\\') && !user.StartsWith(Machine.Name + "\\", StringComparison.OrdinalIgnoreCase));

    private static DateTime LastRefresh(GroupPolicyReport report)
    {
        var refreshes = new[] { report.Computer?.Refreshed, report.User?.Refreshed }
            .Where(at => at is not null)
            .Select(at => DateTime.Parse(at, CultureInfo.InvariantCulture, Utc));
        return refreshes.DefaultIfEmpty(DateTime.UtcNow.AddHours(-2)).Max();
    }

    private static string? DomainController()
    {
        using var history = MachineKey.Open(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Group Policy\History");
        var name = (history?.GetValue("DCName") as string)?.Trim('\\');
        return string.IsNullOrEmpty(name) ? null : name;
    }

    private static GpSideReport? Results(string scope, string? user)
    {
        // users have no business reading the computer's results
        var file = Folder.Kept($"gp-{scope}.xml");
        try
        {
            var target = user is null ? "" : $"/user \"{user}\" ";
            var gpresult = WindowsTool.Run("gpresult.exe", $"{target}/scope {scope} /x \"{file}\" /f", TimeSpan.FromSeconds(90));
            if (gpresult.ExitCode != 0 || !File.Exists(file))
            {
                // a user without any is normal
                if (user is null)
                {
                    Problems.Note("group policy", "gpresult could not read the computer's Group Policy results.");
                }

                return null;
            }

            var results = Child(XDocument.Load(file).Root, user is null ? "ComputerResults" : "UserResults");
            return results is null ? null : Side(results, user ?? Machine.Name);
        }
        catch (Exception e) when (Errors.IsNoAccess(e) || e is XmlException or InvalidOperationException or Win32Exception)
        {
            Problems.Note("group policy", $"Could not read the Group Policy results for the {scope}: {e.Message}");
            return null;
        }
        finally
        {
            Delete(file);
        }
    }

    private static void Delete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            // written over next time
        }
    }

    private static GpSideReport Side(XElement results, string who)
    {
        var side = new GpSideReport
        {
            Who = Text(results, "Name") ?? who,
            Som = Text(results, "SOM"),
            Slow = Text(results, "SlowLink") == "true",
        };
        SetTimes(side, Children(results, "ExtensionStatus").ToList());
        foreach (var gpo in Children(results, "GPO"))
        {
            AddGpo(side, gpo);
        }

        return side;
    }

    // from when Group Policy started to when its last extension was done
    private static void SetTimes(GpSideReport side, List<XElement> extensions)
    {
        var itself = extensions.FirstOrDefault(extension =>
            string.Equals(Text(extension, "Identifier"), Infrastructure, StringComparison.OrdinalIgnoreCase));
        if (Time(Text(itself, "BeginTime")) is not { } begin)
        {
            return;
        }

        var end = extensions
            .Where(extension => Time(Text(extension, "BeginTime")) >= begin)
            .Select(extension => Time(Text(extension, "EndTime")))
            .Max() ?? begin;
        side.Refreshed = end.ToString("o", CultureInfo.InvariantCulture);
        side.Took = Math.Round(Math.Max(0, (end - begin).TotalSeconds), 1);
    }

    private static void AddGpo(GpSideReport side, XElement gpo)
    {
        var id = Text(Child(gpo, "Path"), "Identifier") ?? "";
        var link = Child(gpo, "Link");
        var order = Text(link, "AppliedOrder");

        // the computer's own policy is listed even when nothing is set in it
        if (id.Length == 0 || (id == "LocalGPO" && order == "0"))
        {
            return;
        }

        var report = new GpGpoReport
        {
            Id = id.ToUpperInvariant(),
            Name = Text(gpo, "Name") ?? id,
            Link = Text(link, "SOMPath"),
        };
        var isApplied = order is not null && order != "0";
        if (!isApplied)
        {
            report.Why = WhyDenied(gpo, link);
        }

        var gpos = isApplied ? side.Applied : side.Denied;
        if (gpos.Count < MostGpos)
        {
            gpos.Add(report);
        }
    }

    private static string WhyDenied(XElement gpo, XElement? link)
    {
        if (Text(gpo, "AccessDenied") == "true")
        {
            return "security";
        }

        if (Text(gpo, "FilterAllowed") == "false" && Text(gpo, "IsValid") != "false")
        {
            return "wmi";
        }

        if (Text(link, "Enabled") == "false")
        {
            return "link";
        }

        return Text(gpo, "Enabled") == "false" ? "disabled" : "empty";
    }

    private static XElement? Child(XElement? parent, string name) => Children(parent, name).FirstOrDefault();

    private static IEnumerable<XElement> Children(XElement? parent, string name) =>
        parent?.Elements().Where(child => child.Name.LocalName == name) ?? Enumerable.Empty<XElement>();

    private static string? Text(XElement? parent, string name)
    {
        var text = Child(parent, name)?.Value.Trim();
        return string.IsNullOrEmpty(text) ? null : text;
    }

    // gpresult's times are UTC without saying so, and 1601 when it never happened
    private static DateTime? Time(string? text)
    {
        if (DateTime.TryParse(text, CultureInfo.InvariantCulture, Utc, out var time) && time.Year > 2000)
        {
            return time;
        }

        return null;
    }
}
