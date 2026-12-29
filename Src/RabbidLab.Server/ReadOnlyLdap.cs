namespace RabbidLab.Server;

/// <summary>reads go through, every change gets why instead</summary>
public sealed class ReadOnlyLdap(ILdap inner, string why) : ILdap
{
    public string BaseDn => inner.BaseDn;

    public bool Encrypted => inner.Encrypted;

    public Task<List<LdapRow>> Find(string root, string filter, bool subtree, string[] attributes, int limit, CancellationToken stop) =>
        inner.Find(root, filter, subtree, attributes, limit, stop);

    public Task<List<LdapRow>> FindDeleted(
        string root,
        string filter,
        bool subtree,
        string[] attributes,
        int limit,
        CancellationToken stop) =>
        inner.FindDeleted(root, filter, subtree, attributes, limit, stop);

    public Task<List<LdapRow>> FindChildren(string dn, string[] attributes, int limit, CancellationToken stop) =>
        inner.FindChildren(dn, attributes, limit, stop);

    public Task<Dictionary<string, byte[][]>?> ReadAll(string dn, CancellationToken stop) => inner.ReadAll(dn, stop);

    public Task<string?> WhoAmI(CancellationToken stop) => inner.WhoAmI(stop);

    public Task Add(string dn, IReadOnlyDictionary<string, object[]> attributes, CancellationToken stop) => Refuse();

    public Task Modify(string dn, IReadOnlyList<LdapMod> changes, CancellationToken stop) => Refuse();

    public Task Delete(string dn, CancellationToken stop) => Refuse();

    public Task WriteDacl(string dn, byte[] descriptor, CancellationToken stop) => Refuse();

    public Task Rename(string dn, string rdn, string parent, CancellationToken stop) => Refuse();

    public Task Restore(string dn, string newDn, CancellationToken stop) => Refuse();

    public void Dispose() => inner.Dispose();

    private Task Refuse() => throw new ToolProblem(why, StatusCodes.Status409Conflict);
}
