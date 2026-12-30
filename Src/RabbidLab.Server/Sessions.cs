using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;

namespace RabbidLab.Server;

/// <summary>who is signed in. The cookie is only an id, everything else is in sessions.json so a restart signs nobody out</summary>
public sealed class Sessions : ITicketStore, IDisposable
{
    private const string CurrentKey = "rabbidlab.session";

    /// <summary>a tab in the background may only report once a minute, so it gets three</summary>
    public static readonly TimeSpan TabAlive = TimeSpan.FromMinutes(3);

    /// <summary>a reload closes the tab and opens it again, so the last one closing doesn't end it right away</summary>
    public static readonly TimeSpan Closing = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan SaveEvery = TimeSpan.FromSeconds(30);

    private readonly JsonFile<List<Session>> file;
    private readonly IDataProtector protector;
    private readonly TimeProvider clock;
    private readonly ILogger log;
    private readonly Timer saver;
    private readonly Dictionary<string, Session> sessions = [];
    private readonly Dictionary<string, AuthenticationTicket> tickets = [];

    // open tabs per session, and when a session without any should end
    private readonly Dictionary<string, Dictionary<string, DateTimeOffset>> tabs = [];
    private readonly Dictionary<string, DateTimeOffset> leaving = [];
    private bool changed;

    public Sessions(DataFolder folder, IDataProtectionProvider protection, TimeProvider clock)
    {
        file = folder.Json<List<Session>>("sessions.json", JsonStyle.Compact);
        protector = protection.CreateProtector("RabbidLab.Sessions");
        this.clock = clock;
        log = folder.Log;
        Load();

        // last seen changes with every request, so it's written from here
        saver = new Timer(_ => Flush(), null, SaveEvery, SaveEvery);
    }

    private Lock Gate => file.Gate;

    /// <summary>the id of the session this request came with</summary>
    public static string? Current(HttpContext context) => context.Items[CurrentKey] as string;

    /// <summary>the last one seen first</summary>
    public IReadOnlyList<Session> All()
    {
        lock (Gate)
        {
            Prune();
            return [.. sessions.Values.OrderByDescending(session => session.LastSeen)];
        }
    }

    public Session? Find(string id)
    {
        lock (Gate)
        {
            return sessions.GetValueOrDefault(id);
        }
    }

    /// <summary>somebody clicked or typed, so it isn't idle</summary>
    public void Touch(string id)
    {
        lock (Gate)
        {
            if (sessions.TryGetValue(id, out var session))
            {
                session.Active = clock.GetUtcNow();
                changed = true;
            }
        }
    }

    /// <summary>a console tab opened or is still there, or it closed</summary>
    public void Tab(string id, string tab, bool isGone)
    {
        lock (Gate)
        {
            if (!sessions.ContainsKey(id))
            {
                return;
            }

            var now = clock.GetUtcNow();
            if (!tabs.TryGetValue(id, out var open))
            {
                open = [];
                tabs[id] = open;
            }

            foreach (var (old, seen) in open)
            {
                if (now - seen > TabAlive)
                {
                    open.Remove(old);
                }
            }

            if (!isGone)
            {
                open[tab] = now;
                leaving.Remove(id);
                return;
            }

            open.Remove(tab);
            if (open.Count == 0)
            {
                leaving[id] = now + Closing;
            }
        }
    }

    /// <summary>its last tab closed and nobody opened another one</summary>
    public bool IsClosed(string id)
    {
        lock (Gate)
        {
            return leaving.TryGetValue(id, out var at) && clock.GetUtcNow() >= at;
        }
    }

    /// <summary>false when it had ended already</summary>
    public bool End(string id)
    {
        lock (Gate)
        {
            if (!sessions.ContainsKey(id))
            {
                return false;
            }

            Forget(id);
            Save();
            return true;
        }
    }

    public void Flush()
    {
        lock (Gate)
        {
            if (changed)
            {
                Save();
            }
        }
    }

    public void Dispose() => saver.Dispose();

    Task<string> ITicketStore.StoreAsync(AuthenticationTicket ticket) => Task.FromResult(Store(ticket, null));

    Task<string> ITicketStore.StoreAsync(AuthenticationTicket ticket, HttpContext httpContext, CancellationToken cancellationToken) =>
        Task.FromResult(Store(ticket, httpContext));

    Task ITicketStore.RenewAsync(string key, AuthenticationTicket ticket)
    {
        Renew(key, ticket);
        return Task.CompletedTask;
    }

