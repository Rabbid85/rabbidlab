using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class FakeGpmc : IGpmc
{
    private readonly List<GpmcBackup> kept = [];

    public List<string> Calls { get; } = [];

    public string? As { get; private set; }

    public bool Deny { get; set; }

    public string Xml { get; set; } = "<GPO/>";

    public int Reports { get; private set; }

    public bool Here => true;

    private Task<T> Do<T>(GpmcTarget target, string call, Func<T> result)
    {
        As = target.Username;
        if (Deny)
        {
            return Task.FromException<T>(new GpmcDenied("Access is denied."));
        }

        Calls.Add(call);
        return Task.FromResult(result());
    }

    public Task<string> Report(GpmcTarget target, string gpo, bool isHtml) => Do(target, $"report {gpo}", () =>
    {
        Reports++;
        return Xml;
    });

    public Action<string, string>? Made { get; set; }

    public Task<string> Create(GpmcTarget target, string name) => Do(target, $"create {name}", () =>
    {
        Made?.Invoke("{CCCCCCCC-0000-0000-0000-000000000001}", name);
        return "{CCCCCCCC-0000-0000-0000-000000000001}";
    });

    public Task<string> Copy(GpmcTarget target, string gpo, string name) => Do(target, $"copy {gpo} as {name}", () =>
    {
        Made?.Invoke("{CCCCCCCC-0000-0000-0000-000000000002}", name);
        return "{CCCCCCCC-0000-0000-0000-000000000002}";
    });

    public Task Delete(GpmcTarget target, string gpo) => Do(target, $"delete {gpo}", () => true);

    public Task<GpmcBackup> Backup(GpmcTarget target, string gpo, string folder, string comment) =>
        Do(
            target,
            $"backup {gpo} {comment}",
            () =>
            {
                var backup = new GpmcBackup(
                    $"{{BBBBBBBB-0000-0000-0000-{kept.Count + 1:D12}}}",
                    gpo,
                    gpo == "{AAAAAAAA-0000-0000-0000-000000000002}" ? "U-Drive maps" : gpo,
                    new DateTime(2026, 11, 15, 21, 4, 0, DateTimeKind.Utc),
                    comment);
                kept.Add(backup);
                return backup;
            });

    public Task<string> Restore(GpmcTarget target, string folder, string backup) =>
        Do(target, $"restore {backup}", () => kept.First(b => b.Id == backup).Gpo);

    public Task SetApply(GpmcTarget target, string gpo, string trustee, bool apply) =>
        Do(target, $"apply {gpo} {trustee} {apply}", () => true);

    public IReadOnlyList<GpmcBackup> Backups(string folder) => kept;
}
