using RabbidLab.Updater;

namespace RabbidLab.Tests;

public sealed class FakeRunner : IInstallerRunner
{
    public List<(string Installer, string Log)> Runs { get; } = [];

    public Exception? Refuse { get; set; }

    public void Run(string installer, string log)
    {
        if (Refuse is not null)
        {
            throw Refuse;
        }

        Runs.Add((installer, log));
    }
}