    Task<AuthenticationTicket?> ITicketStore.RetrieveAsync(string key) => Task.FromResult(Retrieve(key, null));

    Task<AuthenticationTicket?> ITicketStore.RetrieveAsync(string key, HttpContext httpContext, CancellationToken cancellationToken) =>
        Task.FromResult(Retrieve(key, httpContext));

    Task ITicketStore.RemoveAsync(string key)
    {
        End(key);
        return Task.CompletedTask;
    }

    private string Store(AuthenticationTicket ticket, HttpContext? context)
    {
        var principal = ticket.Principal;
        var now = clock.GetUtcNow();
        var session = new Session
        {
            Id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)),
            Username = principal.Identity?.Name ?? "",
            Name = principal.FindFirstValue("name") ?? "",
            Source = principal.FindFirstValue("source") ?? "",
            Domain = principal.FindFirstValue("domain"),
            Groups = GroupsOf(principal),
            Remembered = ticket.Properties.IsPersistent,
            Started = now,
            LastSeen = now,
            Active = now,
            Expires = ticket.Properties.ExpiresUtc,
            Address = context is null ? null : ActivityLog.Address(context),
            Agent = context?.Request.Headers.UserAgent.ToString(),
            Ticket = Protect(ticket),
        };
        lock (Gate)
        {
            Prune();
            sessions[session.Id] = session;
            tickets[session.Id] = ticket;
            Save();
        }

        if (context is not null)
        {
            context.Items[CurrentKey] = session.Id;
        }

        return session.Id;
    }

    private AuthenticationTicket? Retrieve(string id, HttpContext? context)
    {
        lock (Gate)
        {
            if (!sessions.TryGetValue(id, out var session))
            {
                return null;
            }

            if (Open(session) is not { } ticket)
            {
                // its keys are gone, nobody can read it anymore
                Forget(id);
                Save();
                return null;
            }

            session.LastSeen = clock.GetUtcNow();
            if (context is not null)
            {
                session.Address = ActivityLog.Address(context) ?? session.Address;
                context.Items[CurrentKey] = id;
            }

            changed = true;
            return ticket;
        }
    }

    // the first request after a restart finds only the encrypted one
    private AuthenticationTicket? Open(Session session)
    {
        if (tickets.TryGetValue(session.Id, out var known))
        {
            return known;
        }

        if (Unprotect(session.Ticket) is not { } ticket)
        {
            return null;
        }

        tickets[session.Id] = ticket;
        return ticket;
    }

    private void Renew(string id, AuthenticationTicket ticket)
    {
        lock (Gate)
        {
            // somebody ended it meanwhile, it stays that way
            if (!sessions.TryGetValue(id, out var session))
            {
                return;
            }

            session.Expires = ticket.Properties.ExpiresUtc;
            session.Remembered = ticket.Properties.IsPersistent;
            session.Groups = GroupsOf(ticket.Principal);
            session.Ticket = Protect(ticket);
            tickets[id] = ticket;
            changed = true;
        }
    }

    private static List<string> GroupsOf(ClaimsPrincipal principal) => [.. principal.FindAll("group").Select(claim => claim.Value)];

    private void Prune()
    {
        var now = clock.GetUtcNow();
        foreach (var (id, session) in sessions)
        {
            if (session.Expires < now)
            {
                Forget(id);
                changed = true;
            }
        }
    }

    private void Forget(string id)
    {
        sessions.Remove(id);
        tickets.Remove(id);
        tabs.Remove(id);
        leaving.Remove(id);
    }

    private void Load()
    {
        try
        {
            foreach (var session in file.Read())
            {
                // an old file doesn't say when they were last active
                if (session.Active == default)
                {
                    session.Active = session.LastSeen;
                }

                sessions[session.Id] = session;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // everybody signs in again, nothing worse
            log.LogWarning(e, "sessions.json could not be read");
        }
    }

    // a full disk is no reason to keep people out, the timer tries again
    private void Save()
    {
        try
        {
            file.Save([.. sessions.Values]);
            changed = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            changed = true;
            log.LogWarning(e, "sessions.json could not be written");
        }
    }

    private string Protect(AuthenticationTicket ticket) =>
        Convert.ToBase64String(protector.Protect(TicketSerializer.Default.Serialize(ticket)));

    private AuthenticationTicket? Unprotect(string text)
    {
        try
        {
            return TicketSerializer.Default.Deserialize(protector.Unprotect(Convert.FromBase64String(text)));
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            return null;
        }
    }
}
