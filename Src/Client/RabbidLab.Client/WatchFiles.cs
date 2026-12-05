using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

// Compiled into the tests on .NET 10 as well, which warns about calls that are Windows' only and the older way to read a
// signer; the client is .NET Framework, on Windows.
#pragma warning disable CA1416, SYSLIB0057

namespace RabbidLab.Client;

/// <summary>What a watched program can be recognised by in a file: what the list in force needs read.</summary>
internal sealed class FileNeed
{
    public bool Signer;
    public bool Hash;

    /// <summary>The texts to look for inside, lower case, in order.</summary>
    public string[] Texts = new string[0];

    /// <summary>The texts as one key, so a file read for another list's texts is read again.</summary>
    public string TextsKey = "";
}

/// <summary>What a file says about itself: the names and company in its properties, who signed it, its SHA-256, and which of the texts looked for are in it.</summary>
internal sealed class FileFacts
{
    public string[] Names = new string[0];
    public string? Company;
    public string? Signer;
    public bool SignerRead;

    /// <summary>Null when it wasn't read: nobody asked, it is Windows' own, or it is over the size read.</summary>
    public string? Hash;
    public HashSet<string>? Texts;
    public string TextsKey = "";
    public bool Whole; // read from end to end once, for the hash and these texts
}

/// <summary>
/// Reads what a file says about itself, once: kept by its path, size and time, so a program that starts a hundred
/// times is read the first time only. The whole file is read (for its hash and for text inside it) only when a watched
/// program is matched that way, never for a file over 256 MB, and never for one of Windows' own (in the Windows folder
/// and owned by TrustedInstaller, which only Windows' own installer writes as). Text is looked for in program files only.
/// </summary>
internal static class WatchFiles
{
    public const long Most = 256L * 1024 * 1024;
    private const int MostKept = 4000;
    private const int Chunk = 1024 * 1024;
    private static readonly Dictionary<string, Kept> Known = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Gate = new();
    private static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
    private static readonly SecurityIdentifier TrustedInstaller = new("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");

    private sealed class Kept
    {
        public long Size;
        public DateTime Changed;
        public FileFacts Facts = new();
    }

