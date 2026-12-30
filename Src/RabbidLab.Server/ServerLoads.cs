using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>how busy a server is, in percent. null when it hasn't said</summary>
public sealed record ServerLoad(int? Cpu, int? Memory);

/// <summary>processor and memory of the servers, read while somebody has them on Overview. one reading serves everybody</summary>
public sealed class ServerLoads(ClientCommands commands)
{
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan TooOld = TimeSpan.FromMinutes(2);
    private readonly ConcurrentDictionary<string, Server> servers = [];

    private sealed class Server
    {
        public Task Reading { get; set; } = Task.CompletedTask;
        public long ReadAt { get; set; }
        public int Cores { get; set; }
        public (long At, double Idle)? LastIdle { get; set; }
        public ServerLoad? Load { get; set; }
    }

    /// <summary>the last reading, null when there's none from the last minutes</summary>
    public ServerLoad? Of(string id) =>
        servers.TryGetValue(id, out var server) && Stopwatch.GetElapsedTime(server.ReadAt) < TooOld ? server.Load : null;

    /// <summary>reads the ones that weren't read just now. an answer that takes longer than the wait is there the next time</summary>
    public async Task Refresh(IEnumerable<Client> clients, TimeSpan wait)
    {
        var readings = clients.Where(CanAnswer).Select(client => StartReading(client.Id)).ToList();
        await Task.WhenAny(Task.WhenAll(readings), Task.Delay(wait));
    }

    private bool CanAnswer(Client client) =>
        commands.Listening(client.Id) && Version.TryParse(client.Version, out var version) && version >= WmiApi.FirstClient;

    private Task StartReading(string id)
    {
        var server = servers.GetOrAdd(id, _ => new Server());
        lock (server)
        {
            if (server.Reading.IsCompleted && (server.Load is null || Stopwatch.GetElapsedTime(server.ReadAt) > Fresh))
            {
                server.Reading = Read(id, server);
            }
            return server.Reading;
        }
    }

    // windows' own processor counters can take minutes to answer the first time,
    // so this goes by how long the processor sat idle between two readings
    private async Task Read(string id, Server server)
    {
        if (server.Cores == 0)
        {
            var cores = await Ask(id, "SELECT NumberOfLogicalProcessors FROM Win32_ComputerSystem", "NumberOfLogicalProcessors");
            server.Cores = (int) (cores?[0] ?? 0);
        }
        if (server.LastIdle is not { } last || Stopwatch.GetElapsedTime(last.At) > TooOld)
        {
            server.LastIdle = await ReadIdle(id);
            await Task.Delay(TimeSpan.FromSeconds(1));
        }

        var idle = await ReadIdle(id);
        var memory = await Ask(
            id,
            "SELECT TotalVisibleMemorySize, FreePhysicalMemory FROM Win32_OperatingSystem",
            "TotalVisibleMemorySize",
            "FreePhysicalMemory");
        int? memoryUsed = memory is [> 0, _] ? Percent(1 - memory[1] / memory[0]) : null;
        server.Load = new ServerLoad(Busy(server.LastIdle, idle, server.Cores), memoryUsed);
        server.LastIdle = idle ?? server.LastIdle;
        server.ReadAt = Stopwatch.GetTimestamp();
    }

    /// <summary>how much of the time between two readings the processor worked. idle is in 100 nanoseconds, over every core</summary>
    public static int? Busy((long At, double Idle)? before, (long At, double Idle)? after, int cores)
    {
        if (before is not { } from || after is not { } to || cores <= 0 || to.At <= from.At)
        {
            return null;
        }
        var time = Stopwatch.GetElapsedTime(from.At, to.At).Ticks * (double) cores;
        return Percent(1 - (to.Idle - from.Idle) / time);
    }

    private static int Percent(double share) => (int) Math.Round(Math.Clamp(share, 0, 1) * 100);

    private async Task<(long At, double Idle)?> ReadIdle(string id)
    {
        var idle = await Ask(id, "SELECT KernelModeTime FROM Win32_Process WHERE ProcessId = 0", "KernelModeTime");
        return idle is null ? null : (Stopwatch.GetTimestamp(), idle[0]);
    }

    // the numbers in the first row, null when one of them is missing
    private async Task<double[]?> Ask(string id, string query, params string[] columns)
    {
        var order = new AccountOrder { Action = AccountOrder.Wmi, Space = WmiAsk.DefaultSpace, Query = query };
        var answer = await commands.Send(id, order, CancellationToken.None);
        if (answer is not { Ok: true, Rows: [var row, ..], Columns: { } names })
        {
            return null;
        }

        var numbers = new double[columns.Length];
        for (var i = 0; i < columns.Length; i++)
        {
            var place = names.FindIndex(name => name.Equals(columns[i], StringComparison.OrdinalIgnoreCase));
            var text = place >= 0 && place < row.Count ? row[place] : null;
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i]))
            {
                return null;
            }
        }
        return numbers;
    }
}
