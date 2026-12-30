using System.Globalization;
using System.Security;
using System.Text;
using System.Xml.Linq;

namespace RabbidLab.Server;

/// <summary>vsphere said no. Code is such as InvalidLogin</summary>
public sealed class VSphereFault(string code, string message) : Exception(message)
{
    public string Code => code;
}

/// <summary>a host, a VM or a datastore with the properties we asked for</summary>
public sealed class VSphereItem(string id, Dictionary<string, XElement> values)
{
    /// <summary>such as host-12, that is how they point at each other</summary>
    public string Id => id;

    public string Name => Text("name") ?? "Unnamed";

    public string? Text(string property) => values.GetValueOrDefault(property)?.Value;

    public double? Number(string property) =>
        double.TryParse(Text(property), CultureInfo.InvariantCulture, out var number) ? number : null;

    /// <summary>every value with this name anywhere in a property that is a list</summary>
    public List<string> All(string property, string name)
    {
        var found = values.GetValueOrDefault(property)?.Descendants().Where(value => value.Name.LocalName == name);
        return found?.Select(value => value.Value).ToList() ?? [];
    }
}

/// <summary>the few vsphere calls we need, still SOAP in this day and age</summary>
public sealed class VSphere
{
    private static readonly XNamespace Vim = "urn:vim25";
    private readonly HttpClient http;
    private readonly string address;
    private readonly string collector;
    private readonly string sessions;
    private readonly string views;
    private readonly string root;

    private VSphere(HttpClient http, string address, XDocument content)
    {
        this.http = http;
        this.address = address;
        collector = First(content, "propertyCollector");
        sessions = First(content, "sessionManager");
        views = First(content, "viewManager");
        root = First(content, "rootFolder");
        Product = content.Descendants(Vim + "about").Elements(Vim + "fullName").FirstOrDefault()?.Value ?? "vSphere";
        IsVCenter = content.Descendants(Vim + "apiType").FirstOrDefault()?.Value == "VirtualCenter";
    }

    public string Product { get; }

    /// <summary>false for a single ESXi host</summary>
    public bool IsVCenter { get; }

    public static async Task<VSphere> Connect(HttpClient http, string address, CancellationToken stop)
    {
        const string body = """
            <urn:RetrieveServiceContent>
              <urn:_this type="ServiceInstance">ServiceInstance</urn:_this>
            </urn:RetrieveServiceContent>
            """;
        return new VSphere(http, address, await Call(http, address, body, stop));
    }

    public Task SignIn(Login login, CancellationToken stop) => Call($"""
        <urn:Login>
          <urn:_this type="SessionManager">{Escape(sessions)}</urn:_this>
          <urn:userName>{Escape(login.Username)}</urn:userName>
          <urn:password>{Escape(login.Password)}</urn:password>
        </urn:Login>
        """, stop);

    public Task SignOut() => Call($"""
        <urn:Logout>
          <urn:_this type="SessionManager">{Escape(sessions)}</urn:_this>
        </urn:Logout>
        """, CancellationToken.None);

    /// <summary>everything of a type, with the properties you ask for</summary>
    public async Task<List<VSphereItem>> List(string type, string[] properties, CancellationToken stop)
    {
        var made = await Call($"""
            <urn:CreateContainerView>
              <urn:_this type="ViewManager">{Escape(views)}</urn:_this>
              <urn:container type="Folder">{Escape(root)}</urn:container>
              <urn:type>{type}</urn:type>
              <urn:recursive>true</urn:recursive>
            </urn:CreateContainerView>
            """, stop);
        var view = First(made, "returnval");
        var paths = string.Concat(properties.Select(property => $"<urn:pathSet>{property}</urn:pathSet>"));
        var answer = await Call($"""
            <urn:RetrievePropertiesEx>
              <urn:_this type="PropertyCollector">{Escape(collector)}</urn:_this>
              <urn:specSet>
                <urn:propSet>
                  <urn:type>{type}</urn:type>
                  {paths}
                </urn:propSet>
                <urn:objectSet>
                  <urn:obj type="ContainerView">{Escape(view)}</urn:obj>
                  <urn:skip>true</urn:skip>
                  <urn:selectSet xsi:type="urn:TraversalSpec">
                    <urn:name>view</urn:name>
                    <urn:type>ContainerView</urn:type>
                    <urn:path>view</urn:path>
                    <urn:skip>false</urn:skip>
                  </urn:selectSet>
                </urn:objectSet>
              </urn:specSet>
              <urn:options/>
            </urn:RetrievePropertiesEx>
            """, stop);

        var found = ReadObjects(answer);

        // a big vcenter hands them out in pages
        while (answer.Descendants(Vim + "token").FirstOrDefault()?.Value is { Length: > 0 } token)
        {
            answer = await Call($"""
                <urn:ContinueRetrievePropertiesEx>
                  <urn:_this type="PropertyCollector">{Escape(collector)}</urn:_this>
                  <urn:token>{Escape(token)}</urn:token>
                </urn:ContinueRetrievePropertiesEx>
                """, stop);
            found.AddRange(ReadObjects(answer));
        }
        return found;
    }

