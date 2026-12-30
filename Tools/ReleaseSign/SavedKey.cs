using System.Security.Cryptography;
using System.Text;
using RabbidLab.Updater;

namespace RabbidLab.ReleaseSign;

/// <summary>the release key on this PC, encrypted for the Windows account. A copy of the file is no use anywhere else</summary>
internal static class SavedKey
{
    // changing this makes every saved key unreadable
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Rabbid Lab release signing key");

    private static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RabbidLab");

    public static string File { get; } = Path.Combine(Folder, "release-signing.key");

    public static bool Exists => System.IO.File.Exists(File);

    public static RSA Load()
    {
        if (!Exists)
        {
            throw new InvalidOperationException(
                $"There is no release key at {File}. Restore it from its backup with 'ReleaseSign import <file>'.");
        }

        var plain = ProtectedData.Unprotect(System.IO.File.ReadAllBytes(File), Entropy, DataProtectionScope.CurrentUser);
        var key = RSA.Create();
        key.ImportPkcs8PrivateKey(plain, out _);
        CryptographicOperations.ZeroMemory(plain);
        return key;
    }

    public static void Save(RSA key)
    {
        Directory.CreateDirectory(Folder);
        var plain = key.ExportPkcs8PrivateKey();
        System.IO.File.WriteAllBytes(File, ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser));
        CryptographicOperations.ZeroMemory(plain);
    }

    /// <summary>is it the one Rabbid Lab and Setup have built in</summary>
    public static bool IsTrusted(RSA key)
    {
        using var builtIn = RSA.Create();
        builtIn.ImportFromPem(Release.ReleaseKey);
        return builtIn.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(key.ExportSubjectPublicKeyInfo());
    }
}
