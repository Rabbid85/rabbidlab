using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace RabbidLab.Server;

/// <summary>reaches shares, print servers and SYSVOL as another account</summary>
[SupportedOSPlatform("windows")]
public static class NetworkLogon
{
    // LOGON32_LOGON_NEW_CREDENTIALS, only used for connections out
    private const int NewCredentials = 9;
    private const int WinNt50 = 3;

    /// <summary>takes DOMAIN\user, user@domain or just a name, refused is what to say when Windows won't have it</summary>
    public static T Run<T>(string username, string password, Func<T> work, string refused)
    {
        var slash = username.IndexOf('\\');
        var domain = slash > 0 ? username[..slash] : null;
        var user = slash > 0 ? username[(slash + 1)..] : username;
        if (!LogonUser(user, domain, password, NewCredentials, WinNt50, out var token))
        {
            throw new ToolProblem(refused);
        }

        using (token)
        {
            return WindowsIdentity.RunImpersonated(token, work);
        }
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "LogonUserW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LogonUser(
        string user,
        string? domain,
        string password,
        int type,
        int provider,
        out SafeAccessTokenHandle token);
}
