using System.Globalization;

namespace RabbidLab.Server;

/// <summary>
/// Changes the Default Domain Policy the way GPMC does, in SYSVOL with a new version number.
/// The domain itself is set too, or nobody sees it until the next refresh
/// </summary>
internal sealed class PasswordPolicyEdit(ILdap ldap, ISysvol sysvol, string username, string password)
{
    private const string DefaultDomainPolicy = "{31B2F340-016D-11D2-945F-00C04FB984F9}";
    private const int DefaultLockoutMinutes = 15;

    // same setting twice, once for the GPO's template and once for the domain
    private readonly Dictionary<string, string> template = [];
    private readonly List<LdapMod> changes = [];

    public async Task Set(string key, long value, CancellationToken stop)
    {
        var policyDn = $"CN={DefaultDomainPolicy},CN=Policies,CN=System,{ldap.BaseDn}";
        var policy = await ldap.Read(policyDn, ["gPCFileSysPath", "versionNumber"], stop)
            ?? throw new ToolProblem("The Default Domain Policy was not found, so the password policy cannot be changed here.");
        var folder = policy.Text("gPCFileSysPath")
            ?? throw new ToolProblem("The Default Domain Policy has no file system path (gPCFileSysPath).");
        string[] attributes = ["pwdProperties", "maxPwdAge", "minPwdAge", "lockoutDuration", "lockOutObservationWindow"];
        var domain = await ldap.Read(ldap.BaseDn, attributes, stop)
            ?? throw new ToolProblem("Could not read the domain object.");

        Prepare(key, value, domain);
        var version = await WriteFiles(folder, (int) (policy.Number("versionNumber") ?? 0), stop);
        await ldap.Modify(policyDn, [Replace("versionNumber", version)], stop);
        await ldap.Modify(ldap.BaseDn, changes, stop);
    }

    private void Prepare(string key, long value, LdapRow domain)
    {
        var properties = domain.Number("pwdProperties") ?? 0;
        switch (key)
        {
            case "length":
                Change("MinimumPasswordLength", value, "minPwdLength", value);
                break;
            case "complex":
                Change("PasswordComplexity", value, "pwdProperties", SetBit(properties, 1, value == 1));
                break;
            case "reversible":
                Change("ClearTextPassword", value, "pwdProperties", SetBit(properties, 16, value == 1));
                break;
            case "history":
                Change("PasswordHistorySize", value, "pwdHistoryLength", value);
                break;
            case "maxage":
                SetMaximumAge(value, AdInterval.ToDays(domain.Number("minPwdAge")) ?? 0);
                break;
            case "minage":
                SetMinimumAge(value, AdInterval.ToDays(domain.Number("maxPwdAge")));
                break;
            case "lockout":
                SetLockout(value, domain);
                break;
            case "duration":
                SetLockoutDuration(value, AdInterval.ToMinutes(domain.Number("lockOutObservationWindow")));
                break;
            default:
                throw new ToolProblem("This setting cannot be changed here.");
        }
    }

    private static long SetBit(long flags, long bit, bool isOn) => isOn ? flags | bit : flags & ~bit;

    private void SetMaximumAge(long days, int minimum)
    {
        if (days <= minimum)
        {
            throw new ToolProblem($"The maximum password age must be longer than the minimum password age ({PlainText.Count(minimum, "day", "days")}).");
        }

        Change("MaximumPasswordAge", days, "maxPwdAge", AdInterval.FromDays(days));
    }

    private void SetMinimumAge(long days, int? maximum)
    {
        if (maximum is not null && days >= maximum)
        {
            throw new ToolProblem($"The minimum password age must be shorter than the maximum password age ({PlainText.Count(maximum.Value, "day", "days")}).");
        }

        Change("MinimumPasswordAge", days, "minPwdAge", AdInterval.FromDays(days));
    }

    private void SetLockout(long attempts, LdapRow domain)
    {
        Change("LockoutBadCount", attempts, "lockoutThreshold", attempts);

        // a lockout that lasts 0 minutes isn't one
        if (attempts > 0 && domain.Number("lockoutDuration") is null or 0)
        {
            ChangeMinutes("LockoutDuration", "lockoutDuration", DefaultLockoutMinutes);
        }

        if (attempts > 0 && domain.Number("lockOutObservationWindow") is null or 0)
        {
            ChangeMinutes("ResetLockoutCount", "lockOutObservationWindow", DefaultLockoutMinutes);
        }
    }

    private void SetLockoutDuration(long minutes, int? window)
    {
        ChangeMinutes("LockoutDuration", "lockoutDuration", minutes);

        // AD won't have the count reset later than the lockout ends
        if (window > minutes)
        {
            ChangeMinutes("ResetLockoutCount", "lockOutObservationWindow", minutes);
        }
    }

    private void ChangeMinutes(string setting, string attribute, long minutes) =>
        Change(setting, minutes, attribute, AdInterval.FromMinutes(minutes));

    private void Change(string setting, long value, string attribute, long stored)
    {
        template[setting] = value.ToString(CultureInfo.InvariantCulture);
        changes.Add(Replace(attribute, stored));
    }

    private static LdapMod Replace(string attribute, long value) =>
        new(LdapChange.Replace, attribute, value.ToString(CultureInfo.InvariantCulture));

    // gives back the new version number
    private async Task<int> WriteFiles(string folder, int adVersion, CancellationToken stop)
    {
        var templatePath = $@"{folder}\MACHINE\Microsoft\Windows NT\SecEdit\GptTmpl.inf";
        var iniPath = $@"{folder}\GPT.INI";
        var (text, encoding) = GpoText.Decode(await sysvol.Read(templatePath, username, password, stop));
        var (ini, iniEncoding) = GpoText.Decode(await sysvol.Read(iniPath, username, password, stop));
        var (bumped, version) = GpoText.BumpGpt(ini, adVersion);
        var changed = GpoText.SetInf(text, "System Access", template);
        await sysvol.Write(templatePath, GpoText.Encode(changed, encoding), username, password, stop);
        await sysvol.Write(iniPath, GpoText.Encode(bumped, iniEncoding), username, password, stop);
        return version;
    }
}
