using System.Globalization;
using System.Net;
using Lextm.SharpSnmpLib;
using Lextm.SharpSnmpLib.Messaging;
using Lextm.SharpSnmpLib.Security;

namespace RabbidLab.Server;

/// <summary>it answered, just not with what we wanted. The message goes on the page</summary>
public sealed class SnmpProblem(string message) : Exception(message);

/// <summary>one device, v2c with a community or v3 with a user</summary>
public sealed class SnmpDevice(IPEndPoint address, Login login)
{
    private const int WaitMs = 3000;
    private const string PortNamesTable = "1.3.6.1.2.1.31.1.1.1.1";
    private const string OldPortNamesTable = "1.3.6.1.2.1.2.2.1.2";
    private const string UnknownUser = "1.3.6.1.6.3.15.1.1.3";
    private const string WrongPassword = "1.3.6.1.6.3.15.1.1.5";
    private const string WrongPrivacy = "1.3.6.1.6.3.15.1.1.6";

    private ISnmpMessage? discovery;
    private IPrivacyProvider? privacy;
    private List<Variable>? ports;

    public bool IsVersion3 => login.Kind == "snmpv3";

    private OctetString Community => new(login.Password);

    private OctetString User => new(login.Username ?? "");

    public List<ISnmpData> Get(params string[] oids)
    {
        var asked = oids.Select(oid => new Variable(new ObjectIdentifier(oid))).ToList();
        var answers = IsVersion3
            ? GetVersion3(asked)
            : Messenger.Get(VersionCode.V2, address, Community, asked, WaitMs);
        return [.. answers.Select(answer => answer.Data)];
    }

    public IEnumerable<string> PortNames() => Ports().Select(port => port.Data.ToString() ?? "");

    /// <summary>its number, null when there's no port called that</summary>
    public string? FindPort(string name)
    {
        var port = Ports().Find(port => string.Equals(port.Data.ToString(), name.Trim(), StringComparison.OrdinalIgnoreCase));
        return port?.Id.ToNumerical()[^1].ToString(CultureInfo.InvariantCulture);
    }

    private IList<Variable> GetVersion3(List<Variable> asked)
    {
        Discover();
        var request = new GetRequestMessage(
            VersionCode.V3,
            Messenger.NextMessageId,
            Messenger.NextRequestId,
            User,
            OctetString.Empty,
            asked,
            privacy!,
            Messenger.MaxMessageSize,
            discovery!);
        var answer = request.GetResponse(WaitMs, address).Pdu();
        if (answer.TypeCode == SnmpType.ReportPdu)
        {
            throw new SnmpProblem(WhyRefused(answer.Variables.FirstOrDefault()?.Id.ToString() ?? ""));
        }

        var error = answer.ErrorStatus.ToInt32();
        return error == 0 ? answer.Variables : throw new SnmpProblem($"SNMP error {error}");
    }

    private static string WhyRefused(string oid)
    {
        bool Is(string reason) => oid.StartsWith(reason, StringComparison.Ordinal);

        if (Is(UnknownUser))
        {
            return "Sign-in failed: unknown SNMPv3 user";
        }
        if (Is(WrongPassword))
        {
            return "Sign-in failed: check the authentication password and type";
        }
        return Is(WrongPrivacy)
            ? "Sign-in failed: check the privacy password and type"
            : "Sign-in failed: the device rejected the SNMPv3 user";
    }

    private List<Variable> Ports()
    {
        ports ??= Walk(PortNamesTable);
        if (ports.Count == 0)
        {
            ports = Walk(OldPortNamesTable);
        }
        return ports;
    }

    private List<Variable> Walk(string table)
    {
        const int perRequest = 20;
        var found = new List<Variable>();
        var from = new ObjectIdentifier(table);
        if (!IsVersion3)
        {
            Messenger.Walk(VersionCode.V2, address, Community, from, found, WaitMs, WalkMode.WithinSubtree);
            return found;
        }

        Discover();
        Messenger.BulkWalk(
            VersionCode.V3,
            address,
            User,
            OctetString.Empty,
            from,
            found,
            WaitMs,
            perRequest,
            WalkMode.WithinSubtree,
            privacy!,
            discovery!);
        return found;
    }

    // v3 has to ask who it's talking to first
    private void Discover()
    {
        if (discovery is not null)
        {
            return;
        }

        discovery = Messenger.GetNextDiscovery(SnmpType.GetRequestPdu).GetResponse(WaitMs, address);
        var password = new OctetString(login.Password);

        // older APC cards only do SHA-1
#pragma warning disable CS0618
        IAuthenticationProvider authentication = login.Auth == "SHA-1"
            ? new SHA1AuthenticationProvider(password)
            : new SHA256AuthenticationProvider(password);
#pragma warning restore CS0618
        privacy = login.Privacy == "None"
            ? new DefaultPrivacyProvider(authentication)
            : new AESPrivacyProvider(new OctetString(login.PrivacyPassword ?? ""), authentication);
    }
}