    /// <summary>red or yellow for every alarm that's going off</summary>
    public async Task<List<string>> AlarmColors(CancellationToken stop)
    {
        var answer = await Call($"""
            <urn:RetrievePropertiesEx>
              <urn:_this type="PropertyCollector">{Escape(collector)}</urn:_this>
              <urn:specSet>
                <urn:propSet>
                  <urn:type>Folder</urn:type>
                  <urn:pathSet>triggeredAlarmState</urn:pathSet>
                </urn:propSet>
                <urn:objectSet>
                  <urn:obj type="Folder">{Escape(root)}</urn:obj>
                </urn:objectSet>
              </urn:specSet>
              <urn:options/>
            </urn:RetrievePropertiesEx>
            """, stop);
        return [.. answer.Descendants(Vim + "overallStatus").Select(status => status.Value)];
    }

    private static List<VSphereItem> ReadObjects(XDocument answer) =>
    [
        .. answer.Descendants(Vim + "objects").Select(item => new VSphereItem(
            item.Element(Vim + "obj")?.Value ?? "",
            item.Elements(Vim + "propSet")
                .Where(property => property.Element(Vim + "name") is not null && property.Element(Vim + "val") is not null)
                .ToDictionary(property => property.Element(Vim + "name")!.Value, property => property.Element(Vim + "val")!))),
    ];

    private static string First(XDocument document, string name) =>
        document.Descendants(Vim + name).FirstOrDefault()?.Value ?? "";

    private static string Escape(string? text) => SecurityElement.Escape(text ?? "");

    private Task<XDocument> Call(string body, CancellationToken stop) => Call(http, address, body, stop);

    private static async Task<XDocument> Call(HttpClient http, string address, string body, CancellationToken stop)
    {
        var envelope = $"""
            <soapenv:Envelope xmlns:soapenv="http://schemas.xmlsoap.org/soap/envelope/" xmlns:urn="urn:vim25"
                xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
              <soapenv:Body>{body}</soapenv:Body>
            </soapenv:Envelope>
            """;
        using var request = new HttpRequestMessage(HttpMethod.Post, address);
        request.Content = new StringContent(envelope, Encoding.UTF8, "text/xml");
        request.Headers.Add("SOAPAction", "urn:vim25/6.7");
        using var response = await http.SendAsync(request, stop);
        var text = await response.Content.ReadAsStringAsync(stop);
        var document = text.TrimStart().StartsWith('<') ? XDocument.Parse(text) : null;

        // faults come as a 500, so look for one first
        if (document?.Descendants().FirstOrDefault(element => element.Name.LocalName == "Fault") is { } fault)
        {
            throw ReadFault(fault);
        }
        if (!response.IsSuccessStatusCode || document is null)
        {
            throw new HttpRequestException($"HTTP {(int) response.StatusCode}", null, response.StatusCode);
        }
        return document;
    }

    private static VSphereFault ReadFault(XElement fault)
    {
        var detail = fault.Descendants().FirstOrDefault(element => element.Parent?.Name.LocalName == "detail");
        var message = fault.Descendants().FirstOrDefault(element => element.Name.LocalName == "faultstring");
        var code = detail?.Name.LocalName.Replace("Fault", "", StringComparison.Ordinal) ?? "";
        return new VSphereFault(code, message?.Value ?? "a fault");
    }
}
