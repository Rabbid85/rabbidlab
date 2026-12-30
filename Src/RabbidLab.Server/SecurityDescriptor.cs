using System.Buffers.Binary;

namespace RabbidLab.Server;

/// <summary>an nTSecurityDescriptor taken apart, change Entries and put it back together</summary>
internal sealed class SecurityDescriptor
{
    private const int HeaderSize = 20;
    private const int OwnerAt = 4;
    private const int GroupAt = 8;
    private const int SaclAt = 12;
    private const int DaclAt = 16;
    private const int AclHeaderSize = 8;
    private const ushort HasDacl = 0x4;
    private const ushort SelfRelative = 0x8000;

    // the first revision that may have entries for AD objects
    private const byte ObjectRevision = 4;

    private ushort control;
    private byte revision;
    private byte[]? owner;
    private byte[]? group;
    private byte[]? sacl;

    public List<byte[]> Entries { get; private init; } = [];

    public static SecurityDescriptor Read(byte[] descriptor)
    {
        if (descriptor.Length < HeaderSize || descriptor[0] != 1)
        {
            throw new FormatException("The value is not a valid security descriptor.");
        }

        var owner = Part(descriptor, OwnerAt, SidLength);
        var group = Part(descriptor, GroupAt, SidLength);
        var sacl = Part(descriptor, SaclAt, AclLength);
        var dacl = Part(descriptor, DaclAt, AclLength);
        return new SecurityDescriptor
        {
            control = BinaryPrimitives.ReadUInt16LittleEndian(descriptor.AsSpan(2)),
            revision = dacl is null ? ObjectRevision : Math.Max(dacl[0], ObjectRevision),
            owner = owner,
            group = group,
            sacl = sacl,
            Entries = dacl is null ? [] : EntriesOf(dacl),
        };
    }

    /// <summary>only its entries, none when it has no DACL</summary>
    public static List<byte[]> EntriesIn(byte[] descriptor) =>
        Part(descriptor, DaclAt, AclLength) is { } dacl ? EntriesOf(dacl) : [];

    public byte[] ToBytes()
    {
        var output = new List<byte>(new byte[HeaderSize]);
        uint Append(byte[]? part)
        {
            if (part is null)
            {
                return 0;
            }

            var offset = (uint) output.Count;
            output.AddRange(part);
            return offset;
        }

        // Windows puts them in this order too, SACL and DACL first
        var saclOffset = Append(sacl);
        var daclOffset = Append(BuildDacl());
        var ownerOffset = Append(owner);
        var groupOffset = Append(group);

        var descriptor = output.ToArray();
        descriptor[0] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(descriptor.AsSpan(2), (ushort) (control | HasDacl | SelfRelative));
        BinaryPrimitives.WriteUInt32LittleEndian(descriptor.AsSpan(OwnerAt), ownerOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(descriptor.AsSpan(GroupAt), groupOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(descriptor.AsSpan(SaclAt), saclOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(descriptor.AsSpan(DaclAt), daclOffset);
        return descriptor;
    }

    private byte[] BuildDacl()
    {
        var size = AclHeaderSize + Entries.Sum(e => e.Length);
        if (size > ushort.MaxValue)
        {
            throw new FormatException("The DACL is full and cannot hold more entries.");
        }

        var header = new byte[AclHeaderSize];
        header[0] = revision;
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(2), (ushort) size);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(4), (ushort) Entries.Count);
        return [.. header, .. Entries.SelectMany(e => e)];
    }

    private static byte[]? Part(byte[] descriptor, int offsetAt, Func<byte[], int, int> lengthOf)
    {
        var offset = (int) BinaryPrimitives.ReadUInt32LittleEndian(descriptor.AsSpan(offsetAt));
        if (offset == 0 || offset >= descriptor.Length)
        {
            return null;
        }

        var end = offset + lengthOf(descriptor, offset);
        return end > descriptor.Length ? throw new FormatException("The security descriptor is truncated.") : descriptor[offset..end];
    }

    private static int SidLength(byte[] descriptor, int at) => 8 + 4 * descriptor[at + 1];

    private static int AclLength(byte[] descriptor, int at) => BinaryPrimitives.ReadUInt16LittleEndian(descriptor.AsSpan(at + 2));

    private static List<byte[]> EntriesOf(byte[] acl)
    {
        var count = BinaryPrimitives.ReadUInt16LittleEndian(acl.AsSpan(4));
        var entries = new List<byte[]>(count);
        var at = AclHeaderSize;
        while (entries.Count < count && at + 4 <= acl.Length)
        {
            var size = BinaryPrimitives.ReadUInt16LittleEndian(acl.AsSpan(at + 2));
            if (size < 4 || at + size > acl.Length)
            {
                throw new FormatException("The DACL is truncated.");
            }

            entries.Add(acl[at..(at + size)]);
            at += size;
        }

        return entries;
    }
}
