using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>the images and capturing them, what the reference computer sends is in CaptureApi</summary>
public static partial class ImagesApi
{
    /// <summary>the one open request that's bigger than a form</summary>
    public const string PiecePath = $"{BootApi.Start}/capture/piece";

    private const int MostSoftware = 60;

    // how long the reference computer has to pick up the job
    private static readonly TimeSpan JobLife = TimeSpan.FromHours(1);

    public static void MapImagesApi(this WebApplication app)
    {
        app.MapGet("/api/imaging/images", List);
        app.MapGet("/api/imaging/images/from", ReferenceComputers);
        app.MapPost("/api/imaging/images/folder", SaveFolder);
        app.MapPost("/api/imaging/images/capture", Capture);
        app.MapPost("/api/imaging/images/{id}", Edit);
        app.MapPost("/api/imaging/images/{id}/delete", Delete);
        app.MapCaptureApi();
    }

    private static IResult List(HttpContext context, Images images, BootMedia media)
    {
        if (!JobPermissions.CanSee(context))
        {
            return Access.NotAllowed();
        }

        return Results.Ok(new
        {
            folder = images.Folder,
            ready = media.Ready(ServerAddresses.InUse(context)) is not null,
            images = images.All().Select(image => new
            {
                id = image.Id,
                name = image.Name,
                about = image.About,
                os = image.Os,
                from = image.From,
                size = image.Size,
                software = image.Software,
                file = image.File,
                by = image.By,
                captured = image.Captured,
            }),
            captures = images.Captures().Select(capture =>
            {
                var (state, problem) = images.StateOf(capture);
                return new
                {
                    id = capture.Id,
                    name = capture.Name,
                    os = capture.Os,
                    from = capture.Computer,
                    software = capture.Software,
                    by = capture.By,
                    started = capture.Started,
                    heard = capture.Heard,
                    state,
                    percent = capture.Percent,
                    problem,
                };
            }),
        });
    }

    // online, no servers and not this one. Virtual machines first
    private static IResult ReferenceComputers(HttpContext context, Clients clients, Inventories inventories)
    {
        if (!Access.Can(context, Permissions.JobsManage))
        {
            return Access.NotAllowed();
        }

        var computers = clients.All()
            .Where(client => client.Approved is not null && clients.IsOnline(client))
            .Where(client => DeviceGroups.Sees(context, client) && Installs.Never(client) is null)
            .Select(client =>
            {
                var inventory = inventories.Get(client.Id);
                var model = new[] { inventory?.Manufacturer, inventory?.Model }.Where(text => !string.IsNullOrWhiteSpace(text));
                return new
                {
                    id = client.Id,
                    computer = client.Computer,
                    model = string.Join(' ', model),
                    isVirtual = IsVirtual(inventory),
                };
            })
            .OrderByDescending(computer => computer.isVirtual)
            .ThenBy(computer => computer.computer, StringComparer.OrdinalIgnoreCase);
        return Results.Ok(computers);
    }

    private static IResult SaveFolder(ImageFolderForm form, HttpContext context, Images images, Confirmations confirm, ActivityLog log)
    {
        if ((Access.RefuseUnless(context, Permissions.JobsManage) ?? confirm.Refuse(context)) is { } refused)
        {
            return refused;
        }
        if (images.SetFolder(form.Folder) is { } problem)
        {
            return Bad(problem);
        }

        log.Record(context, "clients", "image.folder", $"New images are saved in {images.Folder}");
        return Results.Ok();
    }

