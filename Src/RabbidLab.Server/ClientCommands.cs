using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>orders for clients. Each client keeps a request open that an order goes down right away, nothing is ever saved</summary>
public sealed class ClientCommands
{
    /// <summary>how long a client's request stays open with nothing to do</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(50);

    /// <summary>how long the page waits for a client</summary>
    public static readonly TimeSpan Answer = TimeSpan.FromSeconds(40);

    public const string PlainHttp = "The client on this computer connects over plain HTTP, so passwords are not sent to it. Reconnect the client using the server's https:// address and try again.";

    // a bit longer than Hold, a client asks again as soon as its request ends
    private static readonly TimeSpan StillListening = TimeSpan.FromSeconds(75);

    private readonly Lock gate = new();
    private readonly Dictionary<string, Lane> lanes = [];
    private readonly Dictionary<string, Waiting> taken = [];

    private sealed class Lane
    {
        public List<Waiting> Orders { get; } = [];
        public TaskCompletionSource? Bell { get; set; }
        public DateTime Asked { get; set; }
        /// <summary>requests of this client that are open right now</summary>
        public int Open { get; set; }

        /// <summary>the client was removed</summary>
        public bool Gone { get; set; }
    }

    private sealed record Waiting(string Client, AccountOrder Order, TaskCompletionSource<AccountAnswer> Done);

    public bool Listening(string client)
    {
        lock (gate)
        {
            return lanes.TryGetValue(client, out var lane) && (lane.Open > 0 || DateTime.UtcNow - lane.Asked < StillListening);
        }
    }

    /// <summary>null when the client didn't answer in time</summary>
    public async Task<AccountAnswer?> Send(string client, AccountOrder order, CancellationToken stop)
    {
        order.Id = Ids.New();
        var answer = new TaskCompletionSource<AccountAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = new Waiting(client, order, answer);
        Lane lane;
        lock (gate)
        {
            lane = LaneOf(client);
            lane.Orders.Add(waiting);
            lane.Bell?.TrySetResult();
        }

        try
        {
            return await answer.Task.WaitAsync(Answer, stop);
        }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException)
        {
            return null;
        }
        finally
        {
            lock (gate)
            {
                lane.Orders.Remove(waiting);
                taken.Remove(order.Id);
            }
        }
    }

    /// <summary>makes the client look again, a job is waiting for it</summary>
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

    /// <summary>the next order, null when none came or the client is gone. jobs says whether it should come and fetch some</summary>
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

                // a request nobody is behind anymore would lose the order
                if (lane.Gone || stop.IsCancellationRequested)
                {
                    return null;
                }

                if (Take(lane, secure) is { } order)
                {
                    return order;
                }

                if (jobs?.Invoke() == true)
                {
                    return new AccountOrder { Id = AccountOrder.Jobs, Action = AccountOrder.Jobs };
                }

                lane.Bell = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                bell = lane.Bell.Task;
                lane.Open++;
            }

            if (!await Rings(lane, bell, until, stop))
            {
                return null;
            }
        }
    }

    /// <summary>false when it wasn't this client's order, or nobody waits for it anymore</summary>
    public bool Done(string client, AccountAnswer answer)
    {
        lock (gate)
        {
            if (answer.Id is null || !taken.TryGetValue(answer.Id, out var waiting) || waiting.Client != client)
            {
                return false;
            }

            taken.Remove(answer.Id);
            return waiting.Done.TrySetResult(answer);
        }
    }

    /// <summary>the client was removed, its open request ends</summary>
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

    // a password never goes down plain HTTP, that order fails here and the page says why
    private AccountOrder? Take(Lane lane, bool isSecure)
    {
        if (!isSecure)
        {
            foreach (var refused in lane.Orders.Where(waiting => !string.IsNullOrEmpty(waiting.Order.NewPassword)).ToList())
            {
                lane.Orders.Remove(refused);
                refused.Done.TrySetResult(AccountAnswer.Failed(refused.Order.Id, PlainHttp));
            }
        }

        if (lane.Orders.FirstOrDefault() is not { } next)
        {
            return null;
        }

        lane.Orders.Remove(next);
        taken[next.Order.Id!] = next;
        return next.Order;
    }

    private async Task<bool> Rings(Lane lane, Task bell, DateTime until, CancellationToken stop)
    {
        try
        {
            var left = until - DateTime.UtcNow;
            if (left <= TimeSpan.Zero)
            {
                return false;
            }

            await bell.WaitAsync(left, stop);
            return true;
        }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException)
        {
            return false;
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

    private Lane LaneOf(string client)
    {
        if (!lanes.TryGetValue(client, out var lane))
        {
            lane = new Lane();
            lanes[client] = lane;
        }

        return lane;
    }
}
