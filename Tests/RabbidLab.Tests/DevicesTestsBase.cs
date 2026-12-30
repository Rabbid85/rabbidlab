using System.Text.Json;

namespace RabbidLab.Tests;

/// <summary>tests that send work to computers</summary>
public abstract class DevicesTestsBase : AppTests
{
    protected static async Task<List<JsonElement>> Jobs(HttpClient admin) =>
        [.. (await admin.GetJson("/api/devices/jobs")).EnumerateArray()];

    protected static async Task<string> Script(HttpClient admin, string name = "Flush DNS", string text = "ipconfig /flushdns") =>
        await admin.PostAsJsonAsync("/api/devices/scripts", new { name, language = "cmd", text, minutes = 5 }).Id();

    protected static async Task<List<JsonElement>> Apps(HttpClient admin) =>
        [.. (await admin.GetJson("/api/devices/apps")).EnumerateArray()];

    protected static JsonElement AppOf(List<JsonElement> apps, string id) => apps.Single(a => a.Text("id") == id);
}
