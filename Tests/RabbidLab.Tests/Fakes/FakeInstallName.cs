using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class FakeInstallName : IInstallName
{
    public string? Saved { get; set; }
    public DnsAlias? SavedAlias { get; set; }

    public string? Name() => string.IsNullOrEmpty(Saved) ? null : Saved;
    public DnsAlias? Alias() => SavedAlias;
    public void Forget() => Saved = "";
    public void ForgetAlias() => SavedAlias = null;
}
