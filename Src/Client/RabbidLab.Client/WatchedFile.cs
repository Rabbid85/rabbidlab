using System;
using System.Linq;

namespace RabbidLab.Client;

/// <summary>one file while it's checked against the list, it's only read when a program needs that</summary>
internal sealed class WatchedFile
{
    private readonly FileNeed need;
    private readonly Lazy<FileFacts?> facts;
    private readonly Lazy<string?> hash;

    /// <summary>the path is null when Windows won't say where it is</summary>
    public WatchedFile(string name, string? path, FileNeed need)
    {
        this.need = need;
        Name = name;
        Path = path;
        facts = new Lazy<FileFacts?>(() => Path is null ? null : WatchFiles.Of(Path, this.need));
        hash = new Lazy<string?>(() => Path is null ? null : WatchFiles.HashOf(Path));
    }

    public string Name { get; }
    public string? Path { get; }

    /// <summary>also when nothing on the list needs it, reading that takes a moment</summary>
    public string? Hash => hash.Value;

    /// <summary>somebody has it to themselves right now, so nobody knows what it is</summary>
    public bool IsClosedToUs => Path is not null && facts.Value is not { HasNames: true };

    /// <summary>the first way that fits, null when none does. The command is only there for one that's running</summary>
    public WatchWay? Find(WatchProgram program, string? command = null) => program.Matches.FirstOrDefault(way => Fits(way, command));

    private bool Fits(WatchWay way, string? command) => way.By switch
    {
        WatchWay.FileName => WatchFiles.Like(way.Value, Name),
        WatchWay.Command => command is not null && command.IndexOf(way.Value, StringComparison.OrdinalIgnoreCase) >= 0,
        WatchWay.InsideName => facts.Value?.Names.Any(name => WatchFiles.Like(way.Value, name)) == true,
        WatchWay.Publisher => WatchFiles.Like(way.Value, facts.Value?.Signer) || WatchFiles.Like(way.Value, facts.Value?.Company),
        WatchWay.Hash => way.Value.Equals(facts.Value?.Hash, StringComparison.OrdinalIgnoreCase),
        WatchWay.Text => facts.Value?.Texts?.Contains(way.Value.ToLowerInvariant()) == true,
        _ => false,
    };
}
