using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using Microsoft.Win32;

namespace RabbidLab.Setup;

/// <summary>the DNS aliases Setup and the console added for this computer; one that fails never stops Setup</summary>
internal sealed class DnsAliases(SetupLog log)
{
    /// <summary>name|zone|server|target of the one added now, the uninstaller needs all four</summary>
    public string Added { get; private set; }

    /// <summary>the one from an earlier Setup is out of DNS</summary>
    public bool IsPreviousGone { get; private set; }

    /// <summary>how it went, for the last page; null when DNS wasn't touched</summary>
    public string Message { get; private set; }

    public void Add(Choices choices)
    {
        var name = choices.ExtraFullName.ToLowerInvariant();
        log.Step($"Creating the DNS alias (CNAME) record for {choices.ExtraFullName}", 0.82);
        try
        {
            var result = DnsAlias.Add(name);
            Message = result.Message;
            if (result.IsNew)
            {
                Added = string.Join("|", name, result.Zone, result.Server, ThisComputer.FullName);
                log.Write($"{Message} (zone {result.Zone} on {result.Server})");
                return;
            }

            log.Write(Message);
        }
        catch (Exception e)
        {
            Message = $"Setup could not create the DNS record for {name}: {DnsAlias.Explain(e)}. Create an alias (CNAME) record for {name} that points to {ThisComputer.FullName} on the DNS server.";
            log.Write(Message + " " + e);
        }
    }

    /// <summary>takes out the alias of an earlier Setup when the console has another name now</summary>
    public void RemovePrevious(Choices choices)
    {
        var previous = Saved();
        if (previous == null || previous.Full == choices.ExtraFullName.ToLowerInvariant())
        {
            return;
        }

        log.Step($"Removing the previous DNS alias record for {previous.Full}", 0.82);
        try
        {
            log.Write(DnsAlias.Remove(previous.Full, previous.Zone, previous.Server, previous.Target));
            IsPreviousGone = true;
        }
        catch (Exception e)
        {
            log.Write($"Setup could not remove the previous DNS alias record for {previous.Full} ({DnsAlias.Explain(e)}). Remove the alias (CNAME) record on the DNS server manually. " + e);
        }
    }

    /// <summary>Setup's own and the ones the console added, never one that was there before</summary>
    public void RemoveAll()
    {
        var saved = Saved();
        if (saved != null)
        {
            Remove(saved, 0.01);
        }

        foreach (var alias in SavedByConsole())
        {
            Remove(alias, 0.02);
        }
    }

    private void Remove(AliasRecord alias, double progress)
    {
        log.Step($"Removing the DNS alias record for {alias.Full}", progress);
        try
        {
            log.Write(DnsAlias.Remove(alias.Full, alias.Zone, alias.Server, alias.Target));
        }
        catch (Exception e)
        {
            Message = $"Setup could not remove the DNS alias record for {alias.Full} ({DnsAlias.Explain(e)}). Remove the alias (CNAME) record on the DNS server manually.";
            log.Write(Message + " " + e);
        }
    }

    private static AliasRecord Saved()
    {
        using var key = Registry.LocalMachine.OpenSubKey(Registration.SavedKey);
        var parts = (key?.GetValue("DnsAlias") as string)?.Split('|');
        if (parts == null || parts.Length != 4)
        {
            return null;
        }

        return new AliasRecord
        {
            Full = parts[0],
            Zone = parts[1],
            Server = parts[2],
            Target = parts[3],
        };
    }

    private IEnumerable<AliasRecord> SavedByConsole()
    {
        var path = Path.Combine(Edition.DataDir, "console-names.json");
        if (!File.Exists(path))
        {
            return Enumerable.Empty<AliasRecord>();
        }

        try
        {
            using var stream = File.OpenRead(path);
            var saved = (ConsoleNames) new DataContractJsonSerializer(typeof(ConsoleNames)).ReadObject(stream);
            return (saved?.Names ?? new List<AliasRecord>()).Where(alias => alias.IsAdded);
        }
        catch (Exception e) when (e is IOException || e is SerializationException || e is UnauthorizedAccessException)
        {
            log.Write("Setup could not read the console's added addresses: " + e.Message);
            return Enumerable.Empty<AliasRecord>();
        }
    }

    [DataContract]
    private sealed class ConsoleNames
    {
        [DataMember(Name = "names")]
        public List<AliasRecord> Names { get; set; }
    }

    [DataContract]
    private sealed class AliasRecord
    {
        [DataMember(Name = "full")]
        public string Full;

        [DataMember(Name = "zone")]
        public string Zone;

        [DataMember(Name = "server")]
        public string Server;

        [DataMember(Name = "target")]
        public string Target;

        // a name somebody made in DNS by hand has none of these
        public bool IsAdded => !string.IsNullOrEmpty(Zone) && !string.IsNullOrEmpty(Server) && !string.IsNullOrEmpty(Target);
    }
}
