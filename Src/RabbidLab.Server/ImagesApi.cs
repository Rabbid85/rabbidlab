using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>Imaging's images: the list, capturing one from a reference computer, and what that computer sends from Windows PE under /api/imaging/start/capture with its token. Everything takes Manage jobs; capturing also takes Run scripts on the computer.</summary>
public static partial class ImagesApi
{
    /// <summary>A piece of an image: the one open request that is larger than a form.</summary>
    public const string PiecePath = $"{BootApi.Start}/capture/piece";
    private const string TokenHeader = "X-Capture";

    public static void MapImagesApi(this WebApplication app)
    {
        app.MapGet("/api/imaging/images", (HttpContext context, Images images, DeviceJobs jobs, BootMedia media, TimeProvider clock) =>
        {
            if (!BootApi.Sees(context))
            {
                return Access.NotAllowed();
            }
            return Results.Ok(new
            {
                folder = images.Folder, ready = media.Ready(BootApi.Address(context)) is not null,
                images = images.All().Select(i => new { id = i.Id, name = i.Name, about = i.About, os = i.Os, from = i.From, size = i.Size, software = i.Software, file = i.File, by = i.By, captured = i.Captured }),
                captures = images.Captures().Select(c =>
                {
                    var (state, problem) = StateOf(c, jobs, clock.GetUtcNow().UtcDateTime);
                    return new { id = c.Id, name = c.Name, os = c.Os, from = c.Computer, software = c.Software, by = c.By, started = c.Started, heard = c.Heard, state, percent = c.Percent, problem };
                }),
            });
        });

        // The computers an image can be captured from: online, with the client, not a server and not this one. Virtual machines first.
        app.MapGet("/api/imaging/images/from", (HttpContext context, Clients clients, Inventories inventories) => !Access.Can(context, Permissions.JobsManage) ? Access.NotAllowed()
            : Results.Ok(clients.All().Where(c => c.Approved is not null && clients.IsOnline(c) && DeviceGroups.Sees(context, c) && Installs.Never(c) is null).Select(c =>
            {
                var i = inventories.Get(c.Id);
                return new { id = c.Id, computer = c.Computer, model = string.Join(' ', new[] { i?.Manufacturer, i?.Model }.Where(x => !string.IsNullOrWhiteSpace(x))), isVirtual = Virtual(i) };
            }).OrderByDescending(c => c.isVirtual).ThenBy(c => c.computer, StringComparer.OrdinalIgnoreCase)));

        app.MapPost("/api/imaging/images/folder", (ImageFolderForm form, HttpContext context, Images images, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.JobsManage) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (images.SetFolder(form.Folder) is { } problem)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "clients", "image.folder", $"New images are saved in {images.Folder}");
            return Results.Ok();
        });

        app.MapPost("/api/imaging/images/capture", (CaptureForm form, HttpContext context, Images images, BootMedia media, Clients clients, Inventories inventories, ClientCommands commands, DeviceJobs jobs,
            ActivityLog log, DeviceActivity activity) =>
        {
            if (Access.RefuseUnless(context, Permissions.JobsManage) is { } notAllowed)
            {
                return notAllowed;
            }
            var (c, refused) = ToolsApi.Check(context, form.Client ?? "", Permissions.ScriptsRun, true, clients, commands, ToolsApi.MoreFrom);
            if (refused is not null)
            {
                return refused;
            }
            if (Installs.Never(c!) is not null)
            {
                return Results.BadRequest(new { error = $"{c!.Computer} cannot be a reference computer. Capturing an image resets Windows on it, so servers and the computer Rabbid Lab runs on are not allowed." });
            }
            var inventory = inventories.Get(c!.Id);
            if (!Virtual(inventory) && !string.Equals(form.Confirm?.Trim(), c.Computer, StringComparison.OrdinalIgnoreCase))
            {
                return Results.BadRequest(new { error = $"Type {c.Computer} to confirm." });
            }
            if (media.Ready(BootApi.Address(context)) is not { WimHash.Length: > 0 } made)
            {
                return Results.Conflict(new { error = "Capturing uses the boot image, which has not been made for this version yet. Download it once under Boot media, then capture." });
            }
            var (capture, token, problem) = images.Begin(form.Name?.Trim() ?? "", c, SoftwareOf(inventory), ActivityLog.Who(context));
            if (capture is null)
            {
                return Results.BadRequest(new { error = problem });
            }
            var step = Images.Step(capture.Name, made.Servers, media.Ticket(), made.WimHash, token!);
            var job = jobs.Add(ActivityLog.Who(context), DeviceJobs.Script, step.Title, [step], [c], TimeSpan.FromHours(1));
            images.SetJob(capture.Id, job.Id);
            log.Record(context, "clients", "image.capture", $"Started capturing the image {capture.Name} from {c.Computer}");
            activity.Note(c.Id, DeviceActivity.Task, step.Title, "Sysprep resets Windows on it.", ToolsApi.By(context));
            return Results.Ok(new { id = capture.Id });
        });

        app.MapPost("/api/imaging/images/{id}", (string id, ImageForm form, HttpContext context, Images images, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.JobsManage) is { } refused)
            {
                return refused;
            }
            var name = form.Name?.Trim() ?? "";
            if (images.Edit(id, name, form.About) is { } problem)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "clients", "image.save", $"Changed the image {name}");
            return Results.Ok();
        });

        app.MapPost("/api/imaging/images/{id}/delete", (string id, HttpContext context, Images images, SetupStore setups, Installs installs, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.JobsManage) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (setups.All().FirstOrDefault(s => s.Image == id) is { } user)
            {
                return Results.BadRequest(new { error = $"The setup {user.Name} installs this image. Select another image on its page first." });
            }
            if (installs.All().FirstOrDefault(i => Installs.Going(i) && i.Image == id) is { } going)
            {
                return Results.BadRequest(new { error = $"This image is being installed on {going.Computer}. Wait for it to finish." });
            }
            var (name, problem) = images.Delete(id);
            if (name is null)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "clients", "image.delete", $"Deleted the image {name}");
            return Results.Ok();
        });

        // The boot image for a reference computer or one that is reimaged, with its job's ticket.
        app.MapGet($"{BootApi.Start}/image/{{ticket}}", (string ticket, BootMedia media, Installs installs) =>
            (media.Admits(ticket) || installs.Admits(ticket)) && File.Exists(media.Wim) ? Results.File(media.Wim, "application/octet-stream", enableRangeProcessing: true) : Results.NotFound());

        // The reference computer in Windows PE: which image it is and how much of it is here, how it goes, each piece, and the end.
        app.MapPost($"{BootApi.Start}/capture/begin", (CaptureSay form, Images images) => images.ByToken(form.Token) is { } c ? Results.Ok(new { name = c.Name, at = Images.At(c), piece = Images.Piece }) : Results.NotFound());
        app.MapPost($"{BootApi.Start}/capture/say", (CaptureSay form, Images images) =>
        {
            if (images.ByToken(form.Token) is not { } c)
            {
                return Results.NotFound();
            }
            images.Say(c.Id, form.State ?? "", form.Percent ?? 0);
            return Results.Ok();
        });
        app.MapPost(PiecePath, async (long at, HttpContext context, Images images, ActivityLog log) =>
        {
            if (images.ByToken(context.Request.Headers[TokenHeader]) is not { } c)
            {
                return Results.NotFound();
            }
            try
            {
                var added = await images.Add(c, at, context.Request.Body, context.RequestAborted);
                return Results.Json(new { at = Images.At(c) }, statusCode: added ? StatusCodes.Status200OK : StatusCodes.Status409Conflict);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && !context.RequestAborted.IsCancellationRequested)
            {
                Failed(context, images, log, c, $"The image could not be saved in {Path.GetDirectoryName(c.File)}: {e.Message}");
                return Results.Json(new { error = "The server could not save the image." }, statusCode: StatusCodes.Status507InsufficientStorage);
            }
        });
        app.MapPost($"{BootApi.Start}/capture/done", async (CaptureSay form, HttpContext context, Images images, ActivityLog log) =>
        {
            if (images.ByToken(form.Token) is not { } c)
            {
                return Results.NotFound();
            }
            if (await images.Finish(c, form.Size ?? 0, form.Hash ?? "", context.RequestAborted) is { } problem)
            {
                Failed(context, images, log, c, problem);
                return Results.Conflict(new { error = problem });
            }
            log.Record(c.By ?? "Imaging", ActivityLog.Address(context), "clients", "image.captured", $"Captured the image {c.Name} from {c.Computer}", "ok");
            return Results.Ok();
        });
        app.MapPost($"{BootApi.Start}/capture/failed", (CaptureSay form, HttpContext context, Images images, ActivityLog log) =>
        {
            if (images.ByToken(form.Token) is not { } c)
            {
                return Results.NotFound();
            }
            Failed(context, images, log, c, string.IsNullOrWhiteSpace(form.Why) ? "The capture stopped." : new string([.. form.Why.Where(x => !char.IsControl(x))]).Trim());
            return Results.Ok();
        });
    }

    private static void Failed(HttpContext context, Images images, ActivityLog log, ImageCapture c, string why)
    {
        images.Fail(c.Id, why);
        log.Record(c.By ?? "Imaging", ActivityLog.Address(context), "clients", "image.captured", $"Could not capture the image {c.Name} from {c.Computer}", "failed", why);
    }

    // How a capture goes. Before Windows PE says anything, its job tells: one that failed is the end of it.
    private static (string State, string? Problem) StateOf(ImageCapture c, DeviceJobs jobs, DateTime now)
    {
        if (c.State == Images.Failed)
        {
            return (c.State, c.Problem);
        }
        if (c.State == Images.Preparing && c.Job is { } job)
        {
            var on = jobs.Read(all => all.FirstOrDefault(j => j.Id == job)?.Targets.FirstOrDefault() is { } t ? (t.State, t.Problem, t.Client) : default);
            if (on.State is DeviceJobs.Failed or DeviceJobs.Refused or DeviceJobs.NoAnswer or DeviceJobs.Cancelled or DeviceJobs.Expired)
            {
                var said = jobs.Output(job, on.Client)?.FirstOrDefault()?.Trim().Split('\n').LastOrDefault()?.Trim();
                return (Images.Failed, string.IsNullOrEmpty(said) ? on.Problem ?? "Sysprep could not be run on the computer." : said);
            }
        }
        return now - c.Heard > (c.State == Images.Preparing ? TimeSpan.FromHours(3) : TimeSpan.FromMinutes(30)) ? (Images.Failed, "The computer stopped responding.") : (c.State, null);
    }

    private static bool Virtual(DeviceInventory? i) => i is not null && VirtualModel().IsMatch($"{i.Manufacturer} {i.Model}");

    // The programs people know, without the runtimes and updaters that come with everything.
    private static IEnumerable<string> SoftwareOf(DeviceInventory? i) => (i?.Software ?? []).Select(p => p.Name.Trim()).Where(n => n.Length > 0 && !Runtime().IsMatch(n)).Distinct(StringComparer.OrdinalIgnoreCase).Take(60);

    [GeneratedRegex("virtual|vmware|kvm|qemu|xen|proxmox|parallels", RegexOptions.IgnoreCase)]
    private static partial Regex VirtualModel();

    [GeneratedRegex(@"redistributable|runtime|webview|update health|microsoft edge|\.net|windows sdk|rabbid lab|language pack|maintenance service", RegexOptions.IgnoreCase)]
    private static partial Regex Runtime();
}

public sealed record ImageFolderForm(string? Folder);

/// <summary>An image to capture: from which computer, its name, and that computer's name typed when it is not a virtual machine.</summary>
public sealed record CaptureForm(string? Client, string? Name, string? Confirm = null);

public sealed record ImageForm(string? Name, string? About);

/// <summary>What the imaging tool says about a capture, always with its token.</summary>
public sealed record CaptureSay(string? Token, string? State = null, int? Percent = null, long? Size = null, string? Hash = null, string? Why = null);
