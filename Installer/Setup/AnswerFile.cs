using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace RabbidLab.Setup;

// <RabbidLab>
//   <Setup Quiet="yes" AcceptLicense="yes" />
//   <Company Name="Home" />
//   <Install Name="Home" Folder="C:\Program Files\Rabbid Lab" StartMenu="yes" Desktop="no" />
//   <Web Port="8420" Https="yes" Name="lab.home.lan" AddToDns="no" Firewall="yes" Redirect="yes" CertificateSubject="" />
// </RabbidLab>

/// <summary>RabbidLab.xml; whatever isn't in it stays as it was</summary>
internal static class AnswerFile
{
    public static void Read(string path, Choices choices)
    {
        var root = XDocument.Load(path).Root;
        if (root.Name.LocalName != "RabbidLab")
        {
            throw new InvalidDataException("The answer file is not valid. Its root element must be <RabbidLab>.");
        }

        var setup = root.Element("Setup");
        choices.Quiet = YesNo(setup, "Quiet", choices.Quiet);
        choices.AcceptLicense = YesNo(setup, "AcceptLicense", choices.AcceptLicense);

        var company = Text(root.Element("Company"), "Name");
        choices.Company = company.Length > 0 ? company : null;

        var install = root.Element("Install");
        choices.InstallName = install?.Attribute("Name") != null ? Text(install, "Name") : choices.InstallName;
        choices.InstallDir = Text(install, "Folder").Length > 0 ? Text(install, "Folder") : choices.InstallDir;
        choices.StartMenu = YesNo(install, "StartMenu", choices.StartMenu);
        choices.Desktop = YesNo(install, "Desktop", choices.Desktop);

        var web = root.Element("Web");
        choices.Port = int.TryParse(Text(web, "Port"), out var port) ? port : choices.Port;
        choices.Https = YesNo(web, "Https", choices.Https);
        choices.Firewall = YesNo(web, "Firewall", choices.Firewall);
        choices.Redirect = YesNo(web, "Redirect", choices.Redirect);
        choices.CertificateSubject = web?.Attribute("CertificateSubject") != null
            ? Text(web, "CertificateSubject")
            : choices.CertificateSubject;
        choices.ExtraName = web?.Attribute("Name") != null ? Text(web, "Name").ToLowerInvariant() : choices.ExtraName;
        choices.AddToDns = YesNo(web, "AddToDns", choices.AddToDns);
    }

    private static string Text(XElement element, string name) => element?.Attribute(name)?.Value.Trim() ?? "";

    private static bool YesNo(XElement element, string name, bool otherwise)
    {
        var value = Text(element, name).ToLowerInvariant();
        return value.Length == 0 ? otherwise : new[] { "yes", "true", "1", "on" }.Contains(value);
    }
}
