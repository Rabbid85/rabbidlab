using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Authentication;

namespace RabbidLab.Server;

public sealed partial class Links
{
    private const int ChecksAtOnce = 16;

    private static readonly int[] EveryChoices = [15, 30, 60, 300];
    private static readonly int[] DownChoices = [0, 15, 30, 60, 300];
    private static readonly TimeSpan CheckNowPause = TimeSpan.FromSeconds(5);

    private readonly Dictionary<string, LastCheck> checks = [];
    private Task round = Task.CompletedTask;
    private DateTime? lastRound;
    private int lastTook;

    // Since is when it stopped answering, null while it's up
    private sealed record LastCheck(string Url, int? Ms, int? Code, DateTime At, DateTime? Since, string? Why)
    {
        public bool IsUp => Since is null;
    }

    private sealed record Answer(Link Link, int? Ms, int? Code, string? Why);

    // all in seconds
    private sealed record CheckTimes(int Every, int DownAfter)
    {
        // one that didn't answer goes again sooner, until we know it's down
        public int Retry => Math.Min(Every, Math.Clamp(DownAfter / 3, 5, 30));

        public static CheckTimes Of(LinksFile saved) =>
            new(Math.Clamp(saved.CheckEvery, EveryChoices[0], EveryChoices[^1]), Math.Clamp(saved.DownAfter, 0, DownChoices[^1]));

        // it has to fail again after that long, one missed check is never red
        public bool IsDown(LastCheck last) => last.At - last.Since >= TimeSpan.FromSeconds(DownAfter);

        public DateTime NextFor(LastCheck last) => last.At.AddSeconds(last.IsUp || IsDown(last) ? Every : Retry);
    }

    public (int Every, int DownAfter) Checks()
    {
        lock (file.Gate)
        {
            var times = CheckTimes.Of(file.Read());
            return (times.Every, times.DownAfter);
        }
    }

    /// <summary>in seconds, null leaves that one alone</summary>
    public string? SetChecks(int? every, int? downAfter)
    {
        var isEveryListed = every is null || EveryChoices.Contains(every.Value);
        var isDownListed = downAfter is null || DownChoices.Contains(downAfter.Value);
        if (!isEveryListed || !isDownListed || every is null && downAfter is null)
        {
            return "Select one of the listed times.";
        }

        lock (file.Gate)
        {
            var saved = file.Read();
            var times = CheckTimes.Of(saved);
            saved.CheckEvery = every ?? times.Every;
            saved.DownAfter = downAfter ?? times.DownAfter;
            Store(saved);
            return null;
        }
    }

    /// <summary>checks the links that are due first. isWatched says if a sensor already does it</summary>
    public async Task<LinkStates> States(CancellationToken stop, Func<string, bool>? isWatched = null)
    {
        _ = Describing();
        await StartRound(isWatched, checkAll: false).WaitAsync(stop);

        lock (file.Gate)
        {
            return StatesNow(isWatched);
        }
    }

    /// <summary>checks all of them, unless that was just done</summary>
    public async Task<LinkStates> CheckNow(CancellationToken stop, Func<string, bool>? isWatched = null)
    {
        await StartRound(isWatched, checkAll: true).WaitAsync(stop);
        return await States(stop, isWatched);
    }

    // everyone who asks waits for the same round
    private Task StartRound(Func<string, bool>? isWatched, bool checkAll)
    {
        lock (file.Gate)
        {
            RemoveExpired();
            if (!round.IsCompleted)
            {
                return round;
            }

            var saved = file.Read();
            var times = CheckTimes.Of(saved);
            var isTooSoon = checkAll && Now - lastRound < CheckNowPause;
            var due = saved.Links.Where(link => IsChecked(saved, link, isWatched) && (checkAll || IsDue(link, times))).ToList();

            round = due.Count == 0 || isTooSoon ? Task.CompletedTask : Task.Run(() => Check(due));
            return round;
        }
    }

    private static bool IsChecked(LinksFile saved, Link link, Func<string, bool>? isWatched)
    {
        if (link.Test is not null || !IsWeb(link.Url))
        {
            return false;
        }

        var hasSensor = link.Sensor is not null && isWatched?.Invoke(link.Sensor) == true;
        var isHidden = link.Owner is not null && saved.Hidden.GetValueOrDefault(link.Owner)?.Contains(link.Id) == true;
        return !hasSensor && !isHidden;
    }

