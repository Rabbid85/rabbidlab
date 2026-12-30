using System.Buffers.Binary;

namespace RabbidLab.Server;

/// <summary>an allow entry for an AD object, the way Windows stores it</summary>
public sealed record AccessEntry(byte Flags, uint Rights, byte[] Sid, Guid? ObjectType = null, Guid? InheritedType = null)
{
    internal const byte AllowedObject = 0x05;
    internal const byte DeniedObject = 0x06;
    internal const uint HasObjectType = 0x1;
    internal const uint HasInheritedType = 0x2;

    // type, flags, size, rights and which GUIDs follow
    internal const int HeaderSize = 12;
    internal const int GuidSize = 16;

    public byte[] ToBytes()
    {
        var guids = new[] { ObjectType, InheritedType }.OfType<Guid>().ToList();
        var size = HeaderSize + guids.Count * GuidSize + Sid.Length;
        var present = (ObjectType is null ? 0 : HasObjectType) | (InheritedType is null ? 0 : HasInheritedType);
        var entry = new byte[size];
        entry[0] = AllowedObject;
        entry[1] = Flags;
        BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(2), (ushort) size);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(4), Rights);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(8), present);

        var at = HeaderSize;
        foreach (var guid in guids)
        {
            guid.ToByteArray().CopyTo(entry, at);
            at += GuidSize;
        }

        Sid.CopyTo(entry, at);
        return entry;
    }
}

/// <summary>edits who may do what on an AD object. By hand, .NET's own classes only work on Windows and we run in Docker too</summary>
public static class Dacl
{
    private static readonly Guid UserClass = new("bf967aba-0de6-11d0-a285-00aa003049e2");
    private static readonly Guid GroupClass = new("bf967a9c-0de6-11d0-a285-00aa003049e2");
    private static readonly Guid ComputerClass = new("bf967a86-0de6-11d0-a285-00aa003049e2");
    private static readonly Guid ChangePassword = new("ab721a53-1e2f-11d0-9819-00aa0040529b");

    private const byte ContainerInherit = 0x02;
    private const byte InheritOnly = 0x08;
    private const byte Inherited = 0x10;
    private const uint CreateChild = 0x1;
    private const uint DeleteChild = 0x2;
    private const uint ControlAccess = 0x100;
    private const uint FullControl = 0x000F01FF;

    private static readonly byte[] Everyone = [1, 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0];
    private static readonly byte[] Self = [1, 1, 0, 0, 0, 0, 0, 5, 10, 0, 0, 0];

    /// <summary>create, delete and fully manage users, groups and computers, same as Delegate Control</summary>
    public static List<byte[]> Delegation(byte[] sid)
    {
        var entries = new List<byte[]>();
        foreach (var type in new[] { UserClass, GroupClass, ComputerClass })
        {
            entries.Add(new AccessEntry(ContainerInherit, CreateChild | DeleteChild, sid, ObjectType: type).ToBytes());
            entries.Add(new AccessEntry(ContainerInherit | InheritOnly, FullControl, sid, InheritedType: type).ToBytes());
        }

        return entries;
    }

    /// <summary>after its own entries and before the inherited ones, whatever is there already isn't added twice</summary>
    public static byte[] Grant(byte[] descriptor, IReadOnlyList<byte[]> entries)
    {
        var parts = SecurityDescriptor.Read(descriptor);
        var missing = entries.Where(e => !parts.Entries.Exists(a => a.AsSpan().SequenceEqual(e))).ToList();
        parts.Entries.InsertRange(FirstInherited(parts.Entries), missing);
        return parts.ToBytes();
    }

    /// <summary>User cannot change password in Active Directory Users and Computers</summary>
    public static bool CannotChangePassword(byte[] descriptor) =>
        SecurityDescriptor.EntriesIn(descriptor).Exists(e => IsPasswordEntry(e) && e[0] == AccessEntry.DeniedObject);

    /// <summary>denied to Everyone and SELF, or allowed again. Denies go first, Windows wants it in that order</summary>
    public static byte[] SetCannotChangePassword(byte[] descriptor, bool on)
    {
        var parts = SecurityDescriptor.Read(descriptor);
        parts.Entries.RemoveAll(IsPasswordEntry);

        var everyone = new AccessEntry(0, ControlAccess, Everyone, ChangePassword).ToBytes();
        var self = new AccessEntry(0, ControlAccess, Self, ChangePassword).ToBytes();
        if (on)
        {
            everyone[0] = AccessEntry.DeniedObject;
            self[0] = AccessEntry.DeniedObject;
        }

        parts.Entries.InsertRange(on ? 0 : FirstInherited(parts.Entries), [everyone, self]);
        return parts.ToBytes();
    }

    private static bool IsPasswordEntry(byte[] entry)
    {
        const int WithObjectType = AccessEntry.HeaderSize + AccessEntry.GuidSize;
        var isForObject = entry[0] is AccessEntry.AllowedObject or AccessEntry.DeniedObject;
        if (entry.Length < WithObjectType || !isForObject || IsInherited(entry))
        {
            return false;
        }

        var present = BinaryPrimitives.ReadUInt32LittleEndian(entry.AsSpan(8));
        if ((present & AccessEntry.HasObjectType) == 0 || new Guid(entry.AsSpan(AccessEntry.HeaderSize, AccessEntry.GuidSize)) != ChangePassword)
        {
            return false;
        }

        var sidAt = WithObjectType + ((present & AccessEntry.HasInheritedType) != 0 ? AccessEntry.GuidSize : 0);
        var sid = entry.AsSpan(Math.Min(sidAt, entry.Length));
        return sid.SequenceEqual(Everyone) || sid.SequenceEqual(Self);
    }

    private static bool IsInherited(byte[] entry) => (entry[1] & Inherited) != 0;

    private static int FirstInherited(List<byte[]> entries)
    {
        var at = entries.FindIndex(IsInherited);
        return at < 0 ? entries.Count : at;
    }
}
