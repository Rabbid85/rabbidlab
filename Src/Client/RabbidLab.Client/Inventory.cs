using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>reads what this computer is and has. InventorySender sends it</summary>
internal static class Inventory
{
    // what firmware says when nobody filled it in, a self-built PC has these
    private static readonly HashSet<string> Placeholders = new(StringComparer.OrdinalIgnoreCase)
    {
        "System Product Name",
        "System Serial Number",
        "System manufacturer",
        "System Version",
        "To Be Filled By O.E.M.",
        "To be filled by O.E.M",
        "Default string",
        "Not Specified",
        "Not Applicable",
        "Not Available",
        "None",
        "N/A",
        "Unknown",
        "OEM",
        "O.E.M.",
        "INVALID",
        "Empty",
        "Chassis Serial Number",
        "Base Board Serial Number",
        "BaseBoard Serial Number",
        "Board Serial Number",
        "No Asset Information",
        "0123456789",
        "1234567890",
        "123456789",
    };

    // what couldn't be read and why, only while Gather runs
    private static List<string>? misses;

    /// <summary>everything that's quick to read, with what Windows Update and Group Policy last said</summary>
    public static InventoryReport Gather(WindowsUpdateScan? updates, GroupPolicyReport? policy)
    {
        misses = new List<string>();
        var report = new InventoryReport
        {
            Memory = Memory(),
            Processor = Processor(),
            Started = Started(),
            Updates = InstalledUpdates(),
            Disks = Drives(),
            Software = InstalledPrograms.Read(),
            Printers = InventoryPrinters.Read(),
            PrinterDrivers = InventoryPrinters.Drivers(),
            Nics = InventoryNetworkCards.Read(),
            FastStartup = FastStartup(),
            RestartNeeded = IsRestartNeeded(),
            History = updates?.History,
            GroupPolicy = policy,
            Antivirus = Protection.Antivirus(),
            BitLocker = Protection.BitLocker(),
        };
        (report.Manufacturer, report.Model, report.Serial) = Hardware();
        if (updates is not null)
        {
            report.Missing = updates.Missing;
            report.MissingChecked = updates.Checked;
        }

        AddAccounts(report);
        try
        {
            report.Hardening = Hardening.Read();
        }
        catch (Exception e)
        {
            misses.Add($"Security settings: {e.Message}");
        }

        if (misses.Count > 0)
        {
            Problems.Note("inventory", $"Could not read {misses.Count} part(s) of the inventory. {misses[0]}");
        }

        misses = null;
        return report;
    }

    private static void AddAccounts(InventoryReport report)
    {
        try
        {
            var admins = WindowsUsers.Admins();
            report.Locals = WindowsUsers.Locals();
            report.Admins = admins;
        }
        catch (Exception)
        {
            // the server keeps the lists it had
        }
    }

    /// <summary>maker, model and serial number. The motherboard's when the computer has none of its own</summary>
    public static (string? Maker, string? Model, string? Serial) Hardware()
    {
        string? maker = null;
        string? model = null;
        string? serial = null;
        Wmi("SELECT Manufacturer, Model FROM Win32_ComputerSystem", system =>
        {
            maker = FilledIn(system["Manufacturer"]);
            model = FilledIn(system["Model"]);
        });
        Wmi("SELECT SerialNumber FROM Win32_BIOS", bios => serial = FilledIn(bios["SerialNumber"]));
        if (maker is null || model is null || serial is null)
        {
            Wmi("SELECT Manufacturer, Product, SerialNumber FROM Win32_BaseBoard", board =>
            {
                maker ??= FilledIn(board["Manufacturer"]);
                model ??= FilledIn(board["Product"]);
                serial ??= FilledIn(board["SerialNumber"]);
            });
        }

        return (maker, model, serial);
    }

    // 000000 and xxxxxxxx aren't serial numbers either
    private static string? FilledIn(object? value)
    {
        var text = Text(value);
        return text is null || Placeholders.Contains(text) || text.Distinct().Count() == 1 ? null : text;
    }

