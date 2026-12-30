namespace RabbidLab.Shared;

public static class Words
{
    /// <summary>trimmed, null when there's nothing in it</summary>
    public static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text!.Trim();
}
