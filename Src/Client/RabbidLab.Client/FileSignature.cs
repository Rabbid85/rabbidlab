using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

// the tests compile this too, and warn about Windows-only calls and the old way to read a certificate
#pragma warning disable CA1416, SYSLIB0057

namespace RabbidLab.Client;

/// <summary>the signature inside a file, the rest of the file isn't read</summary>
internal static class FileSignature
{
    /// <summary>Windows reads a script completely to find its signature, five times this in memory</summary>
    public const long LargestScript = 16L * 1024 * 1024;

    private const int ObjectFile = 1;
    // any other kind makes Windows load the whole file
    private const int OnlyEmbedded = 1 << 10;
    private const int Binary = 1 << 1;
    private const int EncodedMessage = 29;
    private const int HeaderPlace = 0x3C;

    private static readonly byte[] ProgramStart = { (byte) 'M', (byte) 'Z' };
    private static readonly byte[] ProgramHeader = { (byte) 'P', (byte) 'E', 0, 0 };
    private static readonly byte[] InstallerStart = { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 };

    /// <summary>who signed it, null for nobody. False when somebody is writing to it, so ask again later</summary>
    public static bool TryReadSigner(string path, FileStream file, out string? signer)
    {
        signer = null;
        try
        {
            if (file.Length > LargestScript && !HasSignatureApart(path, file))
            {
                return true;
            }
        }
        catch (IOException)
        {
            return false;
        }

        if (!CryptQueryObject(
            ObjectFile, path, OnlyEmbedded, Binary, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out var store, out var message, IntPtr.Zero))
        {
            // Windows says the same for a file it couldn't open
            return !IsBeingWritten(path);
        }

        try
        {
            signer = SignerIn(message);
            return true;
        }
        finally
        {
            CryptMsgClose(message);
            CertCloseStore(store, 0);
        }
    }

    private static bool IsBeingWritten(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    // programs and installers keep it in a place of its own, so their size doesn't matter
    private static bool HasSignatureApart(string path, FileStream file)
    {
        if (StartsWith(file, 0, InstallerStart))
        {
            return path.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
        }

        // a script can start with MZ too, a program has its header where that says
        if (!StartsWith(file, 0, ProgramStart) || ReadAt(file, HeaderPlace, sizeof(int)) is not { } place)
        {
            return false;
        }

        return StartsWith(file, BitConverter.ToInt32(place, 0), ProgramHeader);
    }

    private static bool StartsWith(FileStream file, int position, byte[] wanted) =>
        ReadAt(file, position, wanted.Length) is { } found && found.SequenceEqual(wanted);

    private static byte[]? ReadAt(FileStream file, int position, int length)
    {
        if (position < 0 || position > file.Length - length)
        {
            return null;
        }

        var bytes = new byte[length];
        file.Position = position;
        return file.Read(bytes, 0, length) == length ? bytes : null;
    }

    private static string? SignerIn(IntPtr message)
    {
        var size = 0;
        if (!CryptMsgGetParam(message, EncodedMessage, 0, null, ref size))
        {
            return null;
        }

        var signature = new byte[size];
        if (!CryptMsgGetParam(message, EncodedMessage, 0, signature, ref size))
        {
            return null;
        }

        try
        {
            using var certificate = new X509Certificate2(signature);
            var name = certificate.GetNameInfo(X509NameType.SimpleName, false);
            return string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        }
        catch (CryptographicException)
        {
            // a signature without a signer
            return null;
        }
    }

    [DllImport("crypt32.dll", CharSet = CharSet.Unicode)]
    private static extern bool CryptQueryObject(
        int type, string path, int content, int format, int flags, IntPtr encoding, IntPtr contentFound, IntPtr formatFound,
        out IntPtr store, out IntPtr message, IntPtr context);

    [DllImport("crypt32.dll")]
    private static extern bool CryptMsgGetParam(IntPtr message, int what, int index, byte[]? data, ref int size);

    [DllImport("crypt32.dll")]
    private static extern bool CryptMsgClose(IntPtr message);

    [DllImport("crypt32.dll")]
    private static extern bool CertCloseStore(IntPtr store, int flags);
}
