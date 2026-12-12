namespace RabbidLab.Updater;

/// <summary>A release offered to this server: version, installer size and SHA-256, and the release signature over all three (Release.cs). Url: where the source serves the installer.</summary>
public sealed record UpdateOffer(string Version, long Size, string Sha256, string Url, string? Signature);

/// <summary>Where releases come from: the newest one last offered, and the installer itself.</summary>
public interface IUpdateSource
{
    /// <summary>The newest release the source last offered, or null.</summary>
    UpdateOffer? Offer { get; }

    /// <summary>When the source was last asked, whatever it answered; null when it never has been.</summary>
    DateTime? CheckedAt { get; }

    /// <summary>Why the last check didn't get an answer, or null when it did.</summary>
    string? Problem { get; }

    /// <summary>Asks the source now which release is newest.</summary>
    Task Check(CancellationToken cancel);

    /// <summary>Opens an offered release's installer and streams its bytes to read. If the source won't serve it, throws HttpRequestException, InvalidDataException or InvalidOperationException with the reason, which the engine reports (to whoever chose Install now, and in the log).</summary>
    Task Fetch(UpdateOffer offer, Func<Stream, CancellationToken, Task> read, CancellationToken cancel);

    /// <summary>One byte range of the installer (from..to inclusive), for parallel download. False if the source only serves the whole file (it ignored the range); then Fetch is used.</summary>
    Task<bool> FetchPiece(UpdateOffer offer, long from, long to, Func<Stream, CancellationToken, Task> read, CancellationToken cancel) => Task.FromResult(false);
}
