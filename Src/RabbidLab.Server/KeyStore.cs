using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace RabbidLab.Server;

/// <summary>signing keys by name in the Windows key store, the computer's or this user's</summary>
[SupportedOSPlatform("windows")]
public static class KeyStore
{
    private static readonly CngProvider Provider = CngProvider.MicrosoftSoftwareKeyStorageProvider;

    public static bool Exists(string name, bool isMachine) => CngKey.Exists(name, Provider, OpenOptions(isMachine));

    public static CngKey Open(string name, bool isMachine) => CngKey.Open(name, Provider, OpenOptions(isMachine));

    /// <summary>a new 3072-bit key that can't be exported, in place of whatever had the name</summary>
    public static CngKey Create(string name, bool isMachine)
    {
        if (Exists(name, isMachine))
        {
            using var stale = Open(name, isMachine);
            stale.Delete();
        }

        var options = new CngKeyCreationParameters
        {
            Provider = Provider,
            KeyCreationOptions = isMachine ? CngKeyCreationOptions.MachineKey : CngKeyCreationOptions.None,
            ExportPolicy = CngExportPolicies.None,
            KeyUsage = CngKeyUsages.Signing,
        };
        options.Parameters.Add(new CngProperty("Length", BitConverter.GetBytes(3072), CngPropertyOptions.None));
        return CngKey.Create(CngAlgorithm.Rsa, name, options);
    }

    private static CngKeyOpenOptions OpenOptions(bool isMachine) => isMachine ? CngKeyOpenOptions.MachineKey : CngKeyOpenOptions.None;
}
