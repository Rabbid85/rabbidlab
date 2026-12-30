namespace RabbidLab.Server;

public sealed record ApproveParts(
    NewComputers Waiting,
    Installs Installs,
    SetupStore Setups,
    Images Images,
    Clients Clients,
    DeviceGroups Groups,
    Inventories Inventories,
    Confirmations Confirm,
    ActivityLog Log);

public static partial class InstallsApi
{
    // Known is its entry in Devices, for one that was here before
    private sealed record Approval(
        NewComputer Computer,
        string Name,
        Setup Setup,
        WinImage Image,
        HelloDisk Disk,
        Client? Known);

    private static IResult Approve(string id, ApproveForm form, HttpContext context, [AsParameters] ApproveParts parts)
    {
        var refused = Access.RefuseUnless(context, Permissions.JobsManage) ?? Access.RefuseUnless(context, Permissions.SeatsApprove);
        if (refused is not null)
        {
            return refused;
        }

        if (parts.Waiting.Find(id) is not { } computer)
        {
            return Results.NotFound(new { error = Gone });
        }

        // two people can approve the same one at the same moment
        lock (computer)
        {
            return CheckAndStart(computer, form, context, parts);
        }
    }

    private static IResult CheckAndStart(NewComputer computer, ApproveForm form, HttpContext context, ApproveParts parts)
    {
        if (parts.Setups.Find(form.Setup) is not { } setup)
        {
            return Problem("Select a setup.");
        }

        if (parts.Images.Find(setup.Image) is not { } image)
        {
            return Problem($"The setup {setup.Name} has no image to install. Select one on its page first.");
        }

        if (!File.Exists(image.File))
        {
            return Problem($"The image {image.Name} is not in {Path.GetDirectoryName(image.File)} any more.");
        }

        var name = form.Name?.Trim().ToUpperInvariant() ?? "";
        if ((Installs.NameProblem(name) ?? ComputerProblem(computer, parts)) is { } problem)
        {
            return Problem(problem);
        }

        var (disk, diskProblem) = PickDisk(computer.Disks!, form.Disk, Installs.Room(image.Size));
        if (disk is null)
        {
            return Problem(diskProblem!);
        }

        var known = parts.Clients.All().FirstOrDefault(client => IsNamed(client, name));
        if (known is not null && !IsSame(known, computer, parts.Inventories))
        {
            return Problem($"{name} is another computer in Devices. Enter another name.");
        }

        if (known is not null && Installs.Never(known) is { } never)
        {
            return Problem($"{never}.");
        }

        var client = known ?? new Client { Computer = name, Os = image.Os };
        var refused = RefuseSteps(setup, client, context, parts) ?? parts.Confirm.Refuse(context);
        return refused ?? Start(new Approval(computer, name, setup, image, disk, known), context, parts);
    }

    private static IResult Start(Approval approval, HttpContext context, ApproveParts parts)
    {
        var (computer, name, setup, image, disk, known) = approval;
        var install = new Install
        {
            New = true,
            Computer = name,
            Client = known?.Id,
            Setup = setup.Id,
            SetupName = setup.Name,
            Image = image.Id,
            Serial = computer.Serial,
            Model = computer.Kind.Length == 0 ? null : computer.Kind,
            Mac = computer.Mac,
            Via = computer.Via,
            Address = computer.Address,
            Disk = disk.Number,
            DiskSize = disk.Size,
            By = ActivityLog.Who(context),
        };

        // nobody needs this token, the computer gets its own when it next asks
        parts.Installs.Begin(install);
        computer.Install = install.Id;
        computer.Problem = null;
        parts.Log.Record(
            context,
            "clients",
            "imaging.approve",
            $"Approved {BootApi.Words(computer)} to be set up as {name} with {setup.Name}",
            "ok",
            $"Image {image.Name}. Erases disk {disk.Number}, {disk.Name ?? "unnamed"}.",
            target: name);
        return Results.Ok(new { id = install.Id });
    }

    private static IResult Problem(string error) => Results.BadRequest(new { error });

    private static string? ComputerProblem(NewComputer computer, ApproveParts parts)
    {
        if (!parts.Waiting.Here(computer))
        {
            return "That computer stopped responding. Start it from the boot media again.";
        }

        if (parts.Installs.Find(computer.Install) is { } install && Installs.Going(install))
        {
            return "That computer is already approved.";
        }

        return computer.Disks is null
            ? "That computer started from boot media made by an older version. Download it again under Boot media, and start the computer from the new one."
            : null;
    }

    private static (HelloDisk? Disk, string? Problem) PickDisk(IReadOnlyList<HelloDisk> disks, int? number, long room)
    {
        var fits = disks.Where(disk => disk.Size >= room).ToList();
        if (fits.Count == 0)
        {
            var why = disks.Count == 0
                ? "Windows PE found no disk in that computer. It may need a storage driver."
                : "That computer has none.";
            return (null, $"The image needs a disk of {room >> 30} GB. {why}");
        }

        var disk = number is null && fits.Count == 1 ? fits[0] : fits.Find(disk => disk.Number == number);
        return (disk, disk is null ? "Select the disk to erase." : null);
    }

    private static bool IsNamed(Client client, string name) =>
        string.Equals(client.Computer.Split('.')[0], name, StringComparison.OrdinalIgnoreCase);

    // a name in Devices stays with its computer, only the same serial number gets it back
    private static bool IsSame(Client known, NewComputer computer, Inventories inventories) =>
        known.Approved is not null
        && computer.Serial.Length > 0
        && string.Equals(inventories.Get(known.Id)?.Serial, computer.Serial, StringComparison.OrdinalIgnoreCase);

    // approving runs the setup's steps in the group the computer ends up in, so it takes the right to do that by hand
    private static IResult? RefuseSteps(Setup setup, Client client, HttpContext context, ApproveParts parts)
    {
        var steps = parts.Setups.Steps(setup);
        if (ImagingApi.Refused(context, steps) is { } refused)
        {
            return refused;
        }

        List<string> needs = [.. JobPermissions.NeedsOf(context, steps), Permissions.SeatsApprove];
        if (ImagingApi.Reaches(context, needs, client))
        {
            return null;
        }

        var group = parts.Groups.Find(parts.Groups.Of(client))?.Name ?? "their group";
        return Access.Forbidden($"Your roles cannot run this setup's steps on computers in {group}.");
    }
}
