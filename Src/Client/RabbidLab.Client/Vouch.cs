using System;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace RabbidLab.Client;

/// <summary>when the server's TLS key changes, it signs a nonce with the identity we already know to prove it's the same</summary>
internal static class Vouch
{
    // modulus:exponent, base64
    private const string Value = "ServerIdentity";

    /// <summary>keeps the identity a server we trust just gave us</summary>
    public static void Keep(IdentityKey? identity)
    {
        if (identity is null || identity.Modulus.Length == 0 || identity.Exponent.Length == 0)
        {
            return;
        }

        var text = $"{identity.Modulus}:{identity.Exponent}";
        try
        {
            using var installed = MachineKey.Open(Settings.InstalledKey, isWritable: true);
            if (installed is not null && installed.GetValue(Value) as string != text)
            {
                installed.SetValue(Value, text);
            }
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            // not the service, that one keeps it at its next check-in
        }
    }

    // null before a server gave us one
    private static IdentityKey? Kept()
    {
        using var installed = MachineKey.Open(Settings.InstalledKey);
        var parts = (installed?.GetValue(Value) as string)?.Split(':');
        if (parts is not { Length: 2 } || parts[0].Length == 0 || parts[1].Length == 0)
        {
            return null;
        }

        return new IdentityKey
        {
            Modulus = parts[0],
            Exponent = parts[1],
        };
    }

    /// <summary>the fingerprint of the key the server shows now, null when it can't prove itself</summary>
    public static async Task<string?> Ask(string server, CancellationToken stop)
    {
        if (Kept() is not { } identity)
        {
            return null;
        }

        var nonce = NewNonce();
        using var api = new ServerApi(server, null, TimeSpan.FromSeconds(15), looking: true);
        VouchAnswer? answer;
        try
        {
            var request = new VouchRequest { Nonce = nonce };
            (_, answer) = await api.Post<VouchAnswer>("api/clients/vouch", request, null, stop).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException || (e is TaskCanceledException && !stop.IsCancellationRequested))
        {
            return null;
        }

        if (answer is null || api.Shown is null || answer.Modulus != identity.Modulus || answer.Exponent != identity.Exponent)
        {
            return null;
        }

        var isShown = string.Equals(answer.Tls, api.Shown, StringComparison.OrdinalIgnoreCase);
        return isShown && Pin.Vouched(identity.Modulus, identity.Exponent, nonce, answer.Tls, answer.Sig) ? api.Shown : null;
    }

    private static string NewNonce()
    {
        var bytes = new byte[32];
        using var random = RandomNumberGenerator.Create();
        random.GetBytes(bytes);
        return Convert.ToBase64String(bytes);
    }
}
