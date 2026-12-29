using System.Text;

namespace RabbidLab.Server;

public static partial class Ldap
{
    /// <summary>for anything that goes into a filter, or a name could rewrite the whole thing</summary>
    public static string EscapeFilter(string value) => string.Concat(value.Select(letter => letter switch
    {
        '\\' => @"\5c",
        '*' => @"\2a",
        '(' => @"\28",
        ')' => @"\29",
        '\0' => @"\00",
        _ => letter.ToString(),
    }));

    /// <summary>bob from CONTOSO\bob or bob@contoso.com</summary>
    public static string Account(string name)
    {
        var account = name[(name.LastIndexOf('\\') + 1)..];
        return account.Contains('@') ? account[..account.IndexOf('@')] : account;
    }

    /// <summary>Alex Moreno from CN=Alex Moreno,OU=Lab,DC=contoso,DC=com</summary>
    public static string Name(string dn) => ValueOf(Split(dn).FirstOrDefault() ?? dn);

    /// <summary>Lab / People from CN=x,OU=People,OU=Lab,DC=contoso,DC=com, empty for the domain itself</summary>
    public static string Path(string dn, string baseDn)
    {
        var inside = dn.EndsWith(baseDn, StringComparison.OrdinalIgnoreCase) ? dn[..^baseDn.Length].TrimEnd(',') : dn;
        return string.Join(" / ", Split(inside).Select(ValueOf).Reverse());
    }

    /// <summary>on commas, but not the escaped ones</summary>
    public static List<string> Split(string dn)
    {
        var parts = new List<string>();
        var start = 0;
        for (var i = 0; i < dn.Length; i++)
        {
            if (dn[i] == '\\')
            {
                i++;
            }
            else if (dn[i] == ',')
            {
                parts.Add(dn[start..i].Trim());
                start = i + 1;
            }
        }

        if (start < dn.Length)
        {
            parts.Add(dn[start..].Trim());
        }

        return parts;
    }

    public static string Parent(string dn) => string.Join(',', Split(dn).Skip(1));

    /// <summary>root itself counts too</summary>
    public static bool Under(string dn, string root)
    {
        // part by part, or an escaped comma could fake a parent
        var parts = Split(dn);
        var rootParts = Split(root);
        return rootParts.Count > 0
            && parts.Count >= rootParts.Count
            && parts.TakeLast(rootParts.Count).SequenceEqual(rootParts, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>for putting a name into a DN (RFC 4514)</summary>
    public static string Escape(string value)
    {
        var escaped = new StringBuilder();
        foreach (var character in value)
        {
            if (character is ',' or '+' or '"' or '\\' or '<' or '>' or ';' or '=')
            {
                escaped.Append('\\');
            }

            escaped.Append(character);
        }

        var text = escaped.ToString();
        if (text.StartsWith('#') || text.StartsWith(' '))
        {
            text = "\\" + text;
        }

        return text.EndsWith(' ') ? text[..^1] + "\\ " : text;
    }

    /// <summary>unicodePwd wants it in quotes, as UTF-16</summary>
    public static byte[] Password(string password) => Encoding.Unicode.GetBytes($"\"{password}\"");

    // CN=Lab is Lab
    private static string ValueOf(string part) => Unescape(part[(part.IndexOf('=') + 1)..]);

    private static string Unescape(string value)
    {
        var text = new StringBuilder();
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] != '\\' || i + 1 == value.Length)
            {
                text.Append(value[i]);
                continue;
            }

            // \2C is a comma in hex, \, is just a comma
            if (i + 2 < value.Length && Uri.IsHexDigit(value[i + 1]) && Uri.IsHexDigit(value[i + 2]))
            {
                text.Append((char) Convert.ToInt32(value.Substring(i + 1, 2), 16));
                i += 2;
                continue;
            }

            i++;
            text.Append(value[i]);
        }

        return text.ToString();
    }
}
