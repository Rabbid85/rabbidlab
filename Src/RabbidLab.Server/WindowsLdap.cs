using System.DirectoryServices.Protocols;
using System.Globalization;
using System.Net;
using System.Text;

namespace RabbidLab.Server;

/// <summary>Kerberos or NTLM, signed and sealed, so passwords work without a certificate</summary>
internal sealed class WindowsLdap(LdapConnection ldap, string baseDn) : ILdap
{
    private const int WrongPassword = 49;
    private const int ServerDown = 81;

    public string BaseDn { get; } = baseDn;

    public bool Encrypted => true;

    /// <summary>no name means as this computer, null means the sign-in was refused</summary>
    public static ILdap? Open(string domain, string host, string name, string? password)
    {
        var ldap = name.Length == 0
            ? new LdapConnection(Server(domain, host))
            : new LdapConnection(Server(domain, host), Credential(domain, name, password));

        var isOpen = false;
        try
        {
            ldap.AuthType = AuthType.Negotiate;
            ldap.Timeout = TimeSpan.FromSeconds(30);
            ldap.SessionOptions.ProtocolVersion = 3;
            ldap.SessionOptions.Signing = true;
            ldap.SessionOptions.Sealing = true;
            ldap.SessionOptions.ReferralChasing = ReferralChasingOptions.None;
            ldap.Bind();

            var baseDn = ReadBaseDn(ldap) ?? throw new DirectoryProblem($"{domain} did not return its default naming context.");
            var connection = new WindowsLdap(ldap, baseDn);
            isOpen = true;
            return connection;
        }
        catch (LdapException e) when (e.ErrorCode == ServerDown)
        {
            throw new DirectoryProblem($"Could not reach {host}. Check the name.");
        }
        catch (LdapException e) when (e.ErrorCode == WrongPassword || name.Length == 0)
        {
            return null;
        }
        catch (LdapException e)
        {
            throw new DirectoryProblem($"{domain} rejected the sign-in: {e.Message.TrimEnd('.')}.");
        }
        catch (DirectoryException e)
        {
            throw new DirectoryProblem($"Could not read {domain}: {e.Message.TrimEnd('.')}.");
        }
        finally
        {
            if (!isOpen)
            {
                ldap.Dispose();
            }
        }
    }

    public Task<List<LdapRow>> Find(string root, string filter, bool subtree, string[] attributes, int limit, CancellationToken stop)
    {
        var request = new SearchRequest(root, filter, subtree ? SearchScope.Subtree : SearchScope.Base, attributes);

        // without this AD wants rights to the owner and the audit part too
        if (attributes.Contains("nTSecurityDescriptor", StringComparer.OrdinalIgnoreCase))
        {
            request.Controls.Add(new SecurityDescriptorFlagControl(SecurityMasks.Dacl));
        }

        return Search(request, limit, stop);
    }

    public Task<List<LdapRow>> FindDeleted(string root, string filter, bool subtree, string[] attributes, int limit, CancellationToken stop)
    {
        var request = new SearchRequest(root, filter, subtree ? SearchScope.Subtree : SearchScope.Base, attributes);
        request.Controls.Add(new ShowDeletedControl());
        return Search(request, limit, stop);
    }

    public Task<List<LdapRow>> FindChildren(string dn, string[] attributes, int limit, CancellationToken stop) =>
        Search(new SearchRequest(dn, "(objectClass=*)", SearchScope.OneLevel, attributes), limit, stop);

    public Task<Dictionary<string, byte[][]>?> ReadAll(string dn, CancellationToken stop) => Task.Run(() =>
    {
        var request = new SearchRequest(dn, "(objectClass=*)", SearchScope.Base, "*");
        if (Send(request, "read") is not SearchResponse { Entries.Count: > 0 } response)
        {
            return null;
        }

        var attributes = response.Entries[0].Attributes;
        var all = new Dictionary<string, byte[][]>(StringComparer.OrdinalIgnoreCase);
        foreach (string key in attributes.AttributeNames)
        {
            // the key is all lower case, the attribute knows its real spelling
            var attribute = attributes[key];
            all[attribute.Name ?? key] = [.. attribute.GetValues(typeof(byte[])).Cast<byte[]>()];
        }

        return all;
    }, stop);

    public Task Add(string dn, IReadOnlyDictionary<string, object[]> attributes, CancellationToken stop) =>
        SendChange(new AddRequest(dn, [.. attributes.Select(a => new DirectoryAttribute(a.Key, a.Value))]), stop);

    public Task Modify(string dn, IReadOnlyList<LdapMod> changes, CancellationToken stop) =>
        SendChange(new ModifyRequest(dn, [.. changes.Select(Modification)]), stop);

    public Task Delete(string dn, CancellationToken stop)
    {
        var request = new DeleteRequest(dn);
        request.Controls.Add(new TreeDeleteControl());
        return SendChange(request, stop);
    }

    public Task WriteDacl(string dn, byte[] descriptor, CancellationToken stop)
    {
        var request = new ModifyRequest(dn, DirectoryAttributeOperation.Replace, "nTSecurityDescriptor", descriptor);
        request.Controls.Add(new SecurityDescriptorFlagControl(SecurityMasks.Dacl));
        return SendChange(request, stop);
    }

    public Task Rename(string dn, string rdn, string parent, CancellationToken stop) =>
        SendChange(new ModifyDNRequest(dn, parent, rdn) { DeleteOldRdn = true }, stop);

