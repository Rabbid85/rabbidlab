using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;

namespace RabbidLab.Client;

/// <summary>--guard, the second service. It only keeps the first one there and running, and the first one keeps this one</summary>
internal sealed class GuardService : ServiceBase
{
    public const string Name = "RabbidLabClientGuard";
    public const string Program = "RabbidLab-Client-Guard.exe";

    private readonly CancellationTokenSource stop = new();

    public GuardService()
    {
        ServiceName = Name;
        CanStop = true;
        CanShutdown = true;
    }

    protected override void OnStart(string[] args) => Task.Run(() => Keeper.Watch(ClientService.Name, stop.Token));

    protected override void OnStop() => stop.Cancel();

    protected override void OnShutdown() => stop.Cancel();
}