    /// <summary>null when it's in a workgroup</summary>
    public static string? Domain()
    {
        string? domain = null;
        Wmi("SELECT Domain, PartOfDomain FROM Win32_ComputerSystem", system =>
        {
            domain = system["PartOfDomain"] is true ? Text(system["Domain"]) : null;
        });
        return domain;
    }

    /// <summary>the fixed drives. Every check-in sends them too, for the disk alerts</summary>
    public static List<DiskReport> Drives()
    {
        var disks = new List<DiskReport>();
        try
        {
            foreach (var drive in DriveInfo.GetDrives().Where(drive => drive.DriveType == DriveType.Fixed && drive.IsReady))
            {
                var disk = new DiskReport
                {
                    Name = drive.Name.TrimEnd('\\'),
                    Total = drive.TotalSize,
                    Free = drive.TotalFreeSpace,
                };
                disks.Add(disk);
            }
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            // the ones before it are still good
        }

        return disks;
    }

    private static long Memory()
    {
        var bytes = 0L;
        Wmi("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem", system =>
        {
            bytes = Convert.ToInt64(system["TotalPhysicalMemory"], CultureInfo.InvariantCulture);
        });
        return bytes;
    }

    private static string? Processor()
    {
        var names = new List<string>();
        Wmi("SELECT Name FROM Win32_Processor", processor => names.Add(Text(processor["Name"]) ?? "Processor"));
        return names.Count > 1 ? $"{names.Count} × {names[0]}" : names.FirstOrDefault();
    }

    private static string? Started()
    {
        string? started = null;
        Wmi("SELECT LastBootUpTime FROM Win32_OperatingSystem", windows =>
        {
            if (windows["LastBootUpTime"] is string at)
            {
                started = ManagementDateTimeConverter.ToDateTime(at).ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);
            }
        });
        return started;
    }

    private static List<UpdateReport> InstalledUpdates()
    {
        var updates = new List<UpdateReport>();
        Wmi("SELECT HotFixID, Description, InstalledOn FROM Win32_QuickFixEngineering", hotfix =>
        {
            if (Text(hotfix["HotFixID"]) is not { } kb)
            {
                return;
            }

            var update = new UpdateReport
            {
                Kb = kb,
                Kind = Text(hotfix["Description"]),
                Installed = Day(Text(hotfix["InstalledOn"])),
            };
            updates.Add(update);
        });
        return updates;
    }

    // it needs hibernation, so it's off when that is
    private static bool? FastStartup()
    {
        try
        {
            if (MachineKey.Number(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled") is not { } isOn)
            {
                return null;
            }

            return isOn == 1 && MachineKey.Number(@"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled") != 0;
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            return null;
        }
    }

    private static bool IsRestartNeeded() =>
        HasKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired")
        || HasKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");

    private static bool HasKey(string path)
    {
        try
        {
            using var key = MachineKey.Open(path);
            return key is not null;
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            return false;
        }
    }

    internal static void Wmi(string query, Action<ManagementBaseObject> use)
    {
        Wmi(@"root\cimv2", query, use);
    }

    /// <summary>what Windows won't say is left out of the inventory, and the server hears about it</summary>
    internal static void Wmi(string space, string query, Action<ManagementBaseObject> use)
    {
        try
        {
            WmiRows.Read(space, query, use);
        }
        catch (Exception e) when (Errors.IsNoAnswer(e) || e is InvalidCastException or FormatException)
        {
            var className = Regex.Match(query, @"FROM\s+(\w+)").Groups[1].Value;
            misses?.Add($"{className}: {e.Message.Trim()}");
        }
    }

    /// <summary>null for nothing and for blanks</summary>
    internal static string? Text(object? value)
    {
        var text = Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim();
        return string.IsNullOrEmpty(text) ? null : text;
    }

    /// <summary>Windows writes 20261114 or 11/14/2026 in these places, we say 2026-11-14. Anything else stays as it is</summary>
    internal static string? Day(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var written = text!.Trim();
        var formats = new[] { "yyyyMMdd", "M/d/yyyy", "MM/dd/yyyy" };
        return DateTime.TryParseExact(written, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : written;
    }
}
