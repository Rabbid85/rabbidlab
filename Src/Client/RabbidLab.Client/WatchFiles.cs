using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;

// the tests compile this too, and warn about Windows-only calls
#pragma warning disable CA1416

namespace RabbidLab.Client;

/// <summary>what the watched programs need to know about a file, the slow things are only read when one asks</summary>
internal sealed class FileNeed
{
    private TextSearch? search;

    public bool Signer { get; set; }
    public bool Hash { get; set; }

    /// <summary>lower case, looked for inside a program</summary>
    public string[] Texts { get; set; } = Array.Empty<string>();

    /// <summary>another key means other texts, so the file is read again</summary>
    public string TextsKey { get; set; } = "";

    public TextSearch Search => search ??= new TextSearch(Texts);
}

/// <summary>what a file says about itself</summary>
internal sealed class FileFacts
{
    public FileFacts(long size, DateTime changed)
    {
        Size = size;
        Changed = changed;
    }

    public long Size { get; }
    public DateTime Changed { get; }

    /// <summary>the names it was made with, renaming the file doesn't change them</summary>
    public string[] Names { get; set; } = Array.Empty<string>();
    public string? Company { get; set; }
    public bool HasNames { get; set; }

    /// <summary>who signed it. Not checked, we look for it and don't trust it</summary>
    public string? Signer { get; set; }
    public bool HasSigner { get; set; }

    /// <summary>null for Windows' own files and very big ones</summary>
    public string? Hash { get; set; }

    /// <summary>the ones that were found, null when nobody looked</summary>
    public HashSet<string>? Texts { get; set; }
    public string TextsKey { get; set; } = "";

    /// <summary>false when it stopped halfway, the texts found up to there still count</summary>
    public bool Whole { get; set; }
}

/// <summary>reads what a file can be recognised by, once until it changes</summary>
internal static class WatchFiles
{
    private const long LargestRead = 256L * 1024 * 1024;
    private const int PartSize = 1024 * 1024;
    private const int MostKept = 4000;

    private static readonly FileNeed OnlyHash = new() { Hash = true };
    private static readonly Dictionary<string, FileFacts> Known = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string WindowsFolder =
        Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
    private static readonly SecurityIdentifier TrustedInstaller =
        new("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");

    [ThreadStatic] private static byte[]? partBuffer;