    private static IResult Capture(
        CaptureForm form,
        HttpContext context,
        Images images,
        BootMedia media,
        Inventories inventories,
        Tools tools,
        DeviceJobs jobs)
    {
        if (Access.RefuseUnless(context, Permissions.JobsManage) is { } notAllowed)
        {
            return notAllowed;
        }

        // Run scripts on that computer, and Confirm it's you
        var computer = tools.On(form.Client ?? "", context, Tool.Capture);
        if (computer.Refuse(change: true) is { } refused)
        {
            return refused;
        }

        if (Installs.Never(computer.Client) is not null)
        {
            return Bad($"{computer.Name} cannot be a reference computer. Capturing an image resets Windows on it, "
                + "so servers and the computer Rabbid Lab runs on are not allowed.");
        }

        var inventory = inventories.Get(computer.Client.Id);
        var isTyped = string.Equals(form.Confirm?.Trim(), computer.Name, StringComparison.OrdinalIgnoreCase);
        if (!IsVirtual(inventory) && !isTyped)
        {
            return Bad($"Type {computer.Name} to confirm.");
        }

        if (media.Ready(ServerAddresses.InUse(context)) is not { WimHash.Length: > 0 } made)
        {
            return Results.Conflict(new
            {
                error = "Capturing uses the boot image, which has not been made for this version yet. "
                    + "Download it once under Boot media, then capture.",
            });
        }

        var (capture, token, problem) = images.Begin(
            form.Name?.Trim() ?? "", computer.Client, SoftwareOf(inventory), ActivityLog.Who(context));
        if (capture is null)
        {
            return Bad(problem);
        }

        var image = new BootDownload(made.Servers, media.Ticket(), made.WimHash);
        var step = CaptureScript.Step(capture.Name, image, token!);
        var job = computer.StartJob(jobs, step, JobLife);
        images.SetJob(capture.Id, job.Id);
        computer.Log("image.capture", $"Started capturing the image {capture.Name} from {computer.Name}");
        computer.Note(step.Title, "Sysprep resets Windows on it.");
        return Results.Ok(new { id = capture.Id });
    }

    private static IResult Edit(string id, ImageForm form, HttpContext context, Images images, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.JobsManage) is { } refused)
        {
            return refused;
        }

        var name = form.Name?.Trim() ?? "";
        if (images.Edit(id, name, form.About) is { } problem)
        {
            return Bad(problem);
        }

        log.Record(context, "clients", "image.save", $"Changed the image {name}", target: name);
        return Results.Ok();
    }

    private static IResult Delete(
        string id,
        HttpContext context,
        Images images,
        SetupStore setups,
        Installs installs,
        Confirmations confirm,
        ActivityLog log)
    {
        if ((Access.RefuseUnless(context, Permissions.JobsManage) ?? confirm.Refuse(context)) is { } refused)
        {
            return refused;
        }
        if (setups.All().FirstOrDefault(setup => setup.Image == id) is { } user)
        {
            return Bad($"The setup {user.Name} installs this image. Select another image on its page first.");
        }
        if (installs.All().FirstOrDefault(install => Installs.Going(install) && install.Image == id) is { } going)
        {
            return Bad($"This image is being installed on {going.Computer}. Wait for it to finish.");
        }

        var (name, problem) = images.Delete(id);
        if (name is null)
        {
            return Bad(problem);
        }

        log.Record(context, "clients", "image.delete", $"Deleted the image {name}", target: name);
        return Results.Ok();
    }

    private static IResult Bad(string? problem) => Results.BadRequest(new { error = problem });

    private static bool IsVirtual(DeviceInventory? inventory) =>
        inventory is not null && VirtualModel().IsMatch($"{inventory.Manufacturer} {inventory.Model}");

    // what people would know by name, without what comes along with everything
    private static IEnumerable<string> SoftwareOf(DeviceInventory? inventory) =>
        (inventory?.Software ?? [])
            .Select(program => program.Name.Trim())
            .Where(name => name.Length > 0 && !Runtime().IsMatch(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MostSoftware);

    [GeneratedRegex("virtual|vmware|kvm|qemu|xen|proxmox|parallels", RegexOptions.IgnoreCase)]
    private static partial Regex VirtualModel();

    [GeneratedRegex(
        @"redistributable|runtime|webview|update health|microsoft edge|\.net|windows sdk|rabbid lab|language pack|maintenance service",
        RegexOptions.IgnoreCase)]
    private static partial Regex Runtime();
}

public sealed record ImageFolderForm(string? Folder);

/// <summary>Confirm is the computer's name, typed when it isn't a virtual machine</summary>
public sealed record CaptureForm(string? Client, string? Name, string? Confirm = null);

public sealed record ImageForm(string? Name, string? About);
