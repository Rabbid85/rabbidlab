using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace RabbidLab.Server;

/// <summary>Runs work over the network as another account (the service account, or an admin's login). Windows uses the credentials for outbound connections only (shares, print servers, SYSVOL), not locally. The only place Rabbid Lab does this.</summary>
[SupportedOSPlatform("windows")]
public static class NetworkLogon
{
    /// <summary>Runs work as username (DOMAIN\user, user@domain or a bare name). refused: the message if Windows rejects the login.</summary>
    public static T Run<T>(string username, string password, Func<T> work, string refused)
    {
        var at = username.IndexOf('\\');
        var (user, domain) = at > 0 ? (username[(at + 1)..], username[..at]) : (username, (string?) null);
        if (!LogonUser(user, domain, password, NewCredentials, WinNt50, out var token))
        {
            throw new ToolProblem(refused);
        }
        using (token)
        {
            return WindowsIdentity.RunImpersonated(token, work);
        }
    }

    private const int NewCredentials = 9; // LOGON32_LOGON_NEW_CREDENTIALS: the login is used for connections out, not here
    private const int WinNt50 = 3;

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "LogonUserW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LogonUser(string user, string? domain, string password, int type, int provider, out SafeAccessTokenHandle token);
}
