using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using RabbidLab.Shared;

namespace RabbidLab.Server;

// a client only speaks for its own computer, but it's still input: every text and list has a limit
public sealed partial class Inventories
{
    public const int MaxPrograms = 3000;
    public const int MaxUpdates = 3000;
    public const int MaxText = 200;
    public const int MaxGpos = 60;
    public const int MaxPrinters = 300;
    public const int MaxHistory = 100;

    private const int MaxDisks = 32;
    private const int MaxGpErrors = 10;
    private const int MaxGpErrorText = 400;
    private const int SecondsInDay = 86400;

    public static readonly string[] GpoWhy = ["security", "wmi", "disabled", "link", "empty"];
    public static readonly string[] HistoryResults = ["installed", "failed", "cancelled", "pending"];
    public static readonly string[] PrinterKinds = ["tcpip", "lpr", "ipp", "wsd", "share", "universal", "virtual", "local"];
    public static readonly string[] MemberKinds = ["local", "localgroup", "user", "group", "computer", "wellknown", "unknown"];

    /// <summary>older clients send these as Group Policy errors, but nothing went wrong</summary>
    public static bool GpNoise(string? text) =>
        text is not null
        && (text.StartsWith("Group Policy bandwidth estimation failed", StringComparison.OrdinalIgnoreCase) || GpCompleted().IsMatch(text.Trim()));

    [GeneratedRegex(@"^Completed .+ Extension Processing in \d+ milliseconds\.$", RegexOptions.IgnoreCase)]
    private static partial Regex GpCompleted();

    private static void CutToSize(DeviceInventory inventory)
    {
        inventory.Manufacturer = Cut(inventory.Manufacturer);
        inventory.Model = Cut(inventory.Model);
        inventory.Serial = Cut(inventory.Serial);
        inventory.Processor = Cut(inventory.Processor);
        inventory.Memory = Math.Max(0, inventory.Memory);

        inventory.Disks = Disks(inventory.Disks);
        inventory.Software = Programs(inventory.Software);
        inventory.Updates = Updates(inventory.Updates);
        inventory.Missing = Updates(inventory.Missing);

        inventory.Admins = inventory.Admins is { } admins ? Members(admins) : null;
        inventory.Locals = inventory.Locals is { } locals ? Accounts(locals) : null;
        inventory.Printers = inventory.Printers is { } printers ? PrintersOf(printers) : null;
        inventory.PrinterDrivers = inventory.PrinterDrivers is { } drivers ? Drivers(drivers) : null;
        inventory.History = inventory.History is { } history ? HistoryOf(history) : null;
        inventory.Nics = inventory.Nics is { } cards ? Cards(cards) : null;
        inventory.GroupPolicy = inventory.GroupPolicy is { } policy ? Policy(policy) : null;
    }

    private static string? Cut(string? text) => Cut(text, MaxText);

    private static string? Cut(string? text, int longest)
    {
        var trimmed = PlainText.Trimmed(text);
        return trimmed?.Length > longest ? trimmed[..longest] : trimmed;
    }

    // the list or a line in it can be null, json allows that
    private static IEnumerable<T> Named<T>(List<T>? items, Func<T, string?> name, int most) where T : class =>
        (items ?? []).Where(item => item is not null && !string.IsNullOrWhiteSpace(name(item))).Take(most);

    private static string OneOf(string[] known, string? value, string otherwise) =>
        value is not null && known.Contains(value) ? value : otherwise;

    private static List<DeviceDisk> Disks(List<DeviceDisk>? disks) =>
        Named(disks, disk => disk.Name, MaxDisks)
            .Select(disk => new DeviceDisk { Name = Cut(disk.Name) ?? "", Total = Math.Max(0, disk.Total), Free = Math.Max(0, disk.Free) })
            .ToList();

    // a card reader without a card has no size
    private static List<DeviceDisk> UsableDisks(List<DeviceDisk> disks) =>
        disks.Where(disk => disk is { Total: > 0 } && !string.IsNullOrWhiteSpace(disk.Name))
            .Take(MaxDisks)
            .Select(disk => new DeviceDisk { Name = Cut(disk.Name) ?? "", Total = disk.Total, Free = Math.Clamp(disk.Free, 0, disk.Total) })
            .ToList();

    private static List<DeviceProgram> Programs(List<DeviceProgram>? programs) =>
        Named(programs, program => program.Name, MaxPrograms)
            .Select(program => new DeviceProgram
            {
                Name = Cut(program.Name) ?? "",
                Version = Cut(program.Version),
                Publisher = Cut(program.Publisher),
                Installed = Cut(program.Installed),
            })
            .ToList();

    // some have no KB number, those go by their title
    private static List<DeviceUpdate> Updates(List<DeviceUpdate>? updates) =>
        Named(updates, update => update.Kb + update.Title, MaxUpdates)
            .Select(update => new DeviceUpdate
            {
                Kb = Cut(update.Kb) ?? "",
                Title = Cut(update.Title),
                Kind = Cut(update.Kind),
                Installed = Cut(update.Installed),
                Definition = update.Definition,
            })
            .ToList();

