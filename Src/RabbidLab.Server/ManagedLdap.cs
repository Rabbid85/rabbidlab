using System.Globalization;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using Novell.Directory.Ldap;
using Novell.Directory.Ldap.Controls;

namespace RabbidLab.Server;

/// <summary>for Docker and Linux: LDAPS, then StartTLS, then plain LDAP, where passwords can't be set</summary>
internal sealed class ManagedLdap(LdapConnection ldap, string baseDn, bool isEncrypted) : ILdap
{
    private const string DaclOnlyOid = "1.2.840.113556.1.4.801";
    private const string TreeDeleteOid = "1.2.840.113556.1.4.805";
    private const string ShowDeletedOid = "1.2.840.113556.1.4.417";

    // SEQUENCE { INTEGER 4 }, 4 is the DACL
    private static readonly byte[] DaclFlag = [0x30, 0x03, 0x02, 0x01, 0x04];

    private enum Transport
    {
        Ldaps,
        StartTls,
        Plain,
    }

    public string BaseDn { get; } = baseDn;

    public bool Encrypted { get; } = isEncrypted;

    /// <summary>no bindAs means anonymous, null means a wrong password</summary>
    public static async Task<ILdap?> Open(string domain, string host, string? bindAs, string? password, CancellationToken stop)
    {
        var problem = "";
        foreach (var transport in Enum.GetValues<Transport>())
        {
            var options = new LdapConnectionOptions();
            if (transport == Transport.Ldaps)
            {
                options.UseSsl();
            }

            var connection = new LdapConnection(options) { ConnectionTimeout = 5000 };
            var isOpen = false;
            try
            {
                await connection.ConnectAsync(host, transport == Transport.Ldaps ? 636 : 389, stop);
                if (transport == Transport.StartTls)
                {
                    await connection.StartTlsAsync(stop);
                }

                if (bindAs is not null)
                {
                    await connection.BindAsync(bindAs, password ?? "", stop);
                }

                var baseDn = await ReadBaseDn(connection, stop)
                    ?? throw new DirectoryProblem($"{domain} did not return its default naming context.");
                var opened = new ManagedLdap(connection, baseDn, transport != Transport.Plain);
                isOpen = true;
                return opened;
            }
            catch (LdapException e) when (e.ResultCode == LdapException.InvalidCredentials)
            {
                return null;
            }
            catch (Exception e) when (IsWorthNextTry(e, transport))
            {
                if (IsUnknownHost(e))
                {
                    throw new DirectoryProblem($"{host} was not found. Check the name.");
                }

                problem = NeedsEncryption(e)
                    ? $"{host} requires an encrypted connection, and both LDAPS and StartTLS failed. Install a certificate on the domain controllers that this computer trusts."
                    : $"Could not reach {host}: {Message(e)}.";
            }
            finally
            {
                if (!isOpen)
                {
                    connection.Dispose();
                }
            }
        }

        throw new DirectoryProblem(problem);
    }

    public Task<List<LdapRow>> Find(string root, string filter, bool subtree, string[] attributes, int limit, CancellationToken stop)
    {
        // without this AD wants rights to the owner and the audit part too
        var hasDescriptor = attributes.Contains("nTSecurityDescriptor", StringComparer.OrdinalIgnoreCase);
        LdapControl[] controls = hasDescriptor ? [new LdapControl(DaclOnlyOid, true, DaclFlag)] : [];
        return Search(new Query(root, ScopeOf(subtree), filter, attributes, controls), limit, stop);
    }

    public Task<List<LdapRow>> FindDeleted(string root, string filter, bool subtree, string[] attributes, int limit, CancellationToken stop)
    {
        LdapControl[] controls = [new LdapControl(ShowDeletedOid, true, null)];
        return Search(new Query(root, ScopeOf(subtree), filter, attributes, controls), limit, stop);
    }

    public Task<List<LdapRow>> FindChildren(string dn, string[] attributes, int limit, CancellationToken stop) =>
        Search(new Query(dn, LdapConnection.ScopeOne, "(objectClass=*)", attributes, []), limit, stop);

