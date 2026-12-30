using System;
using System.Threading.Tasks;

namespace RabbidLab.Imaging;

/// <summary>shows every step on the screen and tells the server now and then</summary>
internal sealed class ProgressReport(TimeSpan interval, Action<Status> show, Func<int, Task> tell)
{
    private DateTime toldAt;

    public async Task Say(Status status, int percent)
    {
        show(status);
        if (DateTime.UtcNow - toldAt > interval)
        {
            toldAt = DateTime.UtcNow;
            await tell(percent);
        }
    }
}
