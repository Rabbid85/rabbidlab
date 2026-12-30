#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace RabbidLab.Setup;

/// <summary>what removing the server means for the computers that run its client</summary>
public static class ClientPlan
{
    /// <summary>a client unlocks itself after this many days without its server, unless the settings say otherwise</summary>
    public const int UsualDays = 30;

    /// <summary>true when a client with this server address belongs to the server on this computer</summary>
    public static bool Ours(string server, ICollection<int> ports, Func<string, bool> isHere)
    {
        return Uri.TryCreate(server, UriKind.Absolute, out var address)
            && (address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp)
            && ports.Contains(address.Port)
            && isHere(address.DnsSafeHost);
    }

    /// <summary>how many other computers are in clients.json, and after how many days they unlock (0 is never)</summary>
    public static (int Others, int Days) Others(byte[] clientsJson, string thisComputer)
    {
        if (clientsJson == null || clientsJson.Length == 0)
        {
            return (0, UsualDays);
        }

        try
        {
            var root = ReadJson(clientsJson);
            var others = root.Element("clients")?
                .Elements()
                .Count(client => !string.Equals((string) client.Element("computer"), thisComputer, StringComparison.OrdinalIgnoreCase));
            var isSet = int.TryParse((string) root.Element("unlockAfterDays"), out var days) && days >= 0;
            return (others ?? 0, isSet ? days : UsualDays);
        }
        catch (Exception e) when (e is XmlException || e is FormatException || e is InvalidOperationException)
        {
            return (0, UsualDays);
        }
    }

    /// <summary>the warning on the Remove page, null when no other computer has the client</summary>
    public static string OthersNote(int others, int days)
    {
        if (others <= 0)
        {
            return null;
        }

        var installedOn = others == 1
            ? "The Rabbid Lab client is installed on 1 other computer"
            : $"The Rabbid Lab client is installed on {others} other computers";
        var fromEach = others == 1 ? "that computer" : "each computer";
        const string script = "After this server is removed, the client can be removed only with Remove-RabbidLabClient.ps1 (in the Tools folder of the Rabbid Lab GitHub repository)";
        var afterwards = days > 0
            ? $"{script}, or uninstalled after the uninstall lock expires {days} days later."
            : $"{script}. This server is configured to never release the uninstall lock.";
        return $"{installedOn}, and uninstalling the client requires approval from this server. Before you remove all data, uninstall the client from {fromEach}: "
            + $"in Rabbid Lab, go to Devices, select the computer, and then select Uninstall now. {afterwards}";
    }

    private static XElement ReadJson(byte[] json)
    {
        // the reader chokes on a byte order mark
        using var file = new StreamReader(new MemoryStream(json));
        var text = Encoding.UTF8.GetBytes(file.ReadToEnd());
        using var reader = JsonReaderWriterFactory.CreateJsonReader(text, XmlDictionaryReaderQuotas.Max);
        return XElement.Load(reader);
    }
}
