namespace RabbidLab.Server;

/// <summary>one request's connection to AD, with the setup it runs under</summary>
internal sealed record AdSession(ILdap Connection, DirectoryToolsFile Setup, CancellationToken Stop) : IDisposable
{
    public string BaseDn => Connection.BaseDn;

    public string Domain => Setup.Domain!;

    public string Account => Setup.Account!;

    public string Scope => Setup.Scope!;

    public Task<LdapRow?> Read(string dn, params string[] attributes) => Connection.Read(dn, attributes, Stop);

    public Task<LdapRow?> FindFirst(string filter, params string[] attributes) => Connection.FindFirst(filter, attributes, Stop);

    /// <summary>the whole domain, a page at most</summary>
    public Task<List<LdapRow>> FindAll(string filter, params string[] attributes) =>
        Connection.Find(BaseDn, filter, true, attributes, Ldap.PageSize, Stop);

    /// <summary>Lab / People, empty for the domain itself</summary>
    public string PathOf(string dn) => Ldap.Path(dn, BaseDn);

    /// <summary>Lab / People, or the domain's name for the domain itself</summary>
    public string PlaceName(string dn) => PathOf(dn) is { Length: > 0 } path ? path : Domain;

    /// <summary>for sentences, the whole domain reads as all of contoso.com</summary>
    public string ScopeName(string dn) => DirectoryTools.ScopeName(dn, BaseDn, Domain);

    public void Dispose() => Connection.Dispose();
}
