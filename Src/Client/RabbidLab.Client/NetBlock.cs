using System;
using System.IO;
using System.Security;
using System.Threading;
using Microsoft.Win32;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>cuts this computer off from the network, only the client itself, name lookups and DHCP still work</summary>
internal static class NetBlock
{
    public const string ByCode = "code";
    public const string ByAdmin = "admin";

    private const string SinceValue = "NetworkBlocked";
    private const string WhyValue = "NetworkBlockedWhy";
    private const string OpenedValue = "NetworkOpened";
    private const int LongestReason = 200;
    private const int MostWrongCodes = 5;

    private static readonly TimeSpan AdminWaits = TimeSpan.FromHours(24);
    private static readonly object Gate = new();

    private static int hasChanged;
    private static int wrongCodes;
    private static DateTime nextTry = DateTime.MinValue;

    /// <summary>the rules themselves. What we wrote down only counts when Windows won't say</summary>
    public static bool Blocked
    {
        get
        {
            lock (Gate)
            {
                return NetworkFilter.IsOn() ?? Since is not null;
            }
        }
    }

    public static DateTime? Since => ClientRegistry.Time(SinceValue);

    /// <summary>the server's reason, or the watched program that did it</summary>
    public static string? Why => ClientRegistry.Text(WhyValue);

    /// <summary>unblocked at this computer and the server doesn't know yet. How is code or admin</summary>
    public static (string How, string At)? Opened
    {
        get
        {
            var parts = ClientRegistry.Text(OpenedValue)?.Split('|');
            return parts?.Length == 2 ? (parts[0], parts[1]) : null;
        }
    }

    private static bool AdminCanUnblock => Removal.Parse(Removal.LastContact) is not { } last || DateTime.UtcNow - last >= AdminWaits;

    public static bool Is(AccountOrder order) => order.Action is AccountOrder.NetBlock or AccountOrder.NetUnblock;

    public static AccountAnswer Do(AccountOrder order)
    {
        var problem = order.Action == AccountOrder.NetBlock ? Block(order.Name ?? "") : Unblock(null);
        return problem is null
            ? new AccountAnswer { Id = order.Id, Ok = true }
            : AccountAnswer.Failed(order.Id, $"{Machine.Name}: {problem}");
    }

    /// <summary>the server's order is done and answered</summary>
    public static void Ordered(bool blocked)
    {
        Journal.Write($"The Rabbid Lab server {(blocked ? "blocked" : "unblocked")} this computer's network.");
        Tell();
    }

    /// <summary>after a check-in, wanted is null when the server doesn't say. It has heard about an unblock here by now</summary>
    public static void Follow(bool? wanted, string? why)
    {
        try
        {
            if (Opened is not null)
            {
                ClientRegistry.Change(key => key.Remove(OpenedValue));
            }
            if (wanted is null || wanted == Blocked)
            {
                return;
            }

            var problem = wanted.Value ? Block(why ?? "") : Unblock(null);
            if (problem is not null)
            {
                Problems.Note("network block", problem);
                return;
            }

            Ordered(wanted.Value);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or SecurityException or IOException)
        {
            // --check-in by someone who isn't an administrator
        }
    }

    /// <summary>a watched program that's set to block showed up. Never on a domain controller, that would cut off everybody else</summary>
    public static bool BySighting(string program)
    {
        if (Machine.DomainController || Blocked)
        {
            return false;
        }

        if (Block($"{program} was seen on this computer.") is { } problem)
        {
            Problems.Note("network block", problem);
            return false;
        }

        Journal.Write("This computer's network was blocked by the Rabbid Lab client: "
            + $"{program}, a program on its server's watch list, was seen.");
        Tell();
        return true;
    }

    /// <summary>too long without the server. The uninstall lock is open again, so the block goes too</summary>
    public static void LetGo()
    {
        if (Blocked && Unblock("offline") is null)
        {
            Journal.Write("This computer's network was unblocked by the Rabbid Lab client: "
                + "it has gone too long without its server, and uninstalling the client is allowed again.");
            Tell();
        }
    }

    /// <summary>the client is being uninstalled, and nothing else could unblock this computer</summary>
    public static void Leave()
    {
        if (Blocked && Unblock(null) is null)
        {
            Journal.Write("This computer's network was unblocked: the Rabbid Lab client is being uninstalled.");
        }
    }