    public async Task<Dictionary<string, byte[][]>?> ReadAll(string dn, CancellationToken stop)
    {
        try
        {
            var results = await ldap.SearchAsync(dn, LdapConnection.ScopeBase, "(objectClass=*)", ["*"], false, stop);
            if (!await results.HasMoreAsync(stop))
            {
                return null;
            }

            var entry = await results.NextAsync(stop);
            return entry.GetAttributeSet().Values.ToDictionary(a => a.Name, a => a.ByteValueArray, StringComparer.OrdinalIgnoreCase);
        }
        catch (LdapException e) when (e.ResultCode == LdapException.NoSuchObject)
        {
            return null;
        }
        catch (Exception e) when (Translate(e) is { } translated)
        {
            throw translated;
        }
    }

    public Task Add(string dn, IReadOnlyDictionary<string, object[]> attributes, CancellationToken stop)
    {
        var set = new LdapAttributeSet();
        foreach (var (name, values) in attributes)
        {
            set.Add(Attribute(name, values));
        }

        return Run(() => ldap.AddAsync(new LdapEntry(dn, set), stop));
    }

    public Task Modify(string dn, IReadOnlyList<LdapMod> changes, CancellationToken stop) =>
        Run(() => ldap.ModifyAsync(dn, [.. changes.Select(Modification)], stop));

    public Task Delete(string dn, CancellationToken stop) =>
        Run(() => ldap.DeleteAsync(dn, With(new LdapControl(TreeDeleteOid, true, null)), stop));

    public Task WriteDacl(string dn, byte[] descriptor, CancellationToken stop)
    {
        var change = new LdapMod(LdapChange.Replace, "nTSecurityDescriptor", descriptor);
        return Run(() => ldap.ModifyAsync(dn, Modification(change), With(new LdapControl(DaclOnlyOid, true, DaclFlag)), stop));
    }

    public Task Rename(string dn, string rdn, string parent, CancellationToken stop) =>
        Run(() => ldap.RenameAsync(dn, rdn, parent, true, stop));

    public Task Restore(string dn, string newDn, CancellationToken stop)
    {
        LdapModification[] changes =
        [
            Modification(new LdapMod(LdapChange.Delete, "isDeleted")),
            Modification(new LdapMod(LdapChange.Replace, "distinguishedName", newDn)),
        ];
        return Run(() => ldap.ModifyAsync(dn, changes, With(new LdapControl(ShowDeletedOid, true, null)), stop));
    }

    public async Task<string?> WhoAmI(CancellationToken stop)
    {
        try
        {
            var response = await ldap.ExtendedOperationAsync(new LdapExtendedOperation(Ldap.WhoAmIOid, null), stop);
            return response?.Value is { Length: > 0 } value ? Encoding.UTF8.GetString(value) : null;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // no answer is fine, a dead connection isn't
            return Translate(e) is DirectoryProblem lost ? throw lost : null;
        }
    }

    public void Dispose() => ldap.Dispose();

    private static async Task<string?> ReadBaseDn(LdapConnection connection, CancellationToken stop)
    {
        const string Name = "defaultNamingContext";
        var root = await connection.ReadAsync("", [Name], stop);
        return root.GetAttributeSet().Values.FirstOrDefault(a => a.Name.Equals(Name, StringComparison.OrdinalIgnoreCase))?.StringValue;
    }

    // StartTLS is only a try on the way to plain LDAP, whatever breaks it
    private static bool IsWorthNextTry(Exception e, Transport transport) =>
        transport == Transport.StartTls
            ? e is not (OperationCanceledException or DirectoryProblem)
            : e is LdapException or SocketException or IOException or AuthenticationException or TimeoutException;

    private static bool IsUnknownHost(Exception e) =>
        Causes(e).OfType<SocketException>().Any(x => x.SocketErrorCode is SocketError.HostNotFound or SocketError.NoData);

    private static bool NeedsEncryption(Exception e) =>
        e is LdapException { ResultCode: LdapException.StrongAuthRequired or LdapException.ConfidentialityRequired };

    private static int ScopeOf(bool subtree) => subtree ? LdapConnection.ScopeSub : LdapConnection.ScopeBase;

    private sealed record Query(string Root, int Scope, string Filter, string[] Attributes, LdapControl[] Controls);

