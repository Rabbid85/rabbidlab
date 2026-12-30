using System.Globalization;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>reads json from other people's devices, where anything can be missing</summary>
public static class JsonPath
{
    public static JsonElement? At(this JsonElement element, params string[] path)
    {
        foreach (var name in path)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out element))
            {
                return null;
            }
        }
        return element;
    }

    public static string? Text(this JsonElement element, params string[] path) =>
        element.At(path) is { ValueKind: JsonValueKind.String } text ? text.GetString() : null;

    /// <summary>also takes "123", synology sends its sizes like that</summary>
    public static double? Number(this JsonElement element, params string[] path)
    {
        if (element.At(path) is not { } found)
        {
            return null;
        }
        if (found.ValueKind == JsonValueKind.Number)
        {
            return found.GetDouble();
        }
        return found.ValueKind == JsonValueKind.String && double.TryParse(found.GetString(), CultureInfo.InvariantCulture, out var number)
            ? number
            : null;
    }

    /// <summary>null when it's neither</summary>
    public static bool? YesNo(this JsonElement element, params string[] path) =>
        element.At(path) is { ValueKind: JsonValueKind.True or JsonValueKind.False } value ? value.GetBoolean() : null;

    public static bool IsTrue(this JsonElement element, params string[] path) => element.YesNo(path) == true;

    public static bool IsFalse(this JsonElement element, params string[] path) => element.YesNo(path) == false;

    /// <summary>empty when it isn't a list</summary>
    public static IEnumerable<JsonElement> Items(this JsonElement element, params string[] path) =>
        element.At(path) is { ValueKind: JsonValueKind.Array } list ? list.EnumerateArray() : [];

    /// <summary>also takes a single text, some send a list of one like that</summary>
    public static List<string> Texts(this JsonElement element, params string[] path) =>
        element.Text(path) is { } only
            ? [only]
            : [.. element.Items(path).Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString()!)];
}
