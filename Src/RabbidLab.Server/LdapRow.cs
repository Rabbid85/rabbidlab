namespace RabbidLab.Server;

/// <summary>one entry AD found, values are strings or bytes</summary>
public sealed class LdapRow(string dn, Dictionary<string, object[]> values)
{
    public string Dn { get; } = dn;

    public string? Text(string attribute) => Values(attribute).FirstOrDefault() as string;

    public IEnumerable<string> Texts(string attribute) => Values(attribute).OfType<string>();

    /// <summary>AD cuts long lists into attribute;range=0-999 and so on, this puts them back together</summary>
    public IEnumerable<string> TextsInRanges(string attribute) =>
        values
            .Where(pair => pair.Key.Equals(attribute, StringComparison.OrdinalIgnoreCase) || IsRange(pair.Key, attribute))
            .SelectMany(pair => pair.Value.OfType<string>());

    public byte[]? Bytes(string attribute) => Values(attribute).FirstOrDefault() as byte[];

    public IEnumerable<byte[]> AllBytes(string attribute) => Values(attribute).OfType<byte[]>();

    public long? Number(string attribute) => long.TryParse(Text(attribute), out var number) ? number : null;

    /// <summary>how many values came, More when AD held some back</summary>
    public (int Count, bool More) Many(string attribute)
    {
        var ranges = values.Where(pair => IsRange(pair.Key, attribute)).ToList();
        if (ranges.Count == 0)
        {
            return (Values(attribute).Length, false);
        }

        // the last range ends in *, any other end means there's more
        var isCut = ranges.Any(pair => !pair.Key.EndsWith("-*", StringComparison.Ordinal));
        return (ranges.Sum(pair => pair.Value.Length), isCut);
    }

    private static bool IsRange(string name, string attribute) =>
        name.StartsWith(attribute + ";range=", StringComparison.OrdinalIgnoreCase);

    private object[] Values(string attribute) => values.GetValueOrDefault(attribute) ?? [];
}
