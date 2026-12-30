using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class FakeAuditDirectory : IAuditDirectory
{
    public AuditLogin? Login { get; set; }

    public Dictionary<string, string> Names { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string? ServiceAccount => Login?.User;

    public Task<AuditLogin?> AuditLogin(CancellationToken stop) => Task.FromResult(Login);

    public Task<Dictionary<string, string>> DisplayNames(IReadOnlyCollection<string> usernames, CancellationToken stop) =>
        Task.FromResult(usernames.Where(Names.ContainsKey).ToDictionary(u => u, u => Names[u], StringComparer.OrdinalIgnoreCase));
}
