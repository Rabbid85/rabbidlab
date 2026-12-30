using System.Security.Cryptography;

namespace RabbidLab.Updater;

/// <summary>gets a release's installer and checks it against the size and hash that were signed</summary>
internal sealed class ReleaseDownload(IUpdateSource source, UpdateOffer offer, UpdateOptions options, Action<long> progress)
{
    public const string TooLarge = "the download is larger than the release signed with Rabbid Lab's release key";

    /// <summary>how much of a release has arrived, for messages</summary>
    public static string Amount(long received, UpdateOffer offer) =>
        $"{received / 1048576.0:0.0} MB of {offer.Size / 1048576.0:0.0}";

    /// <summary>the installer, held open so nobody can change it before it runs; an earlier download is used again</summary>
    public async Task<FileStream> Save(string path, CancellationToken cancel)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path) && await OpenChecked(path, cancel) is { } earlier)
        {
            progress(offer.Size);
            return earlier;
        }

        var part = path + ".part";
        var pieces = new PieceDownload(source, offer, options, progress);
        if (!await pieces.Save(part, cancel))
        {
            await source.Fetch(offer, (body, stop) => SaveWhole(body, part, stop), cancel);
        }

        if (!await IsRelease(part, cancel))
        {
            File.Delete(part);
            throw new InvalidDataException("the downloaded file does not match the release signed with Rabbid Lab's release key");
        }

        File.Move(part, path, overwrite: true);
        return await OpenChecked(path, cancel)
            ?? throw new InvalidDataException("the downloaded file changed after it was checked against the release signed with Rabbid Lab's release key");
    }

    // nobody can write to it while it's open; null when it's another file
    private async Task<FileStream?> OpenChecked(string path, CancellationToken cancel)
    {
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var isRelease = false;
        try
        {
            isRelease = await IsRelease(file, cancel);
            return isRelease ? file : null;
        }
        finally
        {
            if (!isRelease)
            {
                await file.DisposeAsync();
            }
        }
    }

    private async Task<bool> IsRelease(string path, CancellationToken cancel)
    {
        await using var file = File.OpenRead(path);
        return await IsRelease(file, cancel);
    }

    private async Task<bool> IsRelease(FileStream file, CancellationToken cancel)
    {
        if (file.Length != offer.Size)
        {
            return false;
        }

        var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, cancel));
        return string.Equals(hash, offer.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    private async Task SaveWhole(Stream body, string path, CancellationToken cancel)
    {
        await using var file = File.Create(path);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(options.DownloadLimit);
        using var stalled = CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
        var buffer = new byte[81920];
        long received = 0;
        try
        {
            while (true)
            {
                stalled.CancelAfter(options.StallAfter);
                var read = await body.ReadAsync(buffer, stalled.Token);
                if (read == 0)
                {
                    return;
                }

                received += read;
                if (received > offer.Size)
                {
                    throw new InvalidDataException(TooLarge);
                }

                await file.WriteAsync(buffer.AsMemory(0, read), stalled.Token);
                progress(received);
            }
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new HttpRequestException($"the download stalled after {Amount(received, offer)}");
        }
    }
}
