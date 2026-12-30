using RabbidLab.Updater;

namespace RabbidLab.Tests;

/// <summary>an installed Rabbid Lab of this version, as the updater sees it</summary>
internal sealed class FakeUpdateHost(string folder, string version) : IUpdateHost
{
    public List<UpdateAttempt> Attempts { get; } = [];

    public string Version => version;

    public string Folder => folder;

    public bool CanInstall { get; set; } = true;

    public bool Automatic { get; set; } = true;

    public string ProductName { get; set; } = "Rabbid Lab";

    public void Record(UpdateAttempt attempt) => Attempts.Add(attempt);
}
