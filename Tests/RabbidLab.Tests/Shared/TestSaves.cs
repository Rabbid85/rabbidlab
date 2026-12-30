namespace RabbidLab.Tests;

/// <summary>what many tests save before they start</summary>
internal static class TestSaves
{
    /// <summary>the Confirm it's you window, with the MFA code when the account has one</summary>
    public static async Task Confirm(this HttpClient page, string password)
    {
        var app = TestApp.Of(page);
        var username = (await page.GetJson("/api/signin")).GetProperty("user").Text("username").ToLowerInvariant();
        var code = app is not null && app.MfaSecrets.ContainsKey(username) ? app.MfaCode(username) : null;
        await page.PostAsJsonAsync("/api/confirm", new { password, code }).Ok();
    }

    /// <summary>computers that join need nobody's approval</summary>
    public static async Task LetComputersIn(this HttpClient admin) =>
        await admin.PostAsJsonAsync("/api/clients/settings", new { approve = false }).Ok();

    /// <summary>a job that only runs when somebody runs it</summary>
    public static Task<string> AddJob(this HttpClient admin, string name, params object[] steps) =>
        admin.PostAsJsonAsync("/api/jobs", new { name, steps, when = "hand" }).Id();

    /// <summary>a workflow with one job in it, for every computer</summary>
    public static async Task<string> AddWorkflow(this HttpClient admin, string name, string when, bool on, params object[] steps)
    {
        var job = await admin.AddJob(name, steps);
        var workflow = new { name, on, when, below = 10, all = true, jobs = new[] { job } };
        return await admin.PostAsJsonAsync("/api/devices/workflows", workflow).Id();
    }

    /// <summary>somewhere alerts are sent, by email to me@example.com</summary>
    public static Task<string> AddMail(this HttpClient admin, string name = "Me")
    {
        var mail = new
        {
            provider = "gmail",
            username = "lab@example.com",
            password = "abcd efgh ijkl mnop",
            to = new[] { "me@example.com" },
        };
        return admin.PostAsJsonAsync("/api/channels", new { kind = "email", name, mail }).Id();
    }

    /// <summary>somewhere alerts are sent, by a web address</summary>
    public static Task<string> AddChannel(this HttpClient admin, string name, string kind, string url) =>
        admin.PostAsJsonAsync("/api/channels", new { kind, name, url }).Id();

    /// <summary>changes the alert type everything starts with</summary>
    public static async Task SetAlerts(this HttpClient admin, int after, params string[] to)
    {
        var start = (await admin.GetJson("/api/alerts")).GetProperty("now").Text("startType");
        await admin.PostAsJsonAsync($"/api/alerts/types/{start}", new { name = "Default", after, again = 0, back = true, to }).Ok();
    }

    public static Task<string> AddAlertType(
        this HttpClient admin,
        string name,
        int after,
        int again = 0,
        bool back = true,
        params string[] to) => admin.PostAsJsonAsync("/api/alerts/types", new { name, after, again, back, to }).Id();
}
