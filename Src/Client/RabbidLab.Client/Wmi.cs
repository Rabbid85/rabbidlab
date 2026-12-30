using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>the WMI tool: runs a query on this computer, or lists the namespaces and classes to pick from</summary>
internal static class Wmi
{
    private const int MostRows = 5000;
    private const int MostClasses = 6000;

    // letters in one answer, about 1 MB
    private const int MostText = 1_000_000;

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    public static bool Is(AccountOrder order) => order.Action is AccountOrder.Wmi or AccountOrder.WmiClasses;

    public static AccountAnswer Do(AccountOrder order)
    {
        var isQuery = order.Action == AccountOrder.Wmi;
        var problem = WmiAsk.BadSpace(order.Space);
        if (problem is null && isQuery)
        {
            problem = WmiAsk.BadQuery(order.Query);
        }

        if (problem is not null)
        {
            return AccountAnswer.Failed(order.Id, problem);
        }

        var space = WmiAsk.Space(order.Space);
        try
        {
            var scope = new ManagementScope(space, new ConnectionOptions { Timeout = Limit });
            scope.Connect();
            return isQuery ? Query(scope, order.Query!.Trim()) : Classes(scope, space);
        }
        catch (ManagementException e) when (e.ErrorCode == ManagementStatus.Timedout && !isQuery)
        {
            // the first list after a restart takes Windows most of a minute, the next one a moment
            return AccountAnswer.Failed(order.Id, "Windows is still building the WMI class list. Try again in a minute.");
        }
        catch (ManagementException e)
        {
            return AccountAnswer.Failed(order.Id, Explain(e, space));
        }
        catch (UnauthorizedAccessException)
        {
            return AccountAnswer.Failed(order.Id, "Access denied, even when running as SYSTEM.");
        }
        catch (Exception e) when (e is COMException or ArgumentException or InvalidOperationException)
        {
            return AccountAnswer.Failed(order.Id, $"WMI error: {Errors.MessageOf(e)}.");
        }
    }

    private static AccountAnswer Query(ManagementScope scope, string query)
    {
        var options = new EnumerationOptions
        {
            Timeout = Limit,
            Rewindable = false,
            BlockSize = 200,
        };
        var rows = new List<Dictionary<string, string>>();
        var names = new List<string>();
        var kinds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var length = 0;
        var isMore = false;
        foreach (var item in WmiRows.Of(scope, query, options))
        {
            if (rows.Count >= MostRows || length >= MostText)
            {
                isMore = true;
                break;
            }

            var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in item.Properties)
            {
                if (!kinds.ContainsKey(property.Name))
                {
                    kinds[property.Name] = "";
                    names.Add(property.Name);
                }

                if (property.Value is null)
                {
                    continue;
                }

                var text = WmiText.Of(property);
                if (kinds[property.Name].Length == 0)
                {
                    kinds[property.Name] = WmiText.KindOf(property, text);
                }

                row[property.Name] = text;
                length += text.Length;
            }

            rows.Add(row);
        }

        var columns = InAskedOrder(names, query);
        return new AccountAnswer
        {
            Ok = true,
            Columns = columns,
            Kinds = columns.Select(name => kinds[name].Length == 0 ? "text" : kinds[name]).ToList(),
            Rows = rows.Select(row => columns.Select(name => row.TryGetValue(name, out var text) ? text : "").ToList()).ToList(),
            More = isMore,
        };
    }

    // WMI gives them in its own order. The ones the query names come first, in the order it names them
    private static List<string> InAskedOrder(List<string> names, string query)
    {
        var select = Regex.Match(query, @"^\s*select\s+(.+?)\s+from\s", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        var asked = select.Groups[1].Value.Split(',').Select(name => name.Trim()).ToList();
        return names
            .Select(name => new { Name = name, Place = asked.FindIndex(one => one.Equals(name, StringComparison.OrdinalIgnoreCase)) })
            .OrderBy(column => column.Place < 0 ? int.MaxValue : column.Place)
            .Select(column => column.Name)
            .ToList();
    }

    private static AccountAnswer Classes(ManagementScope scope, string space)
    {
        var options = new EnumerationOptions { Timeout = Limit, Rewindable = false };
        var spaces = WmiRows.Of(scope, "SELECT Name FROM __NAMESPACE", options)
            .Select(row => $@"{space}\{row["Name"]}")
            .ToList();

        var everyLevel = new EnumerationOptions
        {
            Timeout = Limit,
            Rewindable = false,
            EnumerateDeep = true,
            BlockSize = 500,
        };
        var classes = WmiRows.Of(scope, "SELECT * FROM meta_class", everyLevel)
            .Select(row => (string) row["__CLASS"])
            .Where(name => !IsInternal(name))
            .Take(MostClasses)
            .ToList();

        spaces.Sort(StringComparer.OrdinalIgnoreCase);
        classes.Sort(StringComparer.OrdinalIgnoreCase);
        return new AccountAnswer
        {
            Ok = true,
            Spaces = spaces,
            Classes = classes,
        };
    }

    private static bool IsInternal(string className) => className.StartsWith("__", StringComparison.Ordinal);

    // the page puts the computer's name in front of these
    private static string Explain(ManagementException e, string space) => e.ErrorCode switch
    {
        ManagementStatus.InvalidNamespace => $"Namespace {space} was not found.",
        ManagementStatus.InvalidClass or ManagementStatus.NotFound => $"Class not found in {space}.",
        ManagementStatus.InvalidQuery or ManagementStatus.InvalidQueryType =>
            $"Invalid query. Check the class and property names. ({Errors.MessageOf(e)}.)",
        ManagementStatus.AccessDenied => "WMI access denied, even when running as SYSTEM.",
        ManagementStatus.Timedout => "The query timed out after 30 seconds. Narrow it with a WHERE clause.",
        _ => $"WMI error: {Errors.MessageOf(e)}.",
    };
}
