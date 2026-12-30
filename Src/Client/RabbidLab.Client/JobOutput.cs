using System;
using System.Collections.Generic;
using System.Text;

namespace RabbidLab.Client;

/// <summary>what a script wrote. The start and the end of it, when there's more than the server keeps</summary>
internal sealed class JobOutput
{
    private const int MostAtStart = 32 * 1024;
    private const int MostAtEnd = 96 * 1024;
    private const string CutMark = "[... output truncated ...]";
    private readonly StringBuilder start = new();
    private readonly Queue<string> end = new();
    private int endLength;
    private bool isCut;

    public void Add(string line)
    {
        lock (start)
        {
            if (end.Count == 0 && start.Length + line.Length <= MostAtStart)
            {
                start.AppendLine(line);
                return;
            }

            if (line.Length > MostAtEnd)
            {
                line = line.Substring(line.Length - MostAtEnd);
                isCut = true;
            }

            end.Enqueue(line);
            endLength += line.Length;
            while (endLength > MostAtEnd)
            {
                endLength -= end.Dequeue().Length;
                isCut = true;
            }
        }
    }

    public override string ToString()
    {
        lock (start)
        {
            var text = new StringBuilder(start.ToString());
            if (isCut)
            {
                text.AppendLine();
                text.AppendLine(CutMark);
                text.AppendLine();
            }

            foreach (var line in end)
            {
                text.AppendLine(line);
            }

            return text.ToString().TrimEnd();
        }
    }

    /// <summary>the start and the end of a text that's still too long</summary>
    public static string Shorten(string text, int longest)
    {
        if (text.Length <= longest)
        {
            return text;
        }

        var atStart = longest / 4;
        var atEnd = longest - atStart;
        var gap = Environment.NewLine + Environment.NewLine;
        return text.Substring(0, atStart) + gap + CutMark + gap + text.Substring(text.Length - atEnd);
    }
}
