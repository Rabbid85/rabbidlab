using System.Net;
using System.Net.Sockets;
using System.Text;

namespace RabbidLab.Tests;

/// <summary>a vCenter or a host on loopback, with two hosts, a datastore and three machines</summary>
internal sealed class FakeVSphere : IDisposable
{
    private const string WrongPassword =
        "<soapenv:Fault><faultcode>ServerFaultCode</faultcode>"
            + "<faultstring>Cannot complete login due to an incorrect user name or password.</faultstring>"
            + "<detail><InvalidLoginFault xmlns=\"urn:vim25\" xsi:type=\"InvalidLogin\"></InvalidLoginFault></detail></soapenv:Fault>";

    private const string Alarms =
        "<objects><obj type=\"Folder\">group-d1</obj><propSet><name>triggeredAlarmState</name>"
            + "<val xsi:type=\"ArrayOfAlarmState\"><AlarmState><key>alarm-1</key><overallStatus>yellow</overallStatus>"
            + "</AlarmState></val></propSet></objects>";

    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stop = new();

    public FakeVSphere(bool refuseLogin = false, bool isVCenter = true)
    {
        listener.Start();
        Port = ((IPEndPoint) listener.LocalEndpoint).Port;
        _ = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                using var client = await listener.AcceptTcpClientAsync(stop.Token);
                try
                {
                    await Serve(client.GetStream(), refuseLogin, isVCenter);
                }
                catch (IOException)
                {
                    // dropped without a request, the next one is served
                }
            }
        });
    }

    public int Port { get; }

    public void Dispose()
    {
        stop.Cancel();
        listener.Stop();
    }

    private static async Task Serve(NetworkStream stream, bool refuseLogin, bool isVCenter)
    {
        var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
        if (string.IsNullOrEmpty(await reader.ReadLineAsync()))
        {
            return;
        }

        var length = 0;
        for (var line = await reader.ReadLineAsync(); !string.IsNullOrEmpty(line); line = await reader.ReadLineAsync())
        {
            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
            {
                length = int.Parse(line[15..].Trim());
            }
        }

        var buffer = new char[length];
        var read = 0;
        while (read < length && await reader.ReadAsync(buffer.AsMemory(read)) is var count and > 0)
        {
            read += count;
        }

        var (code, body) = Answer(new string(buffer, 0, read), refuseLogin, isVCenter);
        var bytes = Encoding.UTF8.GetBytes(body);
        await stream.WriteAsync(Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {code}\r\nContent-Type: text/xml; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n"));
        await stream.WriteAsync(bytes);
    }

    private static (string Code, string Body) Answer(string request, bool refuseLogin, bool isVCenter) =>
        refuseLogin && Has(request, "<urn:Login>")
            ? ("500 Internal Server Error", Envelope(WrongPassword))
            : ("200 OK", Envelope(Reply(request, isVCenter)));

    private static string Reply(string request, bool isVCenter)
    {
        if (Has(request, "RetrieveServiceContent"))
        {
            return ServiceContent(isVCenter);
        }

        if (Has(request, "<urn:Login>"))
        {
            return "<LoginResponse xmlns=\"urn:vim25\"><returnval><userName>monitor</userName></returnval></LoginResponse>";
        }

        if (Has(request, "CreateContainerView"))
        {
            var view = Has(request, "HostSystem") ? "hosts" : "stores";
            return "<CreateContainerViewResponse xmlns=\"urn:vim25\">"
                + $"<returnval type=\"ContainerView\">session[1]{view}</returnval></CreateContainerViewResponse>";
        }

        if (Has(request, "<urn:type>HostSystem</urn:type>"))
        {
            return Properties((isVCenter ? "<token>page-2</token>" : "") + FirstHost());
        }

        if (Has(request, "<urn:token>page-2</urn:token>"))
        {
            return "<ContinueRetrievePropertiesExResponse xmlns=\"urn:vim25\"><returnval>"
                + $"{SecondHost()}</returnval></ContinueRetrievePropertiesExResponse>";
        }

        if (Has(request, "<urn:type>Datastore</urn:type>"))
        {
            return Properties(Datastore());
        }

        if (Has(request, "<urn:type>VirtualMachine</urn:type>"))
        {
            return Properties(
                Machine("DC01", "poweredOn", "false")
                    + Machine("old-dc", "poweredOff", "false")
                    + Machine("golden", "poweredOff", "true"));
        }

        return Has(request, "triggeredAlarmState") ? Properties(Alarms) : "<LogoutResponse xmlns=\"urn:vim25\"></LogoutResponse>";
    }

    private static bool Has(string request, string text) => request.Contains(text, StringComparison.Ordinal);

    private static string Envelope(string body) =>
        "<soapenv:Envelope xmlns:soapenv=\"http://schemas.xmlsoap.org/soap/envelope/\""
            + " xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">"
            + $"<soapenv:Body>{body}</soapenv:Body></soapenv:Envelope>";

    private static string Properties(string objects) =>
        $"<RetrievePropertiesExResponse xmlns=\"urn:vim25\"><returnval>{objects}</returnval></RetrievePropertiesExResponse>";

    private static string ServiceContent(bool isVCenter) =>
        "<RetrieveServiceContentResponse xmlns=\"urn:vim25\"><returnval><rootFolder type=\"Folder\">group-d1</rootFolder>"
            + "<propertyCollector type=\"PropertyCollector\">propertyCollector</propertyCollector>"
            + "<viewManager type=\"ViewManager\">ViewManager</viewManager>"
            + "<about><fullName>VMware vCenter Server 8.0.3 build-24322831</fullName>"
            + $"<apiType>{(isVCenter ? "VirtualCenter" : "HostAgent")}</apiType></about>"
            + "<sessionManager type=\"SessionManager\">SessionManager</sessionManager></returnval></RetrieveServiceContentResponse>";

    private static string FirstHost() => Thing(
        "HostSystem",
        "host-1",
        ("name", "esx01"),
        ("runtime.connectionState", "connected"),
        ("overallStatus", "green"),
        ("summary.config.product.fullName", "VMware ESXi 8.0.3 build-24022510"),
        ("summary.hardware.model", "PowerEdge R740"),
        (
            "summary.hardware.otherIdentifyingInfo",
            "<HostSystemIdentificationInfo><identifierValue>7TAG123</identifierValue></HostSystemIdentificationInfo>"),
        ("summary.hardware.memorySize", "206158430208"),
        ("summary.hardware.numCpuCores", "32"),
        ("summary.hardware.cpuMhz", "2000"),
        ("summary.quickStats.overallCpuUsage", "16000"),
        ("summary.quickStats.overallMemoryUsage", "98304"),
        ("summary.quickStats.uptime", "5529600"),
        ("config.network.vnic", "<HostVirtualNic><spec><ip><ipAddress>192.0.2.21</ipAddress></ip></spec></HostVirtualNic>"));

    private static string SecondHost() => Thing(
        "HostSystem",
        "host-2",
        ("name", "esx02"),
        ("runtime.connectionState", "notResponding"),
        ("overallStatus", "gray"));

    private static string Datastore() => Thing(
        "Datastore",
        "ds-1",
        ("name", "datastore1"),
        ("summary.capacity", "1000"),
        ("summary.freeSpace", "180"),
        ("summary.accessible", "true"),
        ("summary.type", "VMFS"),
        ("host", "<DatastoreHostMount><key>host-1</key></DatastoreHostMount>"));

    private static string Machine(string name, string power, string template) => Thing(
        "VirtualMachine",
        name,
        ("name", name),
        ("runtime.powerState", power),
        ("runtime.host", "host-1"),
        ("summary.config.template", template),
        ("summary.config.memorySizeMB", "8192"),
        ("summary.quickStats.hostMemoryUsage", "6144"),
        ("runtime.maxCpuUsage", "4000"),
        ("summary.quickStats.overallCpuUsage", "160"));

    private static string Thing(string type, string id, params (string Name, string Value)[] properties)
    {
        var sets = properties.Select(property => $"<propSet><name>{property.Name}</name><val>{property.Value}</val></propSet>");
        return $"<objects><obj type=\"{type}\">{id}</obj>{string.Concat(sets)}</objects>";
    }
}
