namespace RabbidLab.Server;

/// <summary>on the list from the start, each can be changed or deleted</summary>
public static class WatchPresets
{
    // B() keeps the search text backwards in here, or the clients would find it in our own files
    public static List<WatchedProgram> All(DateTime now)
    {
        List<WatchedProgram> programs =
        [
            Preset("p-mimikatz", "Mimikatz",
                (WatchBy.Inside, "mimikatz*"),
                (WatchBy.Publisher, B("*iwiklitneg")),
                (WatchBy.Text, B("iwiklitneg")),
                (WatchBy.Text, B("aslrukes")),
                (WatchBy.Command, B("::aslrukes")),
                (WatchBy.Command, "lsadump::"),
                (WatchBy.Name, "mimikatz*.exe")),
            Preset("p-rubeus", "Rubeus",
                (WatchBy.Inside, "Rubeus*"),
                (WatchBy.Text, B("sdnammoC.suebuR")),
                (WatchBy.Command, "kerberoast"),
                (WatchBy.Command, "asreproast"),
                (WatchBy.Name, "rubeus*.exe")),
            // not its bare name, that's in every article about it
            Preset("p-lazagne", "LaZagne",
                (WatchBy.Name, "lazagne*.exe"),
                (WatchBy.Text, B("serawtfos.engazal"))),
        ];
        programs.ForEach(program => program.Changed = now);
        return programs;
    }

    private static WatchedProgram Preset(string id, string name, params (string By, string Value)[] matches) => new()
    {
        Id = id,
        Name = name,
        Matches = [.. matches.Select(match => new WatchMatch { By = match.By, Value = match.Value })],
        End = true,
        From = "builtin",
        By = Product.Title,
    };

    private static string B(string backwards) => string.Concat(backwards.Reverse());
}
