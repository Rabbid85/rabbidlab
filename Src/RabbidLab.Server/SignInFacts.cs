namespace RabbidLab.Server;

/// <summary>domain sign-ins out of the DCs' Security logs: 4740, 4768, 4769, 4771 and 4776</summary>
public sealed class SignInFacts
{
    private const string Failed = "ad.signin.fail";
    private const string Disabled = "ad.signin.disabled";

    // kerberos codes are short, NTLM ones start with 0xC. Anything else isn't somebody's typo
    private static readonly Dictionary<string, (string Event, string Why)> Failures = new(StringComparer.OrdinalIgnoreCase)
    {
        ["0x18"] = (Failed, "Wrong password"),
        ["0x6"] = (Failed, "No such account"),
        ["0x12"] = (Disabled, "The account is disabled, expired or locked out"),
        ["0x17"] = (Disabled, "The password has expired"),
        ["0xC000006A"] = (Failed, "Wrong password"),
        ["0xC0000064"] = (Failed, "No such account"),
        ["0xC0000072"] = (Disabled, "The account is disabled"),
        ["0xC0000193"] = (Disabled, "The account has expired"),
        ["0xC0000234"] = (Disabled, "The account is locked out"),
        ["0xC0000071"] = (Disabled, "The password has expired"),
    };

    private readonly Func<string, string?> nameOf;
    private readonly Func<string, string, bool>? isAt;
    private readonly List<(string User, string Address, string Computer, DateTime At)> tickets = [];
    private readonly Dictionary<string, string> computers = new(StringComparer.Ordinal);
    private readonly List<(string User, string Address, DateTime At)> told = [];

    private SignInFacts(Func<string, string?> nameOf, Func<string, string, bool>? isAt)
    {
        this.nameOf = nameOf;
        this.isAt = isAt;
    }

    /// <summary>nameOf gives the computer at an address, isAt says if a computer has that address</summary>
    public static List<AlertFact> From(
        IReadOnlyList<SecurityEvent> events,
        Func<string, string?> nameOf,
        Func<string, string, bool>? isAt = null)
    {
        var reader = new SignInFacts(nameOf, isAt);
        reader.ReadTickets(events);

        var facts = new List<AlertFact>();
        foreach (var entry in events.Where(entry => entry.Id != SecurityQueries.ServiceTicket))
        {
            if (entry.Get("TargetUserName") is { } user && !user.EndsWith('$') && reader.Read(entry, user) is { } fact)
            {
                facts.Add(fact);
            }
        }
        return facts;
    }

    private void ReadTickets(IReadOnlyList<SecurityEvent> events)
    {
        foreach (var entry in events.Where(entry => entry.Id == SecurityQueries.ServiceTicket && Status(entry) == "0x0"))
        {
            var user = entry.Get("TargetUserName")?.Split('@')[0];
            var address = Address(entry);
            if (string.IsNullOrEmpty(user) || address is null)
            {
                continue;
            }

            if (user.EndsWith('$'))
            {
                computers[address] = user[..^1];
            }
            else if (entry.Get("ServiceName") is { } service && service.EndsWith('$'))
            {
                tickets.Add((user, address, service[..^1], entry.At));
            }
        }
    }

    private AlertFact? Read(SecurityEvent entry, string user)
    {
        if (entry.Id == SecurityQueries.LockedOut)
        {
            return LockedOut(entry, user);
        }

        var address = Address(entry);
        var computer = address is null ? null : nameOf(address) ?? address;
        if (entry.Id == SecurityQueries.NtlmSignIn)
        {
            computer = entry.Get("Workstation");
        }

        if (entry.Id == SecurityQueries.FirstTicket && Status(entry) == "0x0")
        {
            return address is null ? null : SignedIn(entry, user, address, computer);
        }

        var isSignIn = entry.Id is SecurityQueries.FirstTicket or SecurityQueries.FirstTicketFailed or SecurityQueries.NtlmSignIn;
        if (!isSignIn || !Failures.TryGetValue(Status(entry), out var failure))
        {
            return null;
        }

        var place = computer ?? address;
        var what = failure.Event == Disabled ? "tried to sign in while it can't" : "failed to sign in";
        return new(
            failure.Event,
            place is null ? $"{user} {what}" : $"{user} {what} from {place}",
            $"{failure.Why}. On {entry.Dc}.",
            user,
            Computer: computer,
            Address: address,
            Reason: failure.Why,
            At: entry.At);
    }

    private static AlertFact LockedOut(SecurityEvent entry, string user)
    {
        var caller = entry.Get("CallerComputerName");
        var after = caller is null ? "" : $", after failed sign-ins from {caller}";
        return new("ad.lockout", $"{user} was locked out", $"On {entry.Dc}{after}.", user, Computer: caller, At: entry.At);
    }

    // windows renews 4768 by itself all day. Only a ticket for their own computer (4769) means someone sat down
    private AlertFact? SignedIn(SecurityEvent entry, string user, string address, string? computer)
    {
        bool IsClose(string who, string where, DateTime when) =>
            where == address
            && who.Equals(user, StringComparison.OrdinalIgnoreCase)
            && (when - entry.At).Duration() <= SecurityQueries.Near;

        var own = tickets
            .Where(ticket => IsClose(ticket.User, ticket.Address, ticket.At))
            .Select(ticket => ticket.Computer)
            .FirstOrDefault(name => IsComputerAt(name, address));
        if (own is null || told.Any(one => IsClose(one.User, one.Address, one.At)))
        {
            return null;
        }

        told.Add((user, address, entry.At));
        var name = computer is null || computer == address ? own : computer;
        return new("ad.signin", $"{user} signed in from {name}", $"On {entry.Dc}.", user, Computer: name, Address: address, At: entry.At);
    }

    private bool IsComputerAt(string name, string address) =>
        computers.TryGetValue(address, out var known)
            ? known.Equals(name, StringComparison.OrdinalIgnoreCase)
            : isAt?.Invoke(name, address) == true;

    private static string Status(SecurityEvent entry) => entry.Get("Status") ?? "0x0";

    // null for the DC itself
    private static string? Address(SecurityEvent entry)
    {
        var address = entry.Get("IpAddress");
        if (address?.StartsWith("::ffff:", StringComparison.OrdinalIgnoreCase) == true)
        {
            return address[7..];
        }
        return address == "::1" ? null : address;
    }
}
