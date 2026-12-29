using System.Globalization;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>which Security log events we want, and the XPath to ask for them</summary>
public static partial class SecurityQueries
{
    public const int AttributeChanged = 5136;
    public const int ObjectMade = 5137;
    public const int ObjectRestored = 5138;
    public const int ObjectMoved = 5139;
    public const int ObjectDeleted = 5141;
    public const int LockedOut = 4740;
    public const int FirstTicket = 4768;
    public const int ServiceTicket = 4769;
    public const int FirstTicketFailed = 4771;
    public const int NtlmSignIn = 4776;

    public static readonly IReadOnlyList<int> DirectoryChanges =
    [
        AttributeChanged,
        ObjectMade,
        ObjectRestored,
        ObjectMoved,
        ObjectDeleted,
    ];

    private static readonly IReadOnlyList<int> SignIns = [LockedOut, FirstTicket, FirstTicketFailed];

    /// <summary>one sign-in's tickets all land within this</summary>
    public static readonly TimeSpan Near = TimeSpan.FromSeconds(60);

    /// <summary>everything after a record, or since a time when nothing was read yet</summary>
    public static string NewEvents(long after, DateTime since)
    {
        var start = after > 0 ? $"EventRecordID>{after}" : $"TimeCreated[@SystemTime>='{ToStamp(since)}']";
        var ids = string.Join(" or ", DirectoryChanges.Concat(SignIns).Select(id => $"EventID={id}"));

        // good NTLM sign-ins are constant, only the failed ones matter
        var failedNtlm = $"(System[EventID={NtlmSignIn}] and EventData[Data[@Name='Status']!='0x0'])";
        return $"*[System[{start}] and (System[{ids}] or {failedNtlm})]";
    }

    /// <summary>service tickets given to one address, null when that's no address</summary>
    public static string? Tickets(string address, DateTime from, DateTime to)
    {
        if (!AddressShape().IsMatch(address))
        {
            return null;
        }

        var span = $"TimeCreated[@SystemTime>='{ToStamp(from)}' and @SystemTime<='{ToStamp(to)}']";
        var data = $"Data[@Name='IpAddress']='{address}' and Data[@Name='Status']='0x0'";
        return $"*[System[EventID={ServiceTicket} and {span}] and EventData[{data}]]";
    }

    /// <summary>finds something when the log was cleared, record numbers start over then</summary>
    public static string Cleared(long lastRecord, DateTime lastAt) =>
        $"*[System[EventRecordID<={lastRecord} and TimeCreated[@SystemTime>'{ToStamp(lastAt)}']]]";

    private static string ToStamp(DateTime time) =>
        time.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    [GeneratedRegex("^[0-9A-Fa-f:.]{3,45}$")]
    private static partial Regex AddressShape();
}