    /// <summary>null when it's gone or on a network share</summary>
    public static FileFacts? Of(string path, FileNeed need)
    {
        // as SYSTEM, opening a share signs this computer in to it
        if (path.StartsWith(@"\", StringComparison.Ordinal) || InfoOf(path) is not { } info)
        {
            return null;
        }

        // two threads can ask, only the same file waits
        var facts = FactsFor(info, path);
        lock (facts)
        {
            ReadMissing(path, facts, need);
            return facts;
        }
    }

    /// <summary>SHA-256 in small letters, null for Windows' own files and very big ones</summary>
    public static string? HashOf(string path) => Of(path, OnlyHash)?.Hash;

    /// <summary>in the Windows folder and still owned by the installer that put it there</summary>
    public static bool WindowsOwn(string path)
    {
        if (!path.StartsWith(WindowsFolder, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            var security = new FileInfo(path).GetAccessControl(AccessControlSections.Owner);
            return security.GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner && owner == TrustedInstaller;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or SecurityException)
        {
            return false;
        }
    }

    /// <summary>* is anything and ? is one character, in any case</summary>
    public static bool Like(string pattern, string? text)
    {
        if (text is null)
        {
            return false;
        }

        var inPattern = 0;
        var inText = 0;
        var lastStar = -1;
        var starEnds = 0;
        while (inText < text.Length)
        {
            if (inPattern < pattern.Length && IsSame(pattern[inPattern], text[inText]))
            {
                inPattern++;
                inText++;
            }
            else if (inPattern < pattern.Length && pattern[inPattern] == '*')
            {
                lastStar = inPattern;
                starEnds = inText;
                inPattern++;
            }
            else if (lastStar >= 0)
            {
                // back to the last star, it takes one more
                starEnds++;
                inPattern = lastStar + 1;
                inText = starEnds;
            }
            else
            {
                return false;
            }
        }

        return pattern.Skip(inPattern).All(letter => letter == '*');
    }

    private static bool IsSame(char inPattern, char inText) =>
        inPattern == '?' || char.ToUpperInvariant(inPattern) == char.ToUpperInvariant(inText);

    private static FileInfo? InfoOf(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? info : null;
        }
        catch (Exception e) when (IsUnreadable(e))
        {
            return null;
        }
    }

    private static FileFacts FactsFor(FileInfo info, string path)
    {
        lock (Known)
        {
            if (Known.TryGetValue(path, out var known) && known.Size == info.Length && known.Changed == info.LastWriteTimeUtc)
            {
                return known;
            }

            if (Known.Count >= MostKept)
            {
                Known.Clear();
            }

            var facts = new FileFacts(info.Length, info.LastWriteTimeUtc);
            Known[path] = facts;
            return facts;
        }
    }

    private static void ReadMissing(string path, FileFacts facts, FileNeed need)
    {
        var wantsSigner = need.Signer && !facts.HasSigner;
        var wantsHash = need.Hash && facts.Hash is null;
        var wantsTexts = need.Texts.Length > 0 && (facts.TextsKey != need.TextsKey || !facts.Whole);
        var wantsContent = (wantsHash || wantsTexts) && facts.Size <= LargestRead && !WindowsOwn(path);
        if (facts.HasNames && !wantsSigner && !wantsContent)
        {
            return;
        }

        // somebody has it to themselves, so we don't know yet and look again next time
        using var file = Open(path);
        if (file is null)
        {
            return;
        }

        if (!facts.HasNames)
        {
            ReadNames(path, facts);
        }
        if (wantsSigner)
        {
            facts.HasSigner = FileSignature.TryReadSigner(path, file, out var signer);
            facts.Signer = signer;
        }
        if (wantsContent)
        {
            ReadContent(file, facts, wantsHash, wantsTexts ? need : null);
        }
    }

    private static FileStream? Open(string path)
    {
        try
        {
            const FileShare everything = FileShare.ReadWrite | FileShare.Delete;
            return new FileStream(path, FileMode.Open, FileAccess.Read, everything, 4096, FileOptions.SequentialScan);
        }
        catch (Exception e) when (IsUnreadable(e))
        {
            return null;
        }
    }

    private static void ReadNames(string path, FileFacts facts)
    {
        try
        {
            var version = FileVersionInfo.GetVersionInfo(path);
            var names = new[] { version.OriginalFilename, version.InternalName, version.ProductName };
            facts.Names = names
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => name!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            facts.Company = string.IsNullOrWhiteSpace(version.CompanyName) ? null : version.CompanyName.Trim();
            facts.HasNames = true;
        }
        catch (Exception e) when (IsUnreadable(e) || e is Win32Exception)
        {
            // looked at again next time
        }
    }

    // the hash and the texts in one go
    private static void ReadContent(FileStream file, FileFacts facts, bool wantsHash, FileNeed? texts)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        using var hash = wantsHash ? NewSha256() : null;
        var isWhole = TryReadParts(file, hash, texts?.Search, found);
        if (texts is not null)
        {
            facts.Texts = found;
            facts.TextsKey = texts.TextsKey;
            facts.Whole = isWhole;
        }
        if (hash is not null && isWhole)
        {
            hash.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            facts.Hash = BitConverter.ToString(hash.Hash!).Replace("-", "").ToLowerInvariant();
        }
    }

    private static bool TryReadParts(FileStream file, SHA256? hash, TextSearch? search, HashSet<string> found)
    {
        var overlap = search?.Overlap ?? 0;
        var buffer = BufferOf(overlap + PartSize);
        var kept = 0;
        var isFirst = true;
        try
        {
            file.Position = 0;
            while (file.Read(buffer, kept, PartSize) is var count and > 0)
            {
                // a script that names a tool isn't the tool
                if (isFirst && !IsProgram(buffer, count))
                {
                    search = null;
                }
                if (search is null && hash is null)
                {
                    return true;
                }

                isFirst = false;
                hash?.TransformBlock(buffer, kept, count, null, 0);
                if (search is not null)
                {
                    var length = kept + count;
                    TextSearch.ToLower(buffer, kept, count);
                    search.Find(buffer, length, found);
                    kept = Math.Min(overlap, length);
                    Buffer.BlockCopy(buffer, length - kept, buffer, 0, kept);
                }
            }

            return true;
        }
        catch (Exception e) when (IsUnreadable(e))
        {
            return false;
        }
    }

    private static SHA256 NewSha256()
    {
#if NETFRAMEWORK
        // the other one is slower, and throws where Windows only allows approved ones
        return new SHA256Cng();
#else
        return SHA256.Create();
#endif
    }

    private static bool IsProgram(byte[] start, int length) => length >= 2 && start[0] == (byte) 'M' && start[1] == (byte) 'Z';

    // kept for the thread, or every file would take a new megabyte
    private static byte[] BufferOf(int size)
    {
        if (partBuffer is null || partBuffer.Length < size)
        {
            partBuffer = new byte[size];
        }

        return partBuffer;
    }

    private static bool IsUnreadable(Exception e) =>
        e is IOException or UnauthorizedAccessException or SecurityException or ArgumentException or NotSupportedException;
}
