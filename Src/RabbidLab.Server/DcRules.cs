namespace RabbidLab.Server;

/// <summary>what a raw value means, and whether it's as recommended. null is not set</summary>
public static class DcRules
{
    private static readonly (int Bit, string Name)[] EncryptionTypes =
        [(0x1 | 0x2, "DES"), (0x4, "RC4"), (0x8, "AES128"), (0x10, "AES256")];

    private const int WeakTypes = 0x7;
    private const int StrongTypes = 0x18;

    public static DcValue SmbSigning(bool isRequired) =>
        isRequired ? new DcValue("Required", true) : new DcValue("Not required", false);

    public static DcValue Smb1(bool didAnswer) => didAnswer ? new DcValue("Enabled", false) : new DcValue("Disabled", true);

    public static DcValue LdapSigning(object? value) => Number(value) switch
    {
        2 => new DcValue("Require signing", true),
        0 => new DcValue("Off", false),
        1 => new DcValue("None", false),
        _ => new DcValue("None (not set)", false),
    };

    public static DcValue ChannelBinding(object? value) => Number(value) switch
    {
        2 => new DcValue("Always", true),
        1 => new DcValue("When supported", false),
        0 => new DcValue("Never", false),
        _ => new DcValue("Never (not set)", false),
    };

    public static DcValue LmLevel(object? value) =>
        Number(value) is { } level ? new DcValue($"Level {level}", level >= 5) : new DcValue("Level 3 (not set)", false);

    public static DcValue Spooler(bool isRunning, object? start)
    {
        if (isRunning)
        {
            return new DcValue("Running", false);
        }
        return Number(start) switch
        {
            4 => new DcValue("Disabled", true),
            2 => new DcValue("Stopped, starts with Windows", false),
            _ => new DcValue("Stopped", true),
        };
    }

    public static DcValue Tls(object? tls10, object? tls11)
    {
        // only a 0 turns it off
        var is10On = Number(tls10) is not 0;
        var is11On = Number(tls11) is not 0;
        var words = (is10On, is11On) switch
        {
            (false, false) => "Disabled",
            (true, false) => "TLS 1.0 enabled",
            (false, true) => "TLS 1.1 enabled",
            _ when tls10 is null && tls11 is null => "Enabled (not set)",
            _ => "Enabled",
        };
        return new DcValue(words, !is10On && !is11On);
    }

    public static DcValue Kerberos(object? value)
    {
        if (Number(value) is not { } types)
        {
            return new DcValue("RC4, AES128, AES256 (not set)", false);
        }

        var names = EncryptionTypes.Where(type => (types & type.Bit) != 0).Select(type => type.Name).ToList();
        var isStrong = (types & WeakTypes) == 0 && (types & StrongTypes) != 0;
        return new DcValue(names.Count == 0 ? "None" : string.Join(", ", names), isStrong);
    }

    /// <summary>LAPS for the restore mode password of a DC</summary>
    public static DcValue Laps(object? backupDirectory, object? dsrm)
    {
        if (Number(backupDirectory) != 2)
        {
            return new DcValue("Not configured", false);
        }
        return Number(dsrm) == 1 ? new DcValue("Configured", true) : new DcValue("Backs up to AD, not for DSRM", false);
    }

    /// <summary>LAPS on a server or PC, the old Microsoft LAPS counts too</summary>
    public static DcValue MemberLaps(object? backupDirectory, object? legacy) => Number(backupDirectory) switch
    {
        2 => new DcValue("Backs up to Active Directory", true),
        1 => new DcValue("Backs up to Microsoft Entra ID", true),
        _ when Number(legacy) == 1 => new DcValue("Legacy Microsoft LAPS", true),
        _ => new DcValue("Not configured", false),
    };

    public static DcValue Llmnr(object? value)
    {
        if (Number(value) == 0)
        {
            return new DcValue("Disabled", true);
        }
        return new DcValue(value is null ? "Enabled (not set)" : "Enabled", false);
    }

    private static int? Number(object? value) => value switch
    {
        int number => number,
        long number => (int) number,
        string text when int.TryParse(text, out var number) => number,
        _ => null,
    };
}
