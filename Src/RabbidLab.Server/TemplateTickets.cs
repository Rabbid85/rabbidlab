using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace RabbidLab.Server;

/// <summary>a download somebody confirmed. it works once, only for them, and for a minute</summary>
public sealed record TemplateTicket(string Template, string File, bool Installers, string By, DateTimeOffset Until);

public sealed class TemplateTickets(TimeProvider clock)
{
    private readonly ConcurrentDictionary<string, TemplateTicket> tickets = new();

    /// <summary>gives back the id for the link</summary>
    public string Give(string template, string file, bool installers, string by)
    {
        var now = clock.GetUtcNow();
        foreach (var (old, ticket) in tickets)
        {
            if (ticket.Until < now)
            {
                tickets.TryRemove(old, out _);
            }
        }

        // longer than our usual ids, this one is a key
        var id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        tickets[id] = new TemplateTicket(template, file, installers, by, now.AddMinutes(1));
        return id;
    }

    public TemplateTicket? Take(string id, string by)
    {
        var isOne = tickets.TryRemove(id, out var ticket) && ticket.By == by && ticket.Until >= clock.GetUtcNow();
        return isOne ? ticket : null;
    }
}
