using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace RabbidLab.Client;

/// <summary>looks for all texts at once, plain or two bytes a letter like Windows keeps them. The texts are lower case</summary>
internal sealed class TextSearch
{
    // by its first two bytes, 0 is none and 1 is the first pattern
    private readonly int[] firstPattern = new int[0x10000];
    private readonly List<Pattern> patterns = new();

    public TextSearch(IEnumerable<string> texts)
    {
        foreach (var text in texts)
        {
            Add(text, Encoding.UTF8.GetBytes(text));
            Add(text, Encoding.Unicode.GetBytes(text));
        }

        Overlap = patterns.Select(pattern => pattern.Bytes.Length - 1).DefaultIfEmpty(0).Max();
    }

    /// <summary>how much of one part goes in front of the next, so a text across the two is still found</summary>
    public int Overlap { get; }

    public static void ToLower(byte[] bytes, int start, int count)
    {
        for (var i = start; i < start + count; i++)
        {
            if (bytes[i] is >= (byte) 'A' and <= (byte) 'Z')
            {
                bytes[i] += 32;
            }
        }
    }

    /// <summary>adds the texts that are in there, the bytes went through ToLower first</summary>
    public void Find(byte[] bytes, int length, HashSet<string> found)
    {
        for (var i = 0; i < length - 1; i++)
        {
            var next = firstPattern[bytes[i] | (bytes[i + 1] << 8)];
            while (next != 0)
            {
                var pattern = patterns[next - 1];
                if (IsAt(pattern.Bytes, bytes, i, length))
                {
                    found.Add(pattern.Text);
                }

                next = pattern.Next;
            }
        }
    }

    private void Add(string text, byte[] bytes)
    {
        // the server takes six letters or more
        if (bytes.Length < 2)
        {
            return;
        }

        var start = bytes[0] | (bytes[1] << 8);
        patterns.Add(new Pattern(text, bytes, firstPattern[start]));
        firstPattern[start] = patterns.Count;
    }

    private static bool IsAt(byte[] pattern, byte[] bytes, int start, int length)
    {
        if (pattern.Length > length - start)
        {
            return false;
        }

        for (var i = 2; i < pattern.Length; i++)
        {
            if (bytes[start + i] != pattern[i])
            {
                return false;
            }
        }

        return true;
    }

    private sealed class Pattern
    {
        public Pattern(string text, byte[] bytes, int next)
        {
            Text = text;
            Bytes = bytes;
            Next = next;
        }

        public string Text { get; }
        public byte[] Bytes { get; }

        // another one that starts the same
        public int Next { get; }
    }
}
