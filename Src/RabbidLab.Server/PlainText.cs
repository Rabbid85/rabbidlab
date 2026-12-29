namespace RabbidLab.Server;

public static class PlainText
{
    /// <summary>one clean line cut to fit, null when there's nothing left</summary>
    public static string? Line(string? text, int longest)
    {
        var line = string.Concat((text ?? "").Where(c => !char.IsControl(c))).Trim();
        if (line.Length == 0)
        {
            return null;
        }
        return line.Length > longest ? line[..longest] : line;
    }

    public static string LowerFirst(string text) =>
        text.Length == 0 ? "" : char.ToLowerInvariant(text[0]) + text[1..];

    public static string UpperFirst(string text) =>
        text.Length == 0 ? "" : char.ToUpperInvariant(text[0]) + text[1..];
}
