using System.Security;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public abstract class AuditTestsBase : FolderTests
{
    protected const string Greg = "CN=Greg Sutton,OU=Sales,OU=Staff,DC=contoso,DC=com";
    protected const string GregGuid = "4b7c2f6a-1d2e-4c3b-9a8f-7e6d5c4b3a21";
    protected const string Operation = "{8F2C1A6E-0D3B-4F6A-9B1E-2C7D5E4A3B21}";
    protected const string Added = "%%14674";
    protected const string Removed = "%%14675";

    protected static string Xml(int id, long record, DateTime at, params (string Name, string Value)[] values) =>
        $"""
            <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event"><System><EventID>{id}</EventID>
            <TimeCreated SystemTime="{at:yyyy-MM-ddTHH:mm:ss.fffffffZ}" /><EventRecordID>{record}</EventRecordID>
            <Channel>Security</Channel></System><EventData>
            """
        + string.Concat(values.Select(value => $"<Data Name=\"{value.Name}\">{SecurityElement.Escape(value.Value)}</Data>"))
        + "</EventData></Event>";

    // one value of an attribute of Greg taken away or added, by Priya
    protected static string Value(
        long record,
        DateTime at,
        string attribute,
        string value,
        bool isAdded,
        string operation = Operation,
        string dn = Greg) =>
        Xml(5136, record, at,
            ("OpCorrelationID", operation),
            ("SubjectUserName", "pnair"),
            ("SubjectDomainName", "CONTOSO"),
            ("ObjectDN", dn),
            ("ObjectGUID", $"{{{GregGuid}}}"),
            ("ObjectClass", "user"),
            ("AttributeLDAPDisplayName", attribute),
            ("AttributeValue", value),
            ("OperationType", isAdded ? Added : Removed));

    // the same by the service account of Rabbid Lab
    protected static string ByService(string account, long record, DateTime at, string dn, string attribute, string value, bool isAdded) =>
        Value(record, at, attribute, value, isAdded, dn: dn).Replace("pnair", account);

    protected static List<SecurityEvent> Parse(params string[] xml) =>
        [.. xml.Select(text => SecurityEvent.Parse(text, "DC01")).OfType<SecurityEvent>()];
}
