using Microsoft.AspNetCore.DataProtection;

namespace RabbidLab.Server;

// the recovery file, and moving old tiers to groups
public sealed partial class Clients
{
    public List<RecoveryComputer> ForRecovery()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Clients.Select(ToRecovery)];
        }
    }

    /// <summary>adds the ones that aren't here, the rest is left alone</summary>
    public (int Added, int Here) Restore(IReadOnlyList<RecoveryComputer> computers)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var added = 0;
            var here = 0;
            foreach (var computer in computers.Where(c => c.Id.Length > 0 && c.SecretHash.Length > 0))
            {
                if (Find(computer.Id) is not null)
                {
                    here++;
                    continue;
                }

                saved.Clients.Add(FromRecovery(computer));
                added++;
            }

            if (added > 0)
            {
                Save(saved);
                TiersToGroups();
            }
            return (added, here);
        }
    }

    /// <summary>true when a computer ended up in the old tier 1, so that group has to be made</summary>
    public bool TiersToGroups()
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var everyone = saved.Clients.Concat(saved.Gone).ToList();
            var withTier = everyone.Where(c => c.Tier is not null).ToList();
            foreach (var client in withTier)
            {
                MoveToGroup(client);
            }

            if (withTier.Count > 0)
            {
                Save(saved);
            }
            return everyone.Any(c => c.Group == DeviceGroups.WasTierOne);
        }
    }

    private static void MoveToGroup(Client client)
    {
        var group = GroupForTier(client);
        client.Group = group;
        client.GroupBy = group is null ? null : client.TierBy;
        client.GroupAt = group is null ? null : client.TierAt;
        client.GroupWhy = group is null ? null : client.TierWhy;
        client.Tier = null;
        client.TierBy = null;
        client.TierAt = null;
        client.TierWhy = null;
    }

    private static string? GroupForTier(Client client)
    {
        if (client.Tier is < 0 or > 2)
        {
            return null;
        }

        // the tier it would have had anyway, only a reason makes it someone's pick
        var usualTier = DeviceGroups.IsWindowsServer(client) ? 0 : 2;
        if (client.Tier == usualTier)
        {
            return client.TierWhy is null ? null : DeviceGroups.Auto(client);
        }

        return client.Tier switch
        {
            0 => DeviceGroups.Servers,
            1 => DeviceGroups.WasTierOne,
            _ => DeviceGroups.Workstations,
        };
    }

    private RecoveryComputer ToRecovery(Client client)
    {
        var code = ReadCode(client);
        return new RecoveryComputer
        {
            Id = client.Id,
            Computer = client.Computer,
            Os = client.Os,
            SecretHash = client.SecretHash,
            Joined = client.Joined,
            Approved = client.Approved,
            ApprovedBy = client.ApprovedBy,
            Code = code,
            CodeCheck = code is null ? null : client.CodeCheck,
            Group = client.Group,
            GroupBy = client.GroupBy,
            GroupAt = client.GroupAt,
            GroupWhy = client.GroupWhy,
        };
    }

    private Client FromRecovery(RecoveryComputer computer)
    {
        var hasCode = computer.Code is not null;
        return new Client
        {
            Id = computer.Id,
            Computer = computer.Computer,
            Os = computer.Os,
            SecretHash = computer.SecretHash,
            Joined = computer.Joined,
            LastSeen = computer.Joined,
            Approved = computer.Approved,
            ApprovedBy = computer.ApprovedBy,
            Stopped = Now, // offline until it checks in here
            Code = hasCode ? protector.Protect(computer.Code!) : null,
            CodeCheck = hasCode ? computer.CodeCheck : null,
            CodeHeld = hasCode && computer.CodeCheck is not null,
            Group = computer.Group,
            GroupBy = computer.GroupBy,
            GroupAt = computer.GroupAt,
            GroupWhy = computer.GroupWhy,
            Tier = computer.Tier,
            TierBy = computer.TierBy,
            TierAt = computer.TierAt,
            TierWhy = computer.TierWhy,
        };
    }
}
