namespace RabbidLab.Server;

/// <summary>what only GPMC does right, SYSVOL and its permissions included</summary>
public sealed partial class DirectoryTools
{
    // every domain has these two and Windows needs them
    private static readonly HashSet<string> BuiltInGpos = new(StringComparer.OrdinalIgnoreCase)
    {
        "{31B2F340-016D-11D2-945F-00C04FB984F9}",
        "{6AC1786C-016F-11D2-945F-00C04FB984F9}",
    };

    // who made each backup, by backup ID. The rest is in GPMC's own files
    private readonly JsonFile<Dictionary<string, string>> backupMakers =
        folder.Json<Dictionary<string, string>>("gpo-backups.json", JsonStyle.Compact);

    private string BackupFolder => Path.Combine(folder.Path, "gpo-backups");

    public async Task<(string Id, string? Warning)> NewGpo(
        string name,
        string? from,
        string? link,
        GpoLogin login,
        CancellationToken stop)
    {
        var newName = ReadGpoName(name);
        using (var ldap = await Open(stop))
        {
            await RefuseTakenGpoName(ldap, newName, null, stop);
        }

        var source = string.IsNullOrWhiteSpace(from) ? null : ReadGpoId(from);
        var id = await RunGpmc(
            login,
            target => source is null ? Gpmc.Create(target, newName) : Gpmc.Copy(target, source, newName),
            stop);
        if (string.IsNullOrWhiteSpace(link))
        {
            return (id, null);
        }

        try
        {
            await Link(id, link, new GpoLinkChange(Add: true), login, stop);
            return (id, null);
        }
        catch (Exception e) when (e is ToolProblem or GpoNeedsLogin)
        {
            return (id, $"The GPO was created, but could not be linked: {e.Message}");
        }
    }

    public async Task DeleteGpo(string id, GpoLogin login, string by, CancellationToken stop)
    {
        var gpo = await FindGpo(id, stop);
        if (BuiltInGpos.Contains(gpo.Id))
        {
            throw new ToolProblem($"{gpo.Name} is required by Windows and cannot be deleted. Change its settings instead.");
        }

        await BackupGpo(gpo.Id, "Automatic backup before deletion", login, by, stop);
        await Change(login, (ldap, _) => RemoveLinks(ldap, gpo.Id, stop), stop);
        await RunGpmc(login, target => Gpmc.Delete(target, gpo.Id), stop);
        ForgetGpoDetail(gpo.Id);
    }

    public async Task SetGpoApply(string id, string trustee, bool apply, GpoLogin login, CancellationToken stop)
    {
        var gpo = await FindGpo(id, stop);
        var name = PlainText.Trimmed(trustee)
            ?? throw new ToolProblem(@"Enter a group, user or computer, for example CONTOSO\G-Workstations.");
        await RunGpmc(login, target => Gpmc.SetApply(target, gpo.Id, name, apply), stop);
        ForgetGpoDetail(gpo.Id);
    }

    public async Task<GpoBackupView> BackupGpo(string id, string? comment, GpoLogin login, string by, CancellationToken stop)
    {
        var gpo = await FindGpo(id, stop);
        Directory.CreateDirectory(BackupFolder);
        var note = PlainText.Trimmed(comment) ?? "";
        var backup = await RunGpmc(login, target => Gpmc.Backup(target, gpo.Id, BackupFolder, note), stop);

        lock (backupMakers.Gate)
        {
            var makers = backupMakers.Read();
            makers[backup.Id] = by;
            backupMakers.Save(makers);
        }

        return ToBackup(backup, by);
    }

    public async Task<(int Done, List<string> Failed)> BackupAll(
        string? comment,
        GpoLogin login,
        string by,
        CancellationToken stop)
    {
        List<GpoView> gpos;
        using (var ldap = await Open(stop))
        {
            gpos = await ReadGpos(ldap, stop);
        }

        var failed = new List<string>();
        foreach (var gpo in gpos)
        {
            try
            {
                await BackupGpo(gpo.Id, comment, login, by, stop);
            }
            catch (ToolProblem)
            {
                failed.Add(gpo.Name);
            }
        }

        return (gpos.Count - failed.Count, failed);
    }

    public async Task<string> RestoreGpo(string backup, GpoLogin login, string by, CancellationToken stop)
    {
        var kept = ReadBackups().Find(one => string.Equals(one.Id, backup.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new ToolProblem("The backup no longer exists.", StatusCodes.Status404NotFound);

        try
        {
            var note = $"Automatic backup before restoring the backup from {kept.At:yyyy-MM-dd HH:mm} UTC";
            await BackupGpo(kept.Gpo, note, login, by, stop);
        }
        catch (ToolProblem e) when (e.Status == StatusCodes.Status404NotFound)
        {
            // deleted since, it comes back with the same ID
        }

        var id = await RunGpmc(login, target => Gpmc.Restore(target, BackupFolder, kept.Id), stop);
        ForgetGpoDetail(kept.Gpo);
        return id;
    }

    // GPMC leaves the links behind when it deletes a GPO
    private static async Task RemoveLinks(ILdap ldap, string gpo, CancellationToken stop)
    {
        var filter = $"(gPLink=*{Ldap.EscapeFilter(gpo)}*)";
        var places = await ldap.Find(ldap.BaseDn, filter, true, ["gPLink"], Ldap.WholeDomain, stop);
        foreach (var place in places)
        {
            var links = GpoLinks.Parse(place.Text("gPLink"));
            links.RemoveAll(link => IsLinkOf(link, gpo));
            await ldap.Modify(place.Dn, [new(LdapChange.Replace, "gPLink", GpoLinks.Build(links))], stop);
        }
    }

    private List<GpoBackupView> ReadBackups()
    {
        lock (backupMakers.Gate)
        {
            var makers = backupMakers.Read();
            return [.. Gpmc.Backups(BackupFolder)
                .Select(backup => ToBackup(backup, makers.GetValueOrDefault(backup.Id)))
                .OrderByDescending(backup => backup.At)];
        }
    }

    private static GpoBackupView ToBackup(GpmcBackup backup, string? by) =>
        new(backup.Id, backup.Gpo, backup.Name, backup.At, by, backup.Comment);
}
