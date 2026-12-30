using Microsoft.AspNetCore.Connections;

namespace RabbidLab.Server;

/// <summary>what a reference computer sends from windows pe. No sign-in, its token says which capture it is</summary>
public static class CaptureApi
{
    private const string TokenHeader = "X-Capture";

    public static void MapCaptureApi(this WebApplication app)
    {
        app.MapGet($"{BootApi.Start}/image/{{ticket}}", DownloadBootImage);
        app.MapPost($"{BootApi.Start}/capture/begin", Begin);
        app.MapPost($"{BootApi.Start}/capture/say", Say);
        app.MapPost(ImagesApi.PiecePath, AddPiece);
        app.MapPost($"{BootApi.Start}/capture/done", Finish);
        app.MapPost($"{BootApi.Start}/capture/failed", Fail);
    }

    // the ticket is from the job that captures or reimages the computer
    private static IResult DownloadBootImage(string ticket, BootMedia media, Installs installs)
    {
        var isAdmitted = media.Admits(ticket) || installs.Admits(ticket);
        return isAdmitted && File.Exists(media.Wim)
            ? Results.File(media.Wim, "application/octet-stream", enableRangeProcessing: true)
            : Results.NotFound();
    }

    private static IResult Begin(CaptureSay form, Images images)
    {
        return images.ByToken(form.Token) is { } capture
            ? Results.Ok(new { name = capture.Name, at = Images.At(capture), piece = Images.Piece })
            : Results.NotFound();
    }

    private static IResult Say(CaptureSay form, Images images)
    {
        if (images.ByToken(form.Token) is not { } capture)
        {
            return Results.NotFound();
        }

        images.Say(capture.Id, form.State ?? "", form.Percent ?? 0);
        return Results.Ok();
    }

    private static async Task<IResult> AddPiece(long at, HttpContext context, Images images, ActivityLog log)
    {
        if (images.ByToken(context.Request.Headers[TokenHeader]) is not { } capture)
        {
            return Results.NotFound();
        }

        try
        {
            var isAdded = await images.Add(capture, at, context.Request.Body, context.RequestAborted);
            return Results.Json(
                new { at = Images.At(capture) },
                statusCode: isAdded ? StatusCodes.Status200OK : StatusCodes.Status409Conflict);
        }
        catch (Exception e) when (IsLostConnection(e))
        {
            // the computer sends it again, that's no reason to give up on the image
            return Results.StatusCode(StatusCodes.Status408RequestTimeout);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException && !context.RequestAborted.IsCancellationRequested)
        {
            var why = $"The image could not be saved in {Path.GetDirectoryName(capture.File)}: {e.Message}";
            LogFailure(context, images, log, capture, why);
            return Results.Json(
                new { error = "The server could not save the image." },
                statusCode: StatusCodes.Status507InsufficientStorage);
        }
    }

    // both of these are an IOException too, same as a full drive
    private static bool IsLostConnection(Exception e) => e is BadHttpRequestException or ConnectionResetException;

    private static async Task<IResult> Finish(CaptureSay form, HttpContext context, Images images, ActivityLog log)
    {
        if (images.ByToken(form.Token) is not { } capture)
        {
            return Results.NotFound();
        }

        if (await images.Finish(capture, form.Size ?? 0, form.Hash ?? "", context.RequestAborted) is { } problem)
        {
            LogFailure(context, images, log, capture, problem);
            return Results.Conflict(new { error = problem });
        }

        var what = $"Captured the image {capture.Name} from {capture.Computer}";
        log.Record(WhoFor(capture), ActivityLog.Address(context), "clients", "image.captured", what, "ok", target: capture.Computer);
        return Results.Ok();
    }

    private static IResult Fail(CaptureSay form, HttpContext context, Images images, ActivityLog log)
    {
        if (images.ByToken(form.Token) is not { } capture)
        {
            return Results.NotFound();
        }

        LogFailure(context, images, log, capture, PlainText.Line(form.Why, Images.MaxProblem) ?? "The capture stopped.");
        return Results.Ok();
    }

    private static void LogFailure(HttpContext context, Images images, ActivityLog log, ImageCapture capture, string why)
    {
        images.Fail(capture.Id, why);
        var title = $"Could not capture the image {capture.Name} from {capture.Computer}";
        log.Record(
            WhoFor(capture),
            ActivityLog.Address(context),
            "clients",
            "image.captured",
            title,
            "failed",
            why,
            target: capture.Computer);
    }

    private static string WhoFor(ImageCapture capture) => capture.By ?? "Imaging";
}

/// <summary>what the imaging tool says about a capture</summary>
public sealed record CaptureSay(
    string? Token,
    string? State = null,
    int? Percent = null,
    long? Size = null,
    string? Hash = null,
    string? Why = null);
