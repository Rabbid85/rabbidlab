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

    public static bool IsFalse(this JsonElement element, params string[] path) =>
        element.At(path) is { ValueKind: JsonValueKind.False };

    /// <summary>empty when it isn't a list</summary>
    public static IEnumerable<JsonElement> Items(this JsonElement element, params string[] path) =>
        element.At(path) is { ValueKind: JsonValueKind.Array } list ? list.EnumerateArray() : [];
}
