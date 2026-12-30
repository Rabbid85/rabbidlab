using System.Linq;

namespace RabbidLab.Imaging;

/// <summary>what the screen shows: a title and the lines under it</summary>
internal sealed class Status(string title, params string[] lines)
{
    public string Title { get; } = title;
    public string[] Lines { get; } = lines;

    /// <summary>it's in the list of new computers</summary>
    public bool IsWaiting { get; set; }

    /// <summary>somebody took it off that list, so it stops asking</summary>
    public bool IsRemoved { get; set; }

    /// <summary>somebody approved it: the token of its install</summary>
    public string? Token { get; set; }

    public bool LooksLike(Status other) => Title == other.Title && Lines.SequenceEqual(other.Lines);
}
