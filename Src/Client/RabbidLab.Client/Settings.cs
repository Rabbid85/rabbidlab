using System;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace RabbidLab.Client;

/// <summary>where the server is: Group Policy first, then what the installer or the Connect window saved</summary>
internal sealed class Settings
{
    public const string PolicyKey = @"SOFTWARE\Policies\Rabbid Lab\Client";
    public const string InstalledKey = @"SOFTWARE\Rabbid Lab\Client";

    public const string PlainNote =
        "This computer is set to a server address that starts with http://. The client connects only over https://. Connect it again with the server's https:// address.";

    /// <summary>@address@port@key fingerprint in the name of the installer, the server writes it in ClientFiles.DownloadName</summary>
    public const string Named = @"@([A-Za-z0-9.-]{1,253})@(\d{1,5})(?:@([0-9A-Fa-f]{64}))?(?=[ .(\[]|$)";

    private const string ServerValue = "Server";
    private const string FingerprintValue = "CertificateFingerprint";

    // "server key", for a Group Policy server that isn't the installer's
    private const string PolicyServerValue = "PolicyServerKey";

    // the registry value this server's key goes in, null when only Group Policy may set it
    private string? pinValue;

    /// <summary>such as https://rabbidlab.example.com:8420, no slash at the end</summary>
    public string? Server { get; private set; }

    /// <summary>the address when it isn't https. Nothing is sent to it, and Server is null</summary>
    public string? Plain { get; private set; }

    /// <summary>when it's set, only this certificate or key is accepted</summary>
    public string? Fingerprint { get; private set; }

    /// <summary>null when Group Policy doesn't set one</summary>
    public string? PolicyServer { get; private set; }

    /// <summary>if the server may change this computer's Windows accounts</summary>
    public bool AccountChanges { get; private set; } = true;

    /// <summary>if the server may run scripts and change things here</summary>
    public bool Scripts { get; private set; } = true;

    /// <summary>no tray icon and no messages, only Group Policy can ask for that</summary>
    public bool Quiet { get; private set; }

    public static bool Https(string server) => server.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    public static Settings Read()
    {
        var settings = new Settings();
        string? policyFingerprint = null;
        using (var policy = MachineKey.Open(PolicyKey))
        {
            if (policy is not null)
            {
                settings.PolicyServer = ServerIn(policy);
                settings.AccountChanges = policy.GetValue("AllowAccountChanges") is not 0;
                settings.Scripts = policy.GetValue("AllowScripts") is not 0;
                settings.Quiet = policy.GetValue("Quiet") is int quiet && quiet != 0;
                policyFingerprint = CleanFingerprint(Text(policy, FingerprintValue));
            }
        }

        string? installedServer = null;
        string? installedFingerprint = null;
        string? policyServerKey = null;
        using (var installed = MachineKey.Open(InstalledKey))
        {
            if (installed is not null)
            {
                installedServer = ServerIn(installed);
                installedFingerprint = CleanFingerprint(Text(installed, FingerprintValue));
                policyServerKey = Text(installed, PolicyServerValue);
            }
        }

#if DEBUG
        // a debug build being checked must never end up talking to the real server
        var isTryingOut = installedServer is null;
        if (Environment.GetEnvironmentVariable("RABBIDLAB_SERVER") is { Length: > 0 } trying)
        {
            isTryingOut = true;
            settings.PolicyServer = null;
            policyFingerprint = null;
            installedServer = trying.TrimEnd('/');
            installedFingerprint = CleanFingerprint(Environment.GetEnvironmentVariable("RABBIDLAB_FINGERPRINT"));
        }
#endif

        settings.Server = settings.PolicyServer ?? installedServer;

        // the installer's fingerprint is only for the installer's server
        var isInstalledServer = settings.PolicyServer is null || IsSame(settings.PolicyServer, installedServer);
        if (policyFingerprint is not null)
        {
            settings.Fingerprint = policyFingerprint;
        }
        else if (isInstalledServer)
        {
            settings.Fingerprint = installedFingerprint;
            settings.pinValue = FingerprintValue;
        }
        else
        {
            settings.Fingerprint = KeptKey(policyServerKey, settings.PolicyServer!);
            settings.pinValue = PolicyServerValue;
        }

#if DEBUG
        if (isTryingOut && settings.PolicyServer is null)
        {
            settings.pinValue = null;
        }
#endif

        if (settings.Server is not null && !Https(settings.Server))
        {
            settings.Plain = settings.Server;
            settings.Server = null;
        }

        return settings;
    }

