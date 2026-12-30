using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>reads what an app sent. every app does ids its own way, some as numbers</summary>
public static class AppJson
{
    /// <summary>a text or a number as text, empty when it's missing or something else</summary>
    public static string Value(this JsonElement element, params string[] path)
    {
        if (element.At(path) is not { } found)
        {
            return "";
        }

        return found.ValueKind switch
        {
            JsonValueKind.String => found.GetString()!,
            JsonValueKind.Number => found.GetRawText(),
            _ => "",
        };
    }

    public static bool IsTrue(this JsonElement element, string name) => element.At(name) is { ValueKind: JsonValueKind.True };

    public static string FirstOf(params string[] texts) => Array.Find(texts, text => text.Length > 0) ?? "";
}
