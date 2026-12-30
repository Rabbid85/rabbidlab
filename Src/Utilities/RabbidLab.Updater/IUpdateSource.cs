namespace RabbidLab.Updater;

/// <summary>a release that could be installed; the signature covers its version, size and hash</summary>
public sealed record UpdateOffer(string Version, long Size, string Sha256, string Url, string? Signature);

/// <summary>where releases come from</summary>
public interface IUpdateSource
{
    /// <summary>the newest release at the last check, or null</summary>
    UpdateOffer? Offer { get; }

    /// <summary>null when it was never asked</summary>
    DateTime? CheckedAt { get; }

    /// <summary>why the last check got no answer, null when it did</summary>
    string? Problem { get; }

    Task Check(CancellationToken cancel);

    /// <summary>the whole installer; throws with a reason people can read</summary>
    Task Fetch(UpdateOffer offer, Func<Stream, CancellationToken, Task> read, CancellationToken cancel);

    /// <summary>the bytes from and to, both included; false when the source only has the whole file</summary>
    Task<bool> FetchPiece(UpdateOffer offer, long from, long to, Func<Stream, CancellationToken, Task> read, CancellationToken cancel) =>
        Task.FromResult(false);
}