    private bool IsDue(Link link, CheckTimes times) => LastCheckOf(link) is not { } last || Now >= times.NextFor(last);

    // null when the address has changed since
    private LastCheck? LastCheckOf(Link link) => checks.TryGetValue(link.Id, out var last) && last.Url == link.Url ? last : null;

    private async Task Check(List<Link> links)
    {
        var timer = Stopwatch.StartNew();
        using var room = new SemaphoreSlim(ChecksAtOnce);
        var answers = await Task.WhenAll(links.Select(link => Check(link, room)));

        lock (file.Gate)
        {
            var saved = file.Read();
            var times = CheckTimes.Of(saved);
            foreach (var answer in answers)
            {
                checks[answer.Link.Id] = new LastCheck(answer.Link.Url, answer.Ms, answer.Code, Now, DownSince(answer, times), answer.Why);
            }

            lastRound = Now;
            lastTook = (int) timer.ElapsedMilliseconds;

            var ids = saved.Links.Select(link => link.Id).ToHashSet();
            foreach (var id in checks.Keys.Where(id => !ids.Contains(id)).ToList())
            {
                checks.Remove(id);
            }
        }
    }

    private static async Task<Answer> Check(Link link, SemaphoreSlim room)
    {
        await room.WaitAsync();
        var timer = Stopwatch.StartNew();
        try
        {
            using var timeout = new CancellationTokenSource(SiteHttp.Timeout);
            using var response = await SiteHttp.Any.GetAsync(link.Url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);

            // any answer counts, a sign-in page or an error is up too
            return new Answer(link, (int) timer.ElapsedMilliseconds, (int) response.StatusCode, null);
        }
        catch (Exception e) when (SiteHttp.IsNoAnswer(e))
        {
            return new Answer(link, null, null, Why(e));
        }
        finally
        {
            room.Release();
        }
    }

    private DateTime? DownSince(Answer answer, CheckTimes times)
    {
        if (answer.Why is null)
        {
            return null;
        }

        // nobody had the page open for a while, so who knows what it did in between
        var last = LastCheckOf(answer.Link);
        var isStillFailing = last?.Since is not null && Now - last.At <= TimeSpan.FromSeconds(times.Every + 60);
        return isStillFailing ? last!.Since : Now;
    }

    private static string Why(Exception e)
    {
        for (var inner = e; inner is not null; inner = inner.InnerException)
        {
            switch (inner)
            {
                case SocketException { SocketErrorCode: SocketError.ConnectionRefused }:
                    return "connection refused";
                case SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData }:
                    return "host name not found in DNS";
                case SocketException { SocketErrorCode: SocketError.HostUnreachable or SocketError.NetworkUnreachable }:
                    return "host unreachable from this server";
                case AuthenticationException:
                    return "TLS handshake failed";
                case TimeoutException:
                    return $"connection timed out after {SiteHttp.ConnectTimeout.TotalSeconds:0} seconds";
            }
        }
        return e is OperationCanceledException ? $"no response within {SiteHttp.Timeout.TotalSeconds:0} seconds" : "connection failed";
    }

    private LinkStates StatesNow(Func<string, bool>? isWatched)
    {
        var saved = file.Read();
        var times = CheckTimes.Of(saved);
        var states = new Dictionary<string, LinkState>();
        foreach (var link in saved.Links)
        {
            if (link.Test is not null)
            {
                states[link.Id] = TestState(link);
            }
            else if (LastCheckOf(link) is { } last)
            {
                states[link.Id] = new LinkState(last.IsUp, times.IsDown(last), last.Ms, last.Code, last.Since, last.At, last.Why);
            }
        }

        var hasUnsure = states.Values.Any(state => !state.Up && !state.Down);
        var next = hasUnsure ? times.Retry : Math.Min(times.Every, 60);
        var due = saved.Links
            .Where(link => IsChecked(saved, link, isWatched))
            .Select(LastCheckOf)
            .Min(last => last is null ? (DateTime?) null : times.NextFor(last));
        return new LinkStates(states, next, revision, lastRound, lastTook, due);
    }

    private LinkState TestState(Link link) => link.Test == "down"
        ? new LinkState(false, true, null, null, link.Added, Now)
        : new LinkState(true, false, 12, 200, null, Now);
}
