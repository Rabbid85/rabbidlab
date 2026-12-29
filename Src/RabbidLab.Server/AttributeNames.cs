namespace RabbidLab.Server;

/// <summary>AD attributes that need special care</summary>
internal static class AttributeNames
{
    /// <summary>never sent to a page, not even to an admin</summary>
    public static readonly HashSet<string> Secrets = new(StringComparer.OrdinalIgnoreCase)
    {
        "unicodePwd",
        "dBCSPwd",
        "lmPwdHistory",
        "ntPwdHistory",
        "supplementalCredentials",
        "userPassword",
        "unixUserPassword",
        "ms-Mcs-AdmPwd",
        "msLAPS-Password",
        "msLAPS-EncryptedPassword",
        "msLAPS-EncryptedPasswordHistory",
        "msLAPS-EncryptedDSRMPassword",
        "msLAPS-EncryptedDSRMPasswordHistory",
        "msFVE-RecoveryPassword",
        "msFVE-KeyPackage",
        "msTPM-OwnerInformation",
        "msTPM-TpmInformationForComputer",
        "msDS-ManagedPassword",
        "trustAuthIncoming",
        "trustAuthOutgoing",
        "currentValue",
        "priorValue",
    };

    /// <summary>times kept as a big number, counted from 1601</summary>
    public static readonly HashSet<string> FileTimes = new(StringComparer.OrdinalIgnoreCase)
    {
        "pwdLastSet",
        "lastLogon",
        "lastLogonTimestamp",
        "badPasswordTime",
        "accountExpires",
        "lockoutTime",
        "lastLogoff",
        "msDS-LastSuccessfulInteractiveLogonTime",
        "msDS-LastFailedInteractiveLogonTime",
        "ms-Mcs-AdmPwdExpirationTime",
        "msLAPS-PasswordExpirationTime",
        "creationTime",
        "msDS-UserPasswordExpiryTimeComputed",
    };

    /// <summary>these change by themselves all day, the audit would be nothing else</summary>
    public static readonly HashSet<string> Noise = new(StringComparer.OrdinalIgnoreCase)
    {
        "lastLogonTimestamp",
        "dSCorePropagationData",
        "msDS-LastSuccessfulInteractiveLogonTime",
        "msDS-LastFailedInteractiveLogonTime",
        "msDS-FailedInteractiveLogonCount",
        "msDS-FailedInteractiveLogonCountAtLastSuccessfulLogon",
        "logonCount",
        "badPwdCount",
        "badPasswordTime",
        "lastLogon",
        "msDS-KeyCredentialLink",
        "msDS-SupportedEncryptionTypes",
    };

    /// <summary>all of these change together when a password does</summary>
    public static readonly HashSet<string> Passwords = new(StringComparer.OrdinalIgnoreCase)
    {
        "unicodePwd",
        "dBCSPwd",
        "lmPwdHistory",
        "ntPwdHistory",
        "supplementalCredentials",
        "pwdLastSet",
    };
}
