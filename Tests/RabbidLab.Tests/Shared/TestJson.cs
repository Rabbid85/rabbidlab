using System.Text.Json;

namespace RabbidLab.Tests;

/// <summary>shortcuts for reading an answer in a test</summary>
internal static class TestJson
{
    public static string Text(this JsonElement json, string name) => json.GetProperty(name).GetString()!;

    public static int Number(this JsonElement json, string name) => json.GetProperty(name).GetInt32();

    public static bool Is(this JsonElement json, string name) => json.GetProperty(name).GetBoolean();

    public static List<JsonElement> Items(this JsonElement json, string name) => [.. json.GetProperty(name).EnumerateArray()];

    public static List<string> Texts(this JsonElement json, string name) => [.. json.Items(name).Select(item => item.GetString()!)];
}
