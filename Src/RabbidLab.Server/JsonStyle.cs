using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>json settings for the whole server, don't make your own</summary>
public static class JsonStyle
{
    // .NET caches every type in here, 59 copies of this added up
    public static readonly JsonSerializerOptions Compact = new(JsonSerializerDefaults.Web);

    /// <summary>for files somebody might open in notepad</summary>
    public static readonly JsonSerializerOptions Indented = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>a copy all the way down, so nobody changes the one a file keeps in memory</summary>
    public static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToUtf8Bytes(value, Compact), Compact)!;
}
