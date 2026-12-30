using Microsoft.Win32.SafeHandles;

namespace RabbidLab.Updater;

/// <summary>a download in pieces; GitHub is slow on some connections and fast on others, a slow one holds up only its piece</summary>
internal sealed class PieceDownload(IUpdateSource source, UpdateOffer offer, UpdateOptions options, Action<long> progress)
{
    private const int PieceSize = 2 * 1024 * 1024;
    private const int Connections = 6;
    private const int Tries = 4;

    private sealed class Piece(long from, long length)
    {
        public long From { get; } = from;
        public long Length { get; } = length;

        /// <summary>two when a second connection races the first</summary>
        public int Running { get; set; }
        public DateTime StartedAt { get; set; }
        public DateTime NotBefore { get; set; }
        public int Failures { get; set; }
        public long Received { get; set; }
        public bool IsDone { get; set; }

        /// <summary>stops the slower connection once the piece is there</summary>
        public CancellationTokenSource Stop { get; set; } = new();
    }

    private readonly Lock gate = new();
    private readonly List<Piece> pieces = [];
    private bool hasOnlyWhole;
    private Exception? failure;

    /// <summary>false when the source only has the whole file</summary>
    public async Task<bool> Save(string path, CancellationToken cancel)
    {
        for (long from = 0; from < offer.Size; from += PieceSize)
        {
            pieces.Add(new Piece(from, Math.Min(PieceSize, offer.Size - from)));
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(options.DownloadLimit);
        using (var file = File.OpenHandle(path, FileMode.Create, FileAccess.Write, FileShare.None, FileOptions.Asynchronous, offer.Size))
        {
            var connections = Enumerable.Range(0, Math.Min(Connections, pieces.Count))
                .Select(_ => Task.Run(() => Work(file, limit.Token), CancellationToken.None));
            await Task.WhenAll(connections);
        }

        pieces.ForEach(piece => piece.Stop.Dispose());
        cancel.ThrowIfCancellationRequested();
        if (hasOnlyWhole)
        {
            return false;
        }

        if (failure is not null)
        {
            throw failure is HttpRequestException or InvalidDataException
                ? failure
                : new HttpRequestException($"the download failed: {failure.Message.TrimEnd('.')}", failure);
        }

        if (!pieces.All(piece => piece.IsDone))
        {
            throw new HttpRequestException($"the download did not finish within {options.DownloadLimit.TotalMinutes:0} minutes: {ReceivedAmount()}");
        }

        return true;
    }

    private string ReceivedAmount() => ReleaseDownload.Amount(pieces.Sum(piece => piece.Received), offer);

    // one connection, until there's nothing left to do
    private async Task Work(SafeFileHandle file, CancellationToken stop)
    {
        var buffer = new byte[81920];
        while (!stop.IsCancellationRequested && !IsOver())
        {
            var piece = Take(stop);
            if (piece is null)
            {
                await Task.Delay(200, stop).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                continue;
            }

            try
            {
                if (await Receive(piece, file, buffer))
                {
                    Finish(piece);
                }
                else
                {
                    lock (gate)
                    {
                        hasOnlyWhole = true;
                    }
                }
            }
            catch (Exception e)
            {
                Fail(piece, e, stop);
            }
        }
    }

    private bool IsOver()
    {
        lock (gate)
        {
            return hasOnlyWhole || failure is not null || pieces.All(piece => piece.IsDone);
        }
    }

    // one nobody works on, or else the slowest; null while the others are busy with the rest
    private Piece? Take(CancellationToken stop)
    {
        lock (gate)
        {
            var now = DateTime.UtcNow;
            var waiting = pieces.Where(piece => !piece.IsDone && piece.NotBefore <= now).ToList();
            var idle = waiting.Find(piece => piece.Running == 0);
            if (idle is not null)
            {
                idle.Stop.Dispose();
                idle.Stop = CancellationTokenSource.CreateLinkedTokenSource(stop);
                idle.StartedAt = now;
                idle.Running = 1;
                return idle;
            }

            var slowest = waiting.Where(piece => piece.Running == 1).MinBy(piece => piece.StartedAt);
            if (slowest is null || now - slowest.StartedAt < options.RaceAfter)
            {
                return null;
            }

            slowest.Running = 2;
            return slowest;
        }
    }

    private async Task<bool> Receive(Piece piece, SafeFileHandle file, byte[] buffer)
    {
        long received = 0;
        using var stalled = CancellationTokenSource.CreateLinkedTokenSource(piece.Stop.Token);

        async Task Read(Stream body, CancellationToken _)
        {
            while (true)
            {
                stalled.CancelAfter(options.StallAfter);
                var read = await body.ReadAsync(buffer, stalled.Token);
                if (read == 0)
                {
                    return;
                }

                if (received + read > piece.Length)
                {
                    throw new InvalidDataException(ReleaseDownload.TooLarge);
                }

                await RandomAccess.WriteAsync(file, buffer.AsMemory(0, read), piece.From + received, stalled.Token);
                received += read;
                Count(piece, received);
            }
        }

        try
        {
            if (!await source.FetchPiece(offer, piece.From, piece.From + piece.Length - 1, Read, stalled.Token))
            {
                return false;
            }
        }
        catch (OperationCanceledException) when (stalled.IsCancellationRequested && !piece.Stop.IsCancellationRequested)
        {
            throw new HttpRequestException($"the download stalled after {ReceivedAmount()}");
        }

        if (received != piece.Length)
        {
            throw new HttpRequestException($"a download segment ended after {received:N0} of {piece.Length:N0} bytes");
        }

        return true;
    }

    // the faster of two connections counts
    private void Count(Piece piece, long received)
    {
        lock (gate)
        {
            if (received > piece.Received)
            {
                piece.Received = received;
                progress(pieces.Sum(other => other.Received));
            }
        }
    }

    private void Finish(Piece piece)
    {
        lock (gate)
        {
            piece.Running--;
            piece.IsDone = true;
            piece.Stop.Cancel();
        }
    }

    private void Fail(Piece piece, Exception problem, CancellationToken stop)
    {
        lock (gate)
        {
            piece.Running--;

            // the other connection was faster, or the whole download is over
            if (piece.IsDone || hasOnlyWhole || stop.IsCancellationRequested)
            {
                return;
            }

            piece.Failures++;
            piece.NotBefore = DateTime.UtcNow + options.RetryPieceAfter * piece.Failures;
            if (piece.Failures == Tries)
            {
                failure ??= problem;
            }
        }
    }
}
