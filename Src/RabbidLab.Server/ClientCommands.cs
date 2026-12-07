using System.Security.Cryptography;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>Server-to-client orders (only the account changes in AccountOrder). Each client long-polls /api/clients/next; an order goes down it at once and the result comes back on /api/clients/done. Orders are memory-only, passwords included, and dropped once answered or abandoned.</summary>
public sealed class ClientCommands(Panic? panic = null)
{
    /// <summary>How long a client's request is held open when there's nothing for it.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(50);

    /// <summary>How long the page waits for a client to answer.</summary>
    public static readonly TimeSpan Answer = TimeSpan.FromSeconds(40);

    public const string PlainHttp = "The client on this computer connects over plain HTTP, so passwords are not sent to it. Reconnect the client using the server's https:// address and try again.";

    private readonly Lock gate = new();
    private readonly Dictionary<string, Lane> lanes = [];
    private readonly Dictionary<string, Job> taken = [];

    private sealed class Lane
    {
        public List<Job> Jobs { get; } = [];
        public TaskCompletionSource? Bell { get; set; }
        public DateTime Asked { get; set; }
        public int Open { get; set; }

        /// <summary>The client was removed: its open requests end and it gets no more orders.</summary>
        public bool Gone { get; set; }
    }

    private sealed record Job(string Client, AccountOrder Order, TaskCompletionSource<AccountAnswer> Done);

    /// <summary>Whether the client is listening: it has a request open now, or had one a moment ago.</summary>
    public bool Listening(string client)
    {
        lock (gate)
        {
            return lanes.TryGetValue(client, out var lane) && (lane.Open > 0 || DateTime.UtcNow - lane.Asked < TimeSpan.FromSeconds(75));
        }
    }

    /// <summary>The client's answer, or null when it didn't answer in time.</summary>
    public async Task<AccountAnswer?> Send(string client, AccountOrder order, CancellationToken stop)
    {
        order.Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        // Panic mode: nothing is sent to any computer.
        if (panic?.On == true)
        {
            return AccountAnswer.Failed(order.Id, Panic.Held);
        }
        var job = new Job(client, order, new TaskCompletionSource<AccountAnswer>(TaskCreationOptions.RunContinuationsAsynchronously));
        Lane lane;
        lock (gate)
        {
            lane = LaneOf(client);
            lane.Jobs.Add(job);
            lane.Bell?.TrySetResult();
        }
        try
        {
            return await job.Done.Task.WaitAsync(Answer, stop);
        }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException)
        {
            return null;
        }
        finally
        {
            lock (gate)
            {
                lane.Jobs.Remove(job);
                taken.Remove(order.Id);
            }
        }
    }

    /// <summary>Wakes the client's open request, so it looks again at what's waiting for it (a job, say).</summary>
    public void Ring(string client)
    {
        lock (gate)
        {
            if (lanes.TryGetValue(client, out var lane))
            {
                lane.Bell?.TrySetResult();
            }
        }
    }

    /// <summary>Next order for the client, or null if none within Hold or the client has gone. With jobs: a client that has some waiting is told to fetch them (AccountOrder.Jobs); nobody waits on that.</summary>
    public async Task<AccountOrder?> Next(string client, CancellationToken stop, Func<bool>? jobs = null, bool secure = true)
    {
        var until = DateTime.UtcNow + Hold;
        Lane lane;
        lock (gate)
        {
            lane = LaneOf(client);
        }
        while (true)
        {
            Task bell;
            lock (gate)
            {
                lane.Asked = DateTime.UtcNow;
                // An order is only handed to a request that is still there to carry it.
                if (lane.Gone || stop.IsCancellationRequested)
                {
                    return null;
                }
                // Panic mode: an order still waiting fails here, and the client is handed nothing.
                var held = panic?.On == true;
                // A password never goes down a plain HTTP request: the order fails here and the page says why.
                foreach (var open in lane.Jobs.Where(j => held || (!secure && !string.IsNullOrEmpty(j.Order.NewPassword))).ToList())
                {
                    lane.Jobs.Remove(open);
                    open.Done.TrySetResult(AccountAnswer.Failed(open.Order.Id, held ? Panic.Held : PlainHttp));
                }
                var job = lane.Jobs.FirstOrDefault();
                if (job is not null)
                {
                    lane.Jobs.Remove(job);
                    taken[job.Order.Id!] = job;
                    return job.Order;
                }
                if (!held && jobs?.Invoke() == true)
                {
                    return new AccountOrder { Id = AccountOrder.Jobs, Action = AccountOrder.Jobs };
                }
                lane.Bell = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                bell = lane.Bell.Task;
                lane.Open++;
            }
            try
            {
                var left = until - DateTime.UtcNow;
                if (left <= TimeSpan.Zero)
                {
                    return null;
                }
                await bell.WaitAsync(left, stop);
            }
            catch (Exception e) when (e is TimeoutException or OperationCanceledException)
            {
                return null;
            }
            finally
            {
                lock (gate)
                {
                    lane.Open--;
                    lane.Asked = DateTime.UtcNow;
                }
            }
        }
    }

    /// <summary>A client's answer to an order it was given. False when it isn't one of its orders, or nobody waits any more.</summary>
    public bool Done(string client, AccountAnswer answer)
    {
        lock (gate)
        {
            if (answer.Id is null || !taken.TryGetValue(answer.Id, out var job) || job.Client != client)
            {
                return false;
            }
            taken.Remove(answer.Id);
            return job.Done.TrySetResult(answer);
        }
    }

    /// <summary>A client was removed: nothing is kept for it, and its open request ends.</summary>
    public void Forget(string client)
    {
        lock (gate)
        {
            if (lanes.Remove(client, out var lane))
            {
                lane.Gone = true;
                lane.Bell?.TrySetResult();
            }
        }
    }

    private Lane LaneOf(string client)
    {
        if (!lanes.TryGetValue(client, out var lane))
        {
            lanes[client] = lane = new Lane();
        }
        return lane;
    }
}
