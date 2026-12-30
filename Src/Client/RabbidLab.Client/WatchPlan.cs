using System;
using System.Collections.Generic;
using System.Linq;

namespace RabbidLab.Client;

/// <summary>the list in force, with what it takes to look for it worked out once</summary>
internal sealed class WatchPlan
{
    public static readonly WatchPlan None = new("", new List<WatchProgram>());

    private WatchPlan(string stamp, List<WatchProgram> programs)
    {
        Stamp = stamp;
        Programs = programs;
        AtStart = programs.Where(program => program.Start).ToList();
        AtInstall = programs.Where(program => program.Install).ToList();
        AtArrival = programs.Where(program => program.Arrive).ToList();

        NeedsCommands = HasWay(AtStart, way => way.By == WatchWay.Command);
        LooksAtStarts = NeedsCommands || HasWay(AtStart, way => way.IsOnFile);
        LooksAtInstalls = HasWay(AtInstall, way => way.By is WatchWay.Product or WatchWay.Publisher);
        LooksAtArrivals = HasWay(AtArrival, way => way.IsOnFile);
        Need = NeedOf(programs.Where(program => program.Start || program.Arrive).SelectMany(program => program.Matches).ToList());
    }

    public string Stamp { get; }
    public List<WatchProgram> Programs { get; }
    public List<WatchProgram> AtStart { get; }
    public List<WatchProgram> AtInstall { get; }
    public List<WatchProgram> AtArrival { get; }

    public bool LooksAtStarts { get; }
    public bool LooksAtInstalls { get; }
    public bool LooksAtArrivals { get; }

    /// <summary>something is recognised by its command line</summary>
    public bool NeedsCommands { get; }

    /// <summary>what has to be read from a file</summary>
    public FileNeed Need { get; }

    public static WatchPlan Of(WatchList? list)
    {
        if (list?.Programs is not { Count: > 0 })
        {
            return None;
        }

        var programs = list.Programs.Where(program => program?.Matches is { Count: > 0 }).ToList();
        foreach (var program in programs)
        {
            program.Matches = program.Matches
                .Where(way => !string.IsNullOrWhiteSpace(way?.Value))
                .OrderBy(CostOf)
                .ToList();
        }

        return new WatchPlan(list.Stamp ?? "", programs);
    }

    public bool IsSameAs(WatchPlan other) => Stamp == other.Stamp && ReferenceEquals(this, None) == ReferenceEquals(other, None);

    private static bool HasWay(List<WatchProgram> programs, Func<WatchWay, bool> isIt) =>
        programs.Any(program => program.Matches.Any(isIt));

    private static FileNeed NeedOf(List<WatchWay> ways)
    {
        var texts = ways
            .Where(way => way.By == WatchWay.Text)
            .Select(way => way.Value.ToLowerInvariant())
            .Distinct()
            .OrderBy(text => text, StringComparer.Ordinal)
            .ToArray();
        return new FileNeed
        {
            Signer = ways.Any(way => way.By == WatchWay.Publisher),
            Hash = ways.Any(way => way.By == WatchWay.Hash),
            Texts = texts,
            TextsKey = string.Join("\n", texts),
        };
    }

    // the cheap ones first, the last two read the whole file
    private static int CostOf(WatchWay way) => way.By switch
    {
        WatchWay.FileName or WatchWay.Command or WatchWay.Product => 0,
        WatchWay.InsideName => 1,
        WatchWay.Publisher => 2,
        _ => 3,
    };
}
