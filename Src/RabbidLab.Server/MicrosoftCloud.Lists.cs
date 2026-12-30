using System.Text.Json;
using System.Text.Json.Nodes;

namespace RabbidLab.Server;

/// <summary>the lists, read as the app and page by page</summary>
public sealed partial class MicrosoftCloud
{
    private const int MostRows = 5000;

    public async Task<List<JsonElement>> GraphList(string path, int most = MostRows)
    {
        var token = await Token(GraphScope);
        return await ReadPages($"{Graph}/{path}", "@odata.nextLink", most, url => http.Send(HttpMethod.Get, url, token));
    }

    /// <summary>an Exchange Online cmdlet, sent the way the Exchange module sends it</summary>
    public async Task<List<JsonElement>> Exchange(string cmdlet, JsonObject? parameters = null, int most = MostRows)
    {
        var connection = Now();
        var token = await Token($"{Outlook}/.default");
        var anchor = $"UPN:SystemMailbox{{bb558c35-97f1-4cb9-8ff7-d53741dc928c}}@{connection.Initial ?? connection.Domain}";
        var body = new JsonObject
        {
            ["CmdletInput"] = new JsonObject
            {
                ["CmdletName"] = cmdlet,
                ["Parameters"] = parameters ?? [],
            },
        };
        return await ReadPages(
            $"{Outlook}/adminapi/beta/{connection.Tenant}/InvokeCommand",
            "@odata.nextLink",
            most,
            url => http.Send(HttpMethod.Post, url, token, body, anchor));
    }

    public async Task<List<JsonElement>> AzureList(string path)
    {
        var token = await Token(ArmScope);
        return await ReadPages($"{Arm}/{path}", "nextLink", MostRows, url => http.Send(HttpMethod.Get, url, token));
    }

    public Task<List<JsonElement>> Subscriptions() => AzureList("subscriptions?api-version=2022-12-01");

    /// <summary>the picture Teams shows, 96 pixels, null when they have none</summary>
    public async Task<byte[]?> Photo(string name, string nickname)
    {
        if (await PhotoOf(name) is { } picture)
        {
            return picture;
        }

        // signs in here with a name Microsoft 365 doesn't know
        var found = await GraphList($"users?$filter=mailNickname eq '{nickname.Replace("'", "''")}'&$select=id", 1);
        return found is [var only] && only.Text("id") is { } id ? await PhotoOf(id) : null;
    }

    private async Task<byte[]?> PhotoOf(string user) =>
        await http.Download($"{Graph}/users/{Uri.EscapeDataString(user)}/photos/96x96/$value", await Token(GraphScope));

    private static async Task<List<JsonElement>> ReadPages(string first, string nextName, int most, Func<string, Task<JsonElement>> read)
    {
        var rows = new List<JsonElement>();
        for (var next = first; next is not null && rows.Count < most;)
        {
            var page = await read(next);
            rows.AddRange(page.Items("value"));
            next = page.Text(nextName);
        }

        return rows;
    }
}
