// signs releases. GitHub only has the files, installs refuse what this key did not sign (Release.cs, SetupUpdate.cs)
//
//   ReleaseSign init                                              makes the key, once
//   ReleaseSign public                                            prints the public key, that's the one to build in
//   ReleaseSign sign <installer> <version> [product]              prints the signature
//   ReleaseSign verify <installer> <version> <signature> [product]   asks the key that is built in, not the one on this PC
//   ReleaseSign export <file>                                     writes a backup of the key with a passphrase on it
//   ReleaseSign import <file>                                     restores it, or checks the backup when the key is still here
//
// product is "Rabbid Lab", or "Rabbid Lab Dev" for a dev build
using System.Security.Cryptography;
using System.Text;
using RabbidLab.ReleaseSign;
using RabbidLab.Updater;

const string Usage = "Usage: ReleaseSign init | public | sign <installer> <version> [product] | " +
    "verify <installer> <version> <signature> [product] | export <file> | import <file>";

try
{
    switch (args)
    {
        case ["init", .. var rest]:
            return Init(rest);
        case ["public", ..]:
            return Public();
        case ["sign", var installer, var version]:
            return Sign(installer, version);
        case ["sign", var installer, var version, var product]:
            return Sign(installer, version, product);
        case ["verify", var installer, var version, var signature]:
            return Verify(installer, version, signature);
        case ["verify", var installer, var version, var signature, var product]:
            return Verify(installer, version, signature, product);
        case ["export", var backup]:
            return Export(backup);
        case ["import", var backup]:
            return Import(backup);
        default:
            Console.Error.WriteLine(Usage);
            return 2;
    }
}
catch (Exception e) when (e is CryptographicException or IOException or InvalidOperationException)
{
    return Refuse(e.Message);
}

static int Refuse(string why)
{
    Console.Error.WriteLine(why);
    return 1;
}

static int Init(string[] rest)
{
    if (SavedKey.Exists)
    {
        return Refuse($"A release key already exists at {SavedKey.File}. It is not replaced: installs trust only that key.");
    }

    // nothing that's installed trusts a new key, none of them would ever update again
    if (rest is not ["--replace-trusted-key", ..])
    {
        return Refuse(
            "Rabbid Lab already trusts a release key. On a new PC, restore it with 'ReleaseSign import <file>'. " +
            "To start over with a new key (every install must then be reinstalled by hand), run 'ReleaseSign init --replace-trusted-key' " +
            "and build the public key it prints into Release.cs and SetupUpdate.cs.");
    }

    using var key = RSA.Create(3072);
    SavedKey.Save(key);
    Console.WriteLine($"Created the release key at {SavedKey.File} (encrypted for this Windows account). Public key:");
    Print(key);
    return 0;
}

static int Public()
{
    using var key = SavedKey.Load();
    Print(key);
    return 0;
}

// Release.cs has the first form, SetupUpdate.cs the second
static void Print(RSA key)
{
    Console.WriteLine(key.ExportSubjectPublicKeyInfoPem());
    Console.WriteLine(key.ToXmlString(includePrivateParameters: false));
}

static int Sign(string installer, string version, string product = "Rabbid Lab")
{
    using var key = SavedKey.Load();
    var message = Release.Message(version, HashOf(installer), new FileInfo(installer).Length, product);
    var signature = key.SignData(message, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    Console.WriteLine(Convert.ToBase64String(signature));
    return 0;
}

static int Verify(string installer, string version, string signature, string product = "Rabbid Lab")
{
    var size = new FileInfo(installer).Length;
    var isValid = Release.Verify(Release.ReleaseKey, version, HashOf(installer), size, signature, product);
    Console.WriteLine(isValid ? "The signature is valid." : "The signature is NOT valid.");
    return isValid ? 0 : 1;
}

static string HashOf(string installer)
{
    using var file = File.OpenRead(installer);
    return Convert.ToHexString(SHA256.HashData(file));
}

static int Export(string backup)
{
    using var key = SavedKey.Load();
    var passphrase = Passphrase.ForNewBackup();
    if (passphrase.Length < Passphrase.Shortest)
    {
        return Refuse($"Use a passphrase of at least {Passphrase.Shortest} characters. Nothing was written.");
    }

    var encryption = new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, iterationCount: 600_000);
    File.WriteAllText(backup, key.ExportEncryptedPkcs8PrivateKeyPem(passphrase, encryption));
    Console.WriteLine($"Wrote an encrypted backup of the release key to {backup}.");
    Console.WriteLine($"Store it offline, and the passphrase separately. To check the backup, run: ReleaseSign import {backup}");
    return 0;
}

static int Import(string backup)
{
    using var key = RSA.Create();
    try
    {
        key.ImportFromEncryptedPem(File.ReadAllText(backup), Passphrase.OfBackup());
    }
    catch (Exception e) when (e is CryptographicException or ArgumentException)
    {
        return Refuse("The passphrase is not correct, or the file is not a release key backup. Nothing was changed.");
    }

    if (!SavedKey.IsTrusted(key))
    {
        return Refuse("This backup is not the release key that Rabbid Lab trusts. Nothing was changed.");
    }

    if (SavedKey.Exists)
    {
        Console.WriteLine(
            "The backup is good: it opens with this passphrase and holds the release key that Rabbid Lab trusts. " +
            "The key on this PC was left as it is.");
        return 0;
    }

    SavedKey.Save(key);
    Console.WriteLine(
        $"Restored the release key to {SavedKey.File} (encrypted for this Windows account). Releases can be published from this PC.");
    return 0;
}
