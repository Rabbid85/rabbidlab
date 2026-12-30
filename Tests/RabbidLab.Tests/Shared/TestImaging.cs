using System.Text.Json;

namespace RabbidLab.Tests;

/// <summary>what the imaging tests do before their own part</summary>
internal static class TestImaging
{
    /// <summary>makes the boot media, an image needs it</summary>
    public static async Task<JsonElement> MakeBootMedia(this HttpClient admin)
    {
        await admin.PostAsync("/api/imaging/boot/make", null).Ok();
        return await admin.BootMediaMade();
    }

    /// <summary>waits until nothing is being made or installed, and says how it went</summary>
    public static async Task<JsonElement> BootMediaMade(this HttpClient admin)
    {
        JsonElement state = default;
        await Wait.Until(async () =>
        {
            state = await admin.GetJson("/api/imaging/boot");
            return state.GetProperty("step").ValueKind == JsonValueKind.Null;
        }, "the boot media");
        return state;
    }

    /// <summary>the token a script carries for the imaging tool</summary>
    public static string TokenIn(string script) => script.Split("{\"token\":\"")[1].Split('"')[0];

    /// <summary>where a script downloads something, with the ticket for it</summary>
    public static string LinkIn(string script, string start) =>
        script[script.IndexOf(start, StringComparison.Ordinal)..].Split('"')[0];
}
