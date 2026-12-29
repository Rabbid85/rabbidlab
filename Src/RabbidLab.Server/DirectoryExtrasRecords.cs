namespace RabbidLab.Server;

/// <summary>a printer some print server published in AD</summary>
public sealed record AdPrinter(
    string Name,
    string? Server,
    string? Share,
    string? Driver,
    string? Location,
    string? Description,
    string? Port);

/// <summary>a server to ask for its printers, Host is the full name to reach it by</summary>
public sealed record AdServer(string Name, string Host);

/// <summary>Now is null when nobody read it, for a group's member it's who came or went</summary>
public sealed record AdAttributeChange(
    string Name,
    DateTime At,
    string? Dc,
    List<string>? Now,
    bool Removed = false);

/// <summary>What is made, changed, restored or deleted</summary>
public sealed record AdChange(
    string Dn,
    string Name,
    string Kind,
    string Where,
    DateTime At,
    string What,
    List<AdAttributeChange> Attributes,
    string? Guid = null);

public sealed record DeletedObject(
    string Dn,
    string Name,
    string Kind,
    string? WasIn,
    DateTime? Deleted,
    string? Username);

/// <summary>Lifetime is in days, More means there's more in the bin than this</summary>
public sealed record RecycleState(
    bool On,
    int Lifetime,
    List<DeletedObject> Items,
    string? Problem,
    bool More = false);

public sealed record AdPlaceItem(
    string Dn,
    string Name,
    string Kind,
    bool Opens,
    string? Description);

/// <summary>one spot in the tree and what sits right in it</summary>
public sealed record AdPlace(
    string Dn,
    string Name,
    string Path,
    string? Parent,
    List<AdPlaceItem> Items,
    bool More);

/// <summary>Set is false for the ones it could have but doesn't, Raw is what Edit puts in the box, Why is why it can't be edited</summary>
public sealed record AdAttribute(
    string Name,
    List<string> Values,
    bool Hidden,
    string Type = "",
    bool Set = true,
    bool Editable = false,
    bool Single = false,
    List<string>? Raw = null,
    string? Why = null);

public sealed record AdObject(
    string Dn,
    string Name,
    string Kind,
    List<AdAttribute> Attributes);

/// <summary>no values clears it</summary>
public sealed record AttributeForm(string? Dn, string? Name, List<string?>? Values);

/// <summary>browsing during setup, with the sign-in typed there</summary>
public sealed record LookBrowseForm(string? Domain, string? Username, string? Password, string? Dn);

/// <summary>an account setup could use as the service account</summary>
public sealed record AdAccountHit(
    string Username,
    string? Name,
    string? Description,
    string Where,
    bool Enabled);

public sealed record DnForm(string? Dn);
