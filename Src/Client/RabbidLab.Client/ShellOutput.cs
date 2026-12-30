using System;
using System.Collections.Generic;

namespace RabbidLab.Client;

/// <summary>what a typed command wrote, and the folder it ended in</summary>
internal sealed class ShellOutput
{
    /// <summary>the runner writes this and the folder as its last line</summary>
    public const string FolderMark = "<<rabbidlab-ended-in>>";

    public const int Most = 200_000;
    private readonly List<string> lines = new();
    private readonly string script;
    private int length;

    /// <summary>script is the file the command was put in, Windows names it in every error</summary>
    public ShellOutput(string script)
    {
        this.script = script;
    }

    /// <summary>null when the command never got to its end</summary>
    public string? Folder { get; private set; }

    public bool IsCut { get; private set; }

    public void Add(string line)
    {
        lock (lines)
        {
            if (line.StartsWith(FolderMark, StringComparison.Ordinal))
            {
                Folder = line.Substring(FolderMark.Length);
                return;
            }

            IsCut |= length + line.Length > Most;
            if (IsCut)
            {
                return;
            }

            length += line.Length + 1;
            lines.Add(line.Replace(script, "command"));
        }
    }

    public override string ToString()
    {
        lock (lines)
        {
            return string.Join("\n", lines).TrimEnd();
        }
    }
}