    public Task Restore(string dn, string newDn, CancellationToken stop)
    {
        var request = new ModifyRequest(
            dn,
            Modification(new LdapMod(LdapChange.Delete, "isDeleted")),
            Modification(new LdapMod(LdapChange.Replace, "distinguishedName", newDn)));
        request.Controls.Add(new ShowDeletedControl());
        return SendChange(request, stop);
    }

    public Task<string?> WhoAmI(CancellationToken stop) => Task.Run(() =>
    {
        try
        {
            var response = Send(new ExtendedRequest(Ldap.WhoAmIOid), "queried") as ExtendedResponse;
            return response?.ResponseValue is { Length: > 0 } value ? Encoding.UTF8.GetString(value) : null;
        }
        catch (LdapRefused)
        {
            return null;
        }
    }, stop);

    public void Dispose() => ldap.Dispose();

    // with only the domain name Windows picks a domain controller itself
    private static LdapDirectoryIdentifier Server(string domain, string host) =>
        string.Equals(host, domain, StringComparison.OrdinalIgnoreCase)
            ? new LdapDirectoryIdentifier(domain, 389, false, false)
            : new LdapDirectoryIdentifier(host, 389, true, false);

    private static NetworkCredential Credential(string domain, string name, string? password)
    {
        if (name.Contains('\\'))
        {
            return new NetworkCredential(Ldap.Account(name), password, name[..name.IndexOf('\\')]);
        }

        return name.Contains('@') ? new NetworkCredential(name, password) : new NetworkCredential(name, password, domain);
    }

    private static string? ReadBaseDn(LdapConnection ldap)
    {
        const string Attribute = "defaultNamingContext";
        var response = (SearchResponse) ldap.SendRequest(new SearchRequest("", "(objectClass=*)", SearchScope.Base, Attribute));
        if (response.Entries.Count == 0 || !response.Entries[0].Attributes.Contains(Attribute))
        {
            return null;
        }

        return response.Entries[0].Attributes[Attribute][0] as string;
    }

    private Task<List<LdapRow>> Search(SearchRequest request, int limit, CancellationToken stop) =>
        Task.Run(() => limit <= Ldap.PageSize ? ReadOnce(request, limit) : ReadPages(request, limit, stop), stop);

    private List<LdapRow> ReadOnce(SearchRequest request, int limit)
    {
        request.SizeLimit = limit;
        return Send(request, "searched") is SearchResponse response ? [.. Rows(response)] : [];
    }

    private List<LdapRow> ReadPages(SearchRequest request, int limit, CancellationToken stop)
    {
        var page = new PageResultRequestControl(Ldap.PageSize);
        request.Controls.Add(page);

        var rows = new List<LdapRow>();
        while (rows.Count < limit && Send(request, "searched") is SearchResponse response)
        {
            rows.AddRange(Rows(response));
            stop.ThrowIfCancellationRequested();

            // an empty cookie means that was the last page
            page.Cookie = response.Controls.OfType<PageResultResponseControl>().FirstOrDefault()?.Cookie ?? [];
            if (page.Cookie.Length == 0)
            {
                break;
            }
        }

        return [.. rows.Take(limit)];
    }

    private static IEnumerable<LdapRow> Rows(SearchResponse response)
    {
        foreach (SearchResultEntry entry in response.Entries)
        {
            var values = new Dictionary<string, object[]>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in entry.Attributes.AttributeNames)
            {
                values[name] = entry.Attributes[name].GetValues(Ldap.IsBinary(name) ? typeof(byte[]) : typeof(string));
            }

            yield return new LdapRow(entry.DistinguishedName, values);
        }
    }

    private Task SendChange(DirectoryRequest request, CancellationToken stop) =>
        Task.Run(() => { Send(request, "changed"); }, stop);

    // null when the place to search isn't there
    private DirectoryResponse? Send(DirectoryRequest request, string action)
    {
        try
        {
            return ldap.SendRequest(request);
        }
        catch (DirectoryOperationException e) when (request is SearchRequest && e.Response?.ResultCode == ResultCode.SizeLimitExceeded)
        {
            // asked for 40, there were more, the 40 are in here
            return e.Response;
        }
        catch (DirectoryOperationException e) when (request is SearchRequest && e.Response?.ResultCode == ResultCode.NoSuchObject)
        {
            return null;
        }
        catch (DirectoryOperationException e)
        {
            var code = e.Response?.ResultCode ?? ResultCode.Other;
            var message = e.Response?.ErrorMessage is { Length: > 0 } fromServer ? fromServer : e.Message;
            throw new LdapRefused((int) code, Ldap.CleanMessage(message));
        }
        catch (DirectoryException e)
        {
            throw new DirectoryProblem($"Active Directory could not be {action}: {e.Message.TrimEnd('.')}.");
        }
    }

    private static DirectoryAttributeModification Modification(LdapMod change)
    {
        var modification = new DirectoryAttributeModification
        {
            Name = change.Attribute,
            Operation = change.Change switch
            {
                LdapChange.Add => DirectoryAttributeOperation.Add,
                LdapChange.Delete => DirectoryAttributeOperation.Delete,
                _ => DirectoryAttributeOperation.Replace,
            },
        };

        foreach (var value in change.Values)
        {
            if (value is byte[] bytes)
            {
                modification.Add(bytes);
            }
            else
            {
                modification.Add(Convert.ToString(value, CultureInfo.InvariantCulture)!);
            }
        }

        return modification;
    }
}
