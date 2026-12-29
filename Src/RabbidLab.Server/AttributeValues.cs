using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>attribute values, from what somebody typed and to what the page shows</summary>
internal static partial class AttributeValues
{
    private const int MaxLength = 100_000;
    private const int MaxValues = 1000;

    private static readonly (int Bit, string Name)[] AccountFlagNames =
    [
        (AccountFlags.Disabled, "disabled"),
        (AccountFlags.LockedOut, "locked out"),
        (AccountFlags.PasswordNotRequired, "password not required"),
        (AccountFlags.NormalAccount, "normal account"),
        (AccountFlags.Workstation, "workstation"),
        (AccountFlags.DomainController, "domain controller"),
        (AccountFlags.DontExpire, "password never expires"),
        (AccountFlags.SmartcardRequired, "smart card required"),
        (AccountFlags.TrustedForDelegation, "trusted for delegation"),
        (AccountFlags.NotDelegated, "not delegated"),
        (AccountFlags.NoPreauthNeeded, "Kerberos pre-authentication not required"),
    ];

    /// <summary>drops the blanks and throws when AD wouldn't take one</summary>
    public static List<string> Clean(string name, AttributeSchema schema, IEnumerable<string?> typed)
    {
        var values = new List<string>();
        foreach (var value in typed)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                values.Add(CleanOne(name, schema, value));
            }
        }

        if (values.Count > MaxValues)
        {
            throw new ToolProblem("Up to 1,000 values can be set at once.");
        }

        if (schema.IsSingle && values.Count > 1)
        {
            throw new ToolProblem($"{name} is single-valued. Enter one value.");
        }

        if (values.Distinct(StringComparer.OrdinalIgnoreCase).Count() != values.Count)
        {
            throw new ToolProblem("The list contains duplicate values.");
        }

        return values;
    }

    private static string CleanOne(string name, AttributeSchema schema, string typed)
    {
        // spaces can matter in text, nowhere else
        var text = schema.IsText ? typed : typed.Trim();
        if (text.Length > MaxLength)
        {
            throw new ToolProblem($"Values of {name} cannot exceed 100,000 characters.");
        }

        var value = Normalize(name, schema, text);
        return HasControlCharacters(value)
            ? throw new ToolProblem($"A value of {name} contains characters that cannot be stored.")
            : value;
    }

    private static string Normalize(string name, AttributeSchema schema, string text)
    {
        if (schema.IsBoolean)
        {
            return bool.TryParse(text, out var isOn)
                ? isOn ? "TRUE" : "FALSE"
                : throw new ToolProblem($"{name} must be TRUE or FALSE.");
        }

        if (schema.IsInteger)
        {
            return int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
                ? number.ToString(CultureInfo.InvariantCulture)
                : throw new ToolProblem($"{name} must be a whole number from -2147483648 to 2147483647.");
        }

        if (schema.IsLargeInteger)
        {
            return long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
                ? number.ToString(CultureInfo.InvariantCulture)
                : throw new ToolProblem($"{name} must be a whole number from -9223372036854775808 to 9223372036854775807.");
        }

        if (schema.IsNumericText && text.Any(letter => !char.IsAsciiDigit(letter) && letter != ' '))
        {
            throw new ToolProblem($"{name} can contain only digits and spaces.");
        }

        if (schema.IsTime && !TimeShape().IsMatch(text))
        {
            throw new ToolProblem($"{name} must be a UTC time in the format YYYYMMDDHHMMSS.0Z (for example 20261231170000.0Z).");
        }

        return text;
    }

    private static bool HasControlCharacters(string text) =>
        text.Any(letter => char.IsControl(letter) && letter is not ('\r' or '\n' or '\t'));

    /// <summary>a value somebody can read, dates as dates and SIDs as SIDs</summary>
    public static string Show(string name, byte[] value)
    {
        if (IsSid(name))
        {
            return DirectoryTools.SidText(value) ?? Convert.ToHexString(value);
        }

        if (value.Length == 16 && name.Contains("guid", StringComparison.OrdinalIgnoreCase))
        {
            return new Guid(value).ToString();
        }

        return ReadText(value) is { } text ? ShowText(name, text) : $"(binary, {value.Length:N0} bytes)";
    }

    private static bool IsSid(string name) => name.ToLowerInvariant() is "objectsid" or "sidhistory" or "securityidentifier";

    // null when it's binary
    private static string? ReadText(byte[] value)
    {
        try
        {
            var text = new UTF8Encoding(false, true).GetString(value);
            return HasControlCharacters(text) ? null : text;
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private static string ShowText(string name, string text)
    {
        if (AttributeNames.FileTimes.Contains(name) && long.TryParse(text, out var fileTime))
        {
            return ShowFileTime(text, fileTime);
        }

        if (DirectoryTools.ReadTime(text) is { } time)
        {
            return $"{time:yyyy-MM-dd HH:mm:ss} UTC";
        }

        if (name.Equals("userAccountControl", StringComparison.OrdinalIgnoreCase) && int.TryParse(text, out var flags))
        {
            var names = AccountFlagNames.Where(flag => (flags & flag.Bit) != 0).Select(flag => flag.Name);
            return $"{text} ({string.Join(", ", names)})";
        }

        return text;
    }

    private static string ShowFileTime(string text, long fileTime)
    {
        if (fileTime is 0 or long.MaxValue)
        {
            return $"{text} (never)";
        }

        var isDate = fileTime > 0 && fileTime < DateTime.MaxValue.ToFileTimeUtc();
        return isDate ? $"{text} ({DateTime.FromFileTimeUtc(fileTime):yyyy-MM-dd HH:mm} UTC)" : text;
    }

    [GeneratedRegex(@"^\d{12}(\d{2})?(\.\d{1,3})?Z$")]
    private static partial Regex TimeShape();
}
