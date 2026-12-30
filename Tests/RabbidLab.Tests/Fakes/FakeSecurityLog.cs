using System.Text.RegularExpressions;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed partial class FakeSecurityLog : ISecurityLog
{
    public Dictionary<string, List<string>> Logs { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, SecurityLogProblem> Fails { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<(string Host, string Query)> Asked { get; } = [];

    public Task<IReadOnlyList<string>> Read(AuditLogin login, LogQuestion question, CancellationToken stop)
    {
        lock (Asked)
        {
            Asked.Add((question.Host, question.Query));
        }

        if (Fails.TryGetValue(question.Host, out var problem))
        {
            return Task.FromException<IReadOnlyList<string>>(problem);
        }

        // asks whether the log was cleared, and it never was
        if (question.Query.Contains("EventRecordID<=", StringComparison.Ordinal))
        {
            return Task.FromResult<IReadOnlyList<string>>([]);
        }

        var after = After().Match(question.Query) is { Success: true } match ? Number(match) : 0;
        var ids = Ids().Matches(question.Query).Select(Number).ToHashSet();
        var events = (Logs.GetValueOrDefault(question.Host) ?? [])
            .Where(text => Number(Record().Match(text)) > after)
            .Where(text => ids.Contains(Number(EventId().Match(text))));
        return Task.FromResult<IReadOnlyList<string>>([.. events.Take(question.Most)]);
    }

    private static long Number(Match match) => long.Parse(match.Groups[1].Value);

    [GeneratedRegex(@"EventRecordID>(\d+)")]
    private static partial Regex After();

    [GeneratedRegex(@"EventID=(\d+)")]
    private static partial Regex Ids();

    [GeneratedRegex(@"<EventRecordID>(\d+)</EventRecordID>")]
    private static partial Regex Record();

    [GeneratedRegex(@"<EventID>(\d+)</EventID>")]
    private static partial Regex EventId();
}
