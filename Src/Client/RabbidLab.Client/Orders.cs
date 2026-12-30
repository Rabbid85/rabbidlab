using System;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>
/// what somebody does to this computer from the console right now: the live tools, Windows accounts, a network block.
/// One request stays open, and the server answers it when there's something to do
/// </summary>
internal static class Orders
{
    private const int MostTries = 3;
    private static readonly TimeSpan Quick = TimeSpan.FromSeconds(5);

    private static readonly Handler[] Handlers =
    {
        new(SeatChecks.Is, SeatChecks.Do),
        new(Wmi.Is, Wmi.Do),
        new(Wake.Is, Wake.Do),
        new(NetBlock.Is, NetBlock.Do),
        new(Tools.Is, Tools.Do),
        new(Events.Is, Events.Do),
        new(Files.Is, Files.Do),
        new(Hives.Is, Hives.Do),
        new(Drives.Is, Drives.Do),
        new(Screenshot.Is, Screenshot.Do),
    };

    private sealed class Handler
    {
        public Handler(Func<AccountOrder, bool> isFor, Func<AccountOrder, AccountAnswer> run)
        {
            IsFor = isFor;
            Run = run;
        }

        public Func<AccountOrder, bool> IsFor { get; }
        public Func<AccountOrder, AccountAnswer> Run { get; }
    }

    public static async Task Listen(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            var pause = await Ask(stop).ConfigureAwait(false);
            try
            {
                await Task.Delay(pause, stop).ConfigureAwait(false);
            }
            catch (TaskCanceledException)
            {
                return;
            }
        }
    }

    // returns how long to wait before asking again
    private static async Task<TimeSpan> Ask(CancellationToken stop)
    {
        try
        {
            var settings = Settings.Read();
            var identity = Identity.Load();
            if (settings.Server is null || identity is null || identity.Server != settings.Server)
            {
                // it joins at the next check-in
                return TimeSpan.FromSeconds(30);
            }

            return await Serve(settings, identity.Key, stop).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            // the server is away, maybe updating
            return TimeSpan.FromSeconds(15);
        }
        catch (TaskCanceledException)
        {
            // something in between held it too long, or we're stopping
            return TimeSpan.FromSeconds(2);
        }
        catch (Exception e)
        {
            Problems.Note("orders", $"Could not receive jobs and commands from the server: {e.Message}");
            return TimeSpan.FromMinutes(1);
        }
    }

    // takes orders until the server stops giving them, returns how long to wait before asking again
    private static async Task<TimeSpan> Serve(Settings settings, string key, CancellationToken stop)
    {
        using var api = new ServerApi(settings.Server!, settings.Fingerprint, TimeSpan.FromSeconds(80));
        while (!stop.IsCancellationRequested)
        {
            var current = Settings.Read();
            if (current.Server != settings.Server || current.Fingerprint != settings.Fingerprint)
            {
                return TimeSpan.FromSeconds(1);
            }

            // jobs=1 says this client knows the order for waiting jobs
            var asked = Stopwatch.StartNew();
            var (code, order) = await api.Post<AccountOrder>("api/clients/next?jobs=1", new Nothing(), key, stop).ConfigureAwait(false);
            if (code == HttpStatusCode.NoContent)
            {
                // it's meant to take a while, something in between answered when it didn't
                if (asked.Elapsed < Quick)
                {
                    await Task.Delay(Quick, stop).ConfigureAwait(false);
                }

                continue;
            }

            if (order?.Id is null || order.Action is null)
            {
                // the server is too old for this, or doesn't know this computer until it joined again
                return code == HttpStatusCode.NotFound ? TimeSpan.FromMinutes(10) : TimeSpan.FromSeconds(30);
            }

            if (order.Action == AccountOrder.Jobs)
            {
                if (!await Jobs.Take(api, key, stop).ConfigureAwait(false))
                {
                    await Task.Delay(TimeSpan.FromSeconds(15), stop).ConfigureAwait(false);
                }

                continue;
            }

            var answer = Do(order, current);
            answer.Id = order.Id;
            await Send(api, answer, key, stop).ConfigureAwait(false);

            // only now, the news of it would overtake the answer
            if (NetBlock.Is(order) && answer.Ok)
            {
                NetBlock.Ordered(order.Action == AccountOrder.NetBlock);
            }
        }

        return TimeSpan.Zero;
    }

    /// <summary>if it runs a command or changes the computer. Those are off when Group Policy turns off scripts and actions</summary>
    public static bool Changes(AccountOrder order) => order.Action
        is AccountOrder.Shell
        or AccountOrder.EndProcess
        or AccountOrder.ServiceDo
        or AccountOrder.FileWrite
        or AccountOrder.FileDo
        or AccountOrder.RegSet
        or AccountOrder.RegDo
        or AccountOrder.RegImport;

    // somebody waits for it in the console, so there's an answer whatever happens
    private static AccountAnswer Do(AccountOrder order, Settings settings)
    {
        if (!settings.Scripts && Changes(order))
        {
            return AccountAnswer.Failed(order.Id, $"Scripts and actions are disabled by Group Policy on {Machine.Name}.");
        }

        var handler = Handlers.FirstOrDefault(one => one.IsFor(order));
        if (handler is null && !settings.AccountChanges)
        {
            return AccountAnswer.Failed(order.Id, $"Account changes are disabled by Group Policy on {Machine.Name}.");
        }

        try
        {
            var answer = handler is null ? WindowsUsers.Do(order) : handler.Run(order);
            return ServerApi.FitsInAnswer(answer)
                ? answer
                : AccountAnswer.Failed(order.Id, $"The response from {Machine.Name} is too large to display. Narrow the request, then try again.");
        }
        catch (Exception e)
        {
            return AccountAnswer.Failed(order.Id, $"Windows on {Machine.Name} returned an error: {Errors.MessageOf(e)}.");
        }
    }

    private static async Task Send(ServerApi api, AccountAnswer answer, string key, CancellationToken stop)
    {
        for (var attempt = 1; attempt <= MostTries; attempt++)
        {
            try
            {
                var (code, _) = await api.Post<Nothing>("api/clients/done", answer, key, stop).ConfigureAwait(false);
                if ((int) code < 500)
                {
                    // also when nobody waits for it anymore
                    return;
                }
            }
            catch (Exception e) when (e is HttpRequestException || (e is TaskCanceledException && !stop.IsCancellationRequested))
            {
                // the server is away for a moment
            }

            if (attempt < MostTries)
            {
                await Task.Delay(TimeSpan.FromSeconds(3), stop).ConfigureAwait(false);
            }
        }
    }
}