    /// <summary>The file's facts with everything the need asks for read, or null when the file can't be read at all.</summary>
    public static FileFacts? Of(string path, FileNeed need)
    {
        // Never a file on another computer: opening one there as SYSTEM would sign this computer in to whoever serves it.
        if (path.StartsWith(@"\", StringComparison.Ordinal))
        {
            return null;
        }
        FileInfo info;
        try
        {
            info = new FileInfo(path);
            if (!info.Exists)
            {
                return null;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            return null;
        }
        Kept? kept;
        lock (Gate)
        {
            if (!Known.TryGetValue(path, out kept) || kept.Size != info.Length || kept.Changed != info.LastWriteTimeUtc)
            {
                if (Known.Count >= MostKept)
                {
                    Known.Clear(); // read again as they come: simpler than keeping the order they were used in
                }
                Known[path] = kept = new Kept { Size = info.Length, Changed = info.LastWriteTimeUtc };
                Properties(path, kept.Facts);
            }
        }
        // One file is read by one thread at a time; another file is not held up by it.
        lock (kept)
        {
            var f = kept.Facts;
            if (need.Signer && !f.SignerRead)
            {
                f.Signer = SignerOf(path);
                f.SignerRead = true;
            }
            var texts = need.Texts.Length > 0 && f.TextsKey != need.TextsKey;
            if ((texts || (need.Hash && !f.Whole)) && info.Length <= Most && !WindowsOwn(path))
            {
                Read(path, f, need);
            }
            return f;
        }
    }

    /// <summary>A matched file's SHA-256 for the report, read now when the list didn't need it read; null for one of Windows' own or one too big.</summary>
    public static string? HashOf(string path, FileNeed need) => Of(path, new FileNeed { Signer = need.Signer, Hash = true, Texts = need.Texts, TextsKey = need.TextsKey })?.Hash;

    // The names and company in its properties (the version resource). A file without one has none.
    private static void Properties(string path, FileFacts f)
    {
        try
        {
            var v = FileVersionInfo.GetVersionInfo(path);
            f.Names = new[] { v.OriginalFilename, v.InternalName, v.ProductName }.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            f.Company = string.IsNullOrWhiteSpace(v.CompanyName) ? null : v.CompanyName.Trim();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or Win32Exception)
        {
            // No properties to read.
        }
    }

    // Who the file says signed it: the name on the certificate in the file. Not checked against Windows' trust, since a
    // program on a watch list is looked for, not trusted.
    private static string? SignerOf(string path)
    {
        try
        {
            using var signed = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
            var name = signed.GetNameInfo(X509NameType.SimpleName, false);
            return string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        }
        catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null; // not signed in the file
        }
    }

    /// <summary>One of Windows' own files: under the Windows folder and owned by TrustedInstaller.</summary>
    public static bool WindowsOwn(string path)
    {
        if (!path.StartsWith(Windows, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        try
        {
            return new FileInfo(path).GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner && owner == TrustedInstaller;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.SecurityException)
        {
            return false;
        }
    }

    // The whole file once: its SHA-256, and which texts are in it, as plain text or as Windows writes text in programs
    // (two bytes a letter), whatever the case of the letters.
    private static void Read(string path, FileFacts f, FileNeed need)
    {
        var plain = need.Texts.Select(t => Encoding.UTF8.GetBytes(t)).ToArray();
        var wide = need.Texts.Select(t => Encoding.Unicode.GetBytes(t)).ToArray();
        var over = Math.Max(1, plain.Concat(wide).Select(b => b.Length).DefaultIfEmpty(1).Max()) - 1;
        var found = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan);
            using var sha = SHA256.Create();
            // One megabyte at a time, in a buffer each thread keeps: reading file after file makes nothing new to clear away.
            var buffer = part is { } has && has.Length >= over + Chunk ? has : part = new byte[over + Chunk];
            var carried = 0;
            var (first, program, whole) = (true, false, true);
            int read;
            while ((read = file.Read(buffer, carried, Chunk)) > 0)
            {
                // Text is looked for in programs only (a file that starts MZ: .exe, .dll, .sys). A script, a web page or a
                // note that names a tool is not the tool.
                if (first)
                {
                    first = false;
                    program = read >= 2 && buffer[0] == (byte) 'M' && buffer[1] == (byte) 'Z';
                    if (!program && !need.Hash)
                    {
                        whole = false;
                        break;
                    }
                }
                sha.TransformBlock(buffer, carried, read, null, 0);
                if (!program || need.Texts.Length == 0)
                {
                    continue;
                }
                // Capital letters to small ones, in place, after the hash took the bytes as they are.
                for (var i = carried; i < carried + read; i++)
                {
                    if (buffer[i] is >= (byte) 'A' and <= (byte) 'Z')
                    {
                        buffer[i] += 32;
                    }
                }
                var length = carried + read;
                for (var t = 0; t < need.Texts.Length; t++)
                {
                    if (!found.Contains(need.Texts[t]) && (Has(buffer, length, plain[t]) || Has(buffer, length, wide[t])))
                    {
                        found.Add(need.Texts[t]);
                    }
                }
                // The end of this part goes in front of the next, so text across the join is still found.
                carried = Math.Min(over, length);
                Buffer.BlockCopy(buffer, length - carried, buffer, 0, carried);
            }
            if (whole)
            {
                sha.TransformFinalBlock(buffer, 0, 0);
                f.Hash = BitConverter.ToString(sha.Hash!).Replace("-", "").ToLowerInvariant();
                f.Whole = true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // In use, or gone: what was found before it stopped still counts.
        }
        f.Texts = found;
        f.TextsKey = need.TextsKey;
    }

    [ThreadStatic] private static byte[]? part;

    private static bool Has(byte[] hay, int length, byte[] needle)
    {
        if (needle.Length == 0 || needle.Length > length)
        {
            return false;
        }
        var last = length - needle.Length;
        for (var i = Array.IndexOf(hay, needle[0], 0, last + 1); i >= 0; i = i == last ? -1 : Array.IndexOf(hay, needle[0], i + 1, last - i))
        {
            var j = 1;
            while (j < needle.Length && hay[i + j] == needle[j])
            {
                j++;
            }
            if (j == needle.Length)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Whether text fits a pattern with * (anything) and ? (one character), whatever the case.</summary>
    public static bool Like(string pattern, string? text)
    {
        if (text is null)
        {
            return false;
        }
        int p = 0, t = 0, star = -1, mark = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length && (pattern[p] == '?' || char.ToUpperInvariant(pattern[p]) == char.ToUpperInvariant(text[t])))
            {
                p++;
                t++;
            }
            else if (p < pattern.Length && pattern[p] == '*')
            {
                star = p++;
                mark = t;
            }
            else if (star >= 0)
            {
                p = star + 1;
                t = ++mark;
            }
            else
            {
                return false;
            }
        }
        while (p < pattern.Length && pattern[p] == '*')
        {
            p++;
        }
        return p == pattern.Length;
    }

    /// <summary>
    /// Where Windows wrote down a file came from: the address a browser downloaded it from, or that it came from the
    /// internet or another computer (the mark Windows keeps beside the file). Null when there is no mark.
    /// </summary>
    public static string? Source(string path)
    {
        try
        {
            using var handle = CreateFile(path + ":Zone.Identifier", 0x80000000, 7, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                return null;
            }
            using var stream = new FileStream(handle, FileAccess.Read);
            using var reader = new StreamReader(stream);
            var text = reader.ReadToEnd();
            if (text.Length > 8192)
            {
                text = text.Substring(0, 8192);
            }
            string? Value(string key) => text.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)).Select(l => l.Substring(key.Length + 1).Trim()).FirstOrDefault(v => v.Length > 0);
            if (Value("HostUrl") is { } url && url != "about:internet")
            {
                return url;
            }
            return Value("ZoneId") switch { "3" => "the internet", "4" => "a restricted site", "1" => "another computer on the network", _ => null };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The account a file belongs to, as DOMAIN\name; null when it can't be read.</summary>
    public static string? Owner(string path)
    {
        try
        {
            var owner = new FileInfo(path).GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
            return owner is null ? null : Account(owner);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.SecurityException)
        {
            return null;
        }
    }

    private static readonly Dictionary<string, string> Accounts = new();

    /// <summary>An account's name from its SID, asked of Windows once.</summary>
    public static string Account(SecurityIdentifier sid)
    {
        lock (Accounts)
        {
            if (Accounts.TryGetValue(sid.Value, out var known))
            {
                return known;
            }
        }
        string name;
        try
        {
            name = sid.Translate(typeof(NTAccount)).Value;
        }
        catch (Exception e) when (e is IdentityNotMappedException or SystemException)
        {
            name = sid.Value; // an account Windows can't name now (its domain is out of reach)
        }
        lock (Accounts)
        {
            if (Accounts.Count > 500)
            {
                Accounts.Clear();
            }
            Accounts[sid.Value] = name;
        }
        return name;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, int share, IntPtr security, int creation, int flags, IntPtr template);
}