    /// <summary>true once after a block came or went, the next check-in is right away then</summary>
    public static bool TakeChanged() => Interlocked.Exchange(ref hasChanged, 0) == 1;

    /// <summary>for the tray icon and the window</summary>
    public static void Fill(Status status)
    {
        status.Blocked = Blocked;
        status.BlockedSince = status.Blocked ? Since : null;
        status.AdminUnblock = status.Blocked && AdminCanUnblock;
    }

    /// <summary>the code is checked right here, five wrong ones cost a minute</summary>
    public static PipeAnswer WithCode(string? typed, string? person)
    {
        lock (Gate)
        {
            if (DateTime.UtcNow < nextTry)
            {
                return new PipeAnswer { Error = "Too many incorrect codes. Wait a minute and try again." };
            }
            if (Removal.CodeCheck is not { } check)
            {
                return new PipeAnswer { Error = "This computer does not have a code yet. Contact your IT team." };
            }

            if (!UninstallCode.Matches(typed, check))
            {
                wrongCodes++;
                if (wrongCodes >= MostWrongCodes)
                {
                    wrongCodes = 0;
                    nextTry = DateTime.UtcNow.AddMinutes(1);
                }

                return new PipeAnswer { Error = "The code is incorrect. Check it and try again." };
            }

            wrongCodes = 0;
        }

        return UnblockHere(ByCode, $"This computer's network was unblocked with its code by {person ?? "someone signed in"}.");
    }

    /// <summary>only after a day without the server, before that it's up to them or the code</summary>
    public static PipeAnswer AsAdmin(bool isAdmin, string? person)
    {
        if (!isAdmin)
        {
            return new PipeAnswer { Error = "Only an administrator of this computer can do this." };
        }
        if (!AdminCanUnblock)
        {
            return new PipeAnswer
            {
                Error = "This computer has reached your IT team's server in the last day, so it is unblocked by them or with its code.",
            };
        }

        return UnblockHere(ByAdmin, $"This computer's network was unblocked by {person ?? "an administrator"}, "
            + "an administrator of this computer, after a day without its server.");
    }

    /// <summary>null means it worked, how is for the server when it was done at this computer</summary>
    public static string? Unblock(string? how)
    {
        try
        {
            lock (Gate)
            {
                var problem = NetworkFilter.TurnOff();
                if (problem is null)
                {
                    ClientRegistry.Change(key => WriteUnblocked(key, how));
                }

                return problem;
            }
        }
        catch (Exception e) when (e is UnauthorizedAccessException or SecurityException)
        {
            return $"The network could not be unblocked: {e.Message}";
        }
    }

    private static string? Block(string why)
    {
        try
        {
            lock (Gate)
            {
                var problem = NetworkFilter.TurnOn();
                if (problem is null)
                {
                    ClientRegistry.Change(key => WriteBlocked(key, why));
                }

                return problem;
            }
        }
        catch (Exception e) when (e is UnauthorizedAccessException or SecurityException)
        {
            return $"The network could not be blocked: {e.Message}";
        }
    }

    private static void WriteBlocked(RegistryKey key, string why)
    {
        if (key.GetValue(SinceValue) is not string)
        {
            key.SetTime(SinceValue, DateTime.UtcNow);
        }

        key.SetText(WhyValue, why.Length > LongestReason ? why.Substring(0, LongestReason) : why);
        key.Remove(OpenedValue);
    }

    private static void WriteUnblocked(RegistryKey key, string? how)
    {
        var wasBlocked = key.GetValue(SinceValue) is string;
        key.Remove(SinceValue, WhyValue);
        if (how is not null && wasBlocked)
        {
            key.SetText(OpenedValue, $"{how}|{ClientRegistry.FormatTime(DateTime.UtcNow)}");
        }
    }

    private static PipeAnswer UnblockHere(string how, string journal)
    {
        if (!Blocked)
        {
            return new PipeAnswer { Ok = true };
        }
        if (Unblock(how) is { } problem)
        {
            return new PipeAnswer { Error = problem };
        }

        Journal.Write(journal);
        Tell();
        return new PipeAnswer { Ok = true };
    }

    // the tray icon sees it in the status right away, the server at the next check-in
    private static void Tell()
    {
        Interlocked.Exchange(ref hasChanged, 1);
        try
        {
            Status.Read()?.Save();
        }
        catch (IOException)
        {
            // written with the next round
        }

        Pipe.Nudge();
    }
}