    private static List<DevicePrinter> PrintersOf(List<DevicePrinter> printers) =>
        Named(printers, printer => printer.Name, MaxPrinters)
            .Select(printer => new DevicePrinter
            {
                Name = Cut(printer.Name) ?? "",
                Driver = Cut(printer.Driver),
                Port = Cut(printer.Port),
                Kind = OneOf(PrinterKinds, printer.Kind, "local"),
                Address = Cut(printer.Address),
                Shared = printer.Shared,
                Offline = printer.Offline,
                Location = Cut(printer.Location),
            })
            .ToList();

    private static List<string> Drivers(List<string> drivers) =>
        drivers.Select(driver => Cut(driver))
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxPrinters)
            .ToList();

    private static List<DeviceHistory> HistoryOf(List<DeviceHistory> history) =>
        Named(history, update => update.Title, MaxHistory)
            .Select(update => new DeviceHistory
            {
                Title = Cut(update.Title) ?? "",
                Kb = Cut(update.Kb),
                Date = update.Date,
                Result = OneOf(HistoryResults, update.Result, "installed"),
            })
            .ToList();

    private static List<DeviceNic> Cards(List<DeviceNic> cards) =>
        cards.Where(card => card is not null && WakeOnLan.Mac(card.Mac) is not null)
            .Take(WakeOnLan.Most)
            .Select(card => new DeviceNic
            {
                Name = Cut(card.Name) ?? "",
                Mac = WakeOnLan.Text(WakeOnLan.Mac(card.Mac)!),
                Kind = card.Kind == "wifi" ? "wifi" : "wired",
                Ip = IPAddress.TryParse(card.Ip, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork ? ip.ToString() : null,
                Prefix = card.Prefix is >= 1 and <= 30 ? card.Prefix : 0,
                Up = card.Up,
                Wake = card.Wake,
                WakeOff = card.WakeOff,
            })
            .ToList();

    private static List<WindowsMember> Members(List<WindowsMember> members) =>
        Named(members, member => member.Name, WindowsMember.Max)
            .Select(member => new WindowsMember
            {
                Name = Cut(member.Name) ?? "",
                Sid = Cut(member.Sid),
                Kind = OneOf(MemberKinds, member.Kind, "unknown"),
            })
            .ToList();

    private static List<WindowsAccount> Accounts(List<WindowsAccount> accounts) =>
        Named(accounts, account => account.Name, WindowsMember.Max)
            .Select(account => new WindowsAccount
            {
                Name = Cut(account.Name) ?? "",
                FullName = Cut(account.FullName),
                Description = Cut(account.Description),
                Enabled = account.Enabled,
                Locked = account.Locked,
                NeverExpires = account.NeverExpires,
                BuiltIn = account.BuiltIn,
                LastSignIn = Cut(account.LastSignIn),
                PasswordSet = Cut(account.PasswordSet),
            })
            .ToList();

    private static DeviceGroupPolicy Policy(DeviceGroupPolicy policy) => new()
    {
        Checked = policy.Checked,
        Computer = policy.Computer is { } computer ? Side(computer) : null,
        User = policy.User is { } user ? Side(user) : null,
        Errors = Errors(policy.Errors),
        Local = policy.Local is { } local ? LocalPolicy(local) : null,
    };

    private static DeviceGpSide Side(DeviceGpSide side) => new()
    {
        Who = Cut(side.Who) ?? "",
        Som = Cut(side.Som),
        Refreshed = side.Refreshed,
        Took = double.IsFinite(side.Took) ? Math.Clamp(side.Took, 0, SecondsInDay) : 0,
        Slow = side.Slow,
        Dc = Cut(side.Dc),
        Applied = Gpos(side.Applied, _ => null),
        Denied = Gpos(side.Denied, gpo => OneOf(GpoWhy, gpo.Why, "empty")),
    };

    private static List<DeviceGpo> Gpos(List<DeviceGpo>? gpos, Func<DeviceGpo, string?> why) =>
        Named(gpos, gpo => gpo.Id, MaxGpos)
            .Select(gpo => new DeviceGpo
            {
                Id = Cut(gpo.Id)!.ToUpperInvariant(),
                Name = Cut(gpo.Name) ?? Cut(gpo.Id)!,
                Link = Cut(gpo.Link),
                Why = why(gpo),
            })
            .ToList();

    private static List<DeviceGpError> Errors(List<DeviceGpError>? errors) =>
        Named((errors ?? []).FindAll(error => !GpNoise(error?.Text)), error => error.Text, MaxGpErrors)
            .Select(error => new DeviceGpError
            {
                When = error.When,
                Source = Cut(error.Source) ?? "Group Policy",
                Text = Cut(error.Text, MaxGpErrorText)!,
                Warning = error.Warning,
            })
            .ToList();

    private static DeviceLocalPolicy LocalPolicy(DeviceLocalPolicy local) => new()
    {
        MinLength = Sensible(local.MinLength),
        MaxAge = Sensible(local.MaxAge),
        History = Sensible(local.History),
        Lockout = Sensible(local.Lockout),
        LockoutMinutes = Sensible(local.LockoutMinutes),
        Firewall = Cut(local.Firewall),
        Rdp = Cut(local.Rdp),
        Uac = local.Uac,
        Smb1 = local.Smb1,
        AuditLogon = Cut(local.AuditLogon),
    };

    private static int? Sensible(int? number) => number is >= 0 and <= 100_000 ? number : null;
}