    private async Task<List<LdapRow>> Search(Query query, int limit, CancellationToken stop)
    {
        var rows = new List<LdapRow>();
        byte[] cookie = [];

        do
        {
            var constraints = new LdapSearchConstraints { ReferralFollowing = false };
            if (limit <= Ldap.PageSize)
            {
                constraints.MaxResults = limit;
                constraints.SetControls(query.Controls);
            }
            else
            {
                constraints.MaxResults = 0;
                constraints.SetControls([.. query.Controls, new SimplePagedResultsControl(Ldap.PageSize, cookie)]);
            }

            try
            {
                var results = await ldap.SearchAsync(query.Root, query.Scope, query.Filter, query.Attributes, false, constraints, stop);
                await ReadInto(rows, results, stop);

                // an empty cookie means that was the last page
                cookie = results.ResponseControls?.OfType<SimplePagedResultsControl>().FirstOrDefault()?.Cookie ?? [];
            }
            catch (LdapException e) when (e.ResultCode == LdapException.NoSuchObject)
            {
                return [];
            }
            catch (Exception e) when (Translate(e) is { } translated)
            {
                throw translated;
            }
        }
        while (cookie.Length > 0 && rows.Count < limit);

        return [.. rows.Take(limit)];
    }

    private static async Task ReadInto(List<LdapRow> rows, ILdapSearchResults results, CancellationToken stop)
    {
        while (await results.HasMoreAsync(stop))
        {
            try
            {
                var entry = await results.NextAsync(stop);
                var values = new Dictionary<string, object[]>(StringComparer.OrdinalIgnoreCase);
                foreach (var attribute in entry.GetAttributeSet().Values)
                {
                    values[attribute.Name] = Ldap.IsBinary(attribute.Name)
                        ? [.. attribute.ByteValueArray]
                        : [.. attribute.StringValueArray];
                }

                rows.Add(new LdapRow(entry.Dn, values));
            }
            catch (LdapReferralException)
            {
                // another domain's part of the forest
            }
            catch (LdapException e) when (e.ResultCode == LdapException.SizeLimitExceeded)
            {
                return;
            }
        }
    }

    private static LdapConstraints With(LdapControl control)
    {
        var constraints = new LdapConstraints();
        constraints.SetControls(control);
        return constraints;
    }

    private static LdapModification Modification(LdapMod change)
    {
        var operation = change.Change switch
        {
            LdapChange.Add => LdapModification.Add,
            LdapChange.Delete => LdapModification.Delete,
            _ => LdapModification.Replace,
        };
        return new LdapModification(operation, Attribute(change.Attribute, change.Values));
    }

    private static LdapAttribute Attribute(string name, object[] values)
    {
        var attribute = new LdapAttribute(name);
        foreach (var value in values)
        {
            if (value is byte[] bytes)
            {
                attribute.AddValue(bytes);
            }
            else
            {
                attribute.AddValue(Convert.ToString(value, CultureInfo.InvariantCulture)!);
            }
        }

        return attribute;
    }

    private static async Task Run(Func<Task> change)
    {
        try
        {
            await change();
        }
        catch (Exception e) when (Translate(e) is { } translated)
        {
            throw translated;
        }
    }

    // DirectoryProblem for a lost connection, LdapRefused for a no, null for anything else
    private static Exception? Translate(Exception e) => e switch
    {
        LdapException { ResultCode: LdapException.ServerDown or LdapException.ConnectError or LdapException.LdapTimeout } => Lost(e),
        IOException or SocketException or ObjectDisposedException => Lost(e),
        LdapException refused => new LdapRefused(refused.ResultCode, Message(refused)),
        _ => null,
    };

    private static DirectoryProblem Lost(Exception e) => new($"Could not reach Active Directory: {Message(e)}.");

    // AD's own words when there are any, the network's otherwise
    private static string Message(Exception e)
    {
        if (e is LdapException { LdapErrorMessage: { Length: > 0 } fromServer })
        {
            return Ldap.CleanMessage(fromServer);
        }

        var cause = Causes(e).LastOrDefault(x => x is not LdapException);
        return Ldap.CleanMessage(cause?.Message ?? e.Message);
    }

    private static IEnumerable<Exception> Causes(Exception e)
    {
        for (var cause = e; cause is not null; cause = cause.InnerException)
        {
            yield return cause;
        }
    }
}