    /// <summary>
    /// pins the key after a check-in got through, true when that changed something.
    /// With nothing pinned yet it has to be the server's own, or a proxy in front of it gets pinned
    /// </summary>
    public bool KeepKey(string? key, string? serversOwn)
    {
        if (key is null || IsSame(key, Fingerprint))
        {
            return false;
        }

        if (Fingerprint is null && !IsSame(key, serversOwn))
        {
            return false;
        }

        return Repin(key);
    }

    /// <summary>swaps in another key, false when it isn't ours to set</summary>
    public bool Repin(string key)
    {
        if (pinValue is null || Server is null)
        {
            return false;
        }

        try
        {
            using var installed = MachineKey.Open(InstalledKey, isWritable: true);
            if (installed is null)
            {
                return false;
            }

            installed.SetValue(pinValue, pinValue == PolicyServerValue ? $"{Server} {key}" : key);
            return true;
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            // not the service, that one does it at its next check-in
            return false;
        }
    }

    // only counts when it was kept for this same address
    private static string? KeptKey(string? kept, string server)
    {
        var parts = kept?.Split(' ');
        return parts is { Length: 2 } && IsSame(parts[0], server) ? CleanFingerprint(parts[1]) : null;
    }

    /// <summary>the server and fingerprint an installer's file name has, or null</summary>
    public static (string Server, string? Fingerprint)? FromName(string? package)
    {
        if (package is null)
        {
            return null;
        }

        var name = package.Substring(package.LastIndexOfAny(new[] { '\\', '/' }) + 1);
        var match = Regex.Match(name, Named);
        if (!match.Success)
        {
            return null;
        }

        var host = match.Groups[1].Value.ToLowerInvariant();
        var isPort = int.TryParse(match.Groups[2].Value, out var port) && port is >= 1 and <= 65535;
        if (!isPort || Uri.CheckHostName(host) == UriHostNameType.Unknown)
        {
            return null;
        }

        var server = port == 443 ? $"https://{host}" : $"https://{host}:{port}";
        var fingerprint = match.Groups[3].Success ? match.Groups[3].Value.ToUpperInvariant() : null;
        return (server, fingerprint);
    }

    /// <summary>takes the server from the installer's file name, but never on a computer that has one. True when it did</summary>
    public static bool Adopt()
    {
        try
        {
            using var installed = MachineKey.Open(InstalledKey, isWritable: true);
            if (installed?.GetValue("Package") is not string package)
            {
                return false;
            }

            // read once
            installed.DeleteValue("Package", throwOnMissingValue: false);

            using var policy = MachineKey.Open(PolicyKey);
            var hasServer = Text(installed, ServerValue) is not null || (policy is not null && Text(policy, ServerValue) is not null);
            if (hasServer || FromName(package) is not { } named)
            {
                return false;
            }

            installed.SetValue(ServerValue, named.Server);
            installed.SetValue(FingerprintValue, named.Fingerprint ?? "");
            return true;
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            // not the service
            return false;
        }
    }

    /// <summary>64 capitals and digits however it was typed, null when there's nothing</summary>
    public static string? CleanFingerprint(string? value)
    {
        var clean = value?.Replace(":", "").Replace(" ", "").Trim().ToUpperInvariant();
        return string.IsNullOrEmpty(clean) ? null : clean;
    }

    private static string? ServerIn(RegistryKey key) => Text(key, ServerValue)?.TrimEnd('/');

    private static string? Text(RegistryKey key, string name) =>
        key.GetValue(name) is string text && text.Trim().Length > 0 ? text.Trim() : null;

    private static bool IsSame(string? one, string? other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
}
