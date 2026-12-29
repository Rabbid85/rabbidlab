namespace RabbidLab.Server;

/// <summary>an open connection to AD, signed in as one account</summary>
public interface ILdap : IDisposable
{
    string BaseDn { get; }

    /// <summary>AD won't set a password without this</summary>
    bool Encrypted { get; }

    /// <summary>empty when root isn't there, not an error</summary>
    Task<List<LdapRow>> Find(string root, string filter, bool subtree, string[] attributes, int limit, CancellationToken stop);

    /// <summary>same as Find, but it sees the Recycle Bin too</summary>
    Task<List<LdapRow>> FindDeleted(string root, string filter, bool subtree, string[] attributes, int limit, CancellationToken stop);

    /// <summary>one level down, not the whole tree</summary>
    Task<List<LdapRow>> FindChildren(string dn, string[] attributes, int limit, CancellationToken stop);

    /// <summary>all as bytes, some of them are binary</summary>
    Task<Dictionary<string, byte[][]>?> ReadAll(string dn, CancellationToken stop);

    Task Add(string dn, IReadOnlyDictionary<string, object[]> attributes, CancellationToken stop);

    Task Modify(string dn, IReadOnlyList<LdapMod> changes, CancellationToken stop);

    /// <summary>takes everything under it too, some accounts have containers of their own</summary>
    Task Delete(string dn, CancellationToken stop);

    Task WriteDacl(string dn, byte[] descriptor, CancellationToken stop);

    /// <summary>also moves it, rdn is the new CN=... and parent where it goes</summary>
    Task Rename(string dn, string rdn, string parent, CancellationToken stop);

    /// <summary>brings it back from the Recycle Bin as newDn</summary>
    Task Restore(string dn, string newDn, CancellationToken stop);

    /// <summary>u:DOMAIN\name, null when the server won't say</summary>
    Task<string?> WhoAmI(CancellationToken stop);
}

/// <summary>signs in to a domain controller, tests pass their own</summary>
public delegate Task<ILdap?> LdapOpener(string domain, string host, string username, string password, CancellationToken stop);
