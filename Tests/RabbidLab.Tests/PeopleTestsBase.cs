using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public abstract class PeopleTestsBase : AppTests
{
    protected const string Lab = "OU=Lab,DC=contoso,DC=com";
    protected const string People = $"OU=People,{Lab}";
    protected const string Jordan = $"CN=Jordan Reyes,{Lab}";
    protected const string Staff = $"CN=Lab Staff,{Lab}";
    protected const string Pat = $"CN=Pat Primary,{Lab}";
    protected const string Boss = $"CN=Boss,{Lab}";
    protected const string John = $"CN=John Smith,{Lab}";
    protected readonly FakeLdap ad = new();
    protected readonly FakeHomes homes = new();

    protected PeopleTestsBase()
    {

        Row(Jordan).Values["manager"] = [Boss];
        Row(Jordan).Values["telephoneNumber"] = ["555-0100"];
        Row(Jordan).Values["homeDirectory"] = [@"\\FS01\Home$\jreyes"];
        Row(Jordan).Values["memberOf"] = [Staff];
        Row(Staff).Values["member"] = [Jordan];
        Row(Pat).Values["manager"] = [Jordan];
        Row(Boss).Values["mail"] = ["boss@contoso.com"];
        Row(John).Values["mail"] = ["john@contoso.com"];
        App.Ldap = new LiveLdap(ad).Open;
        App.MoreSwaps = services =>
        {
            services.UseRealTools();
            services.Swap<IHomeFolders>(homes);
        };
    }

    protected PersonPlans Plans => App.Services.GetRequiredService<PersonPlans>();

    protected Task<int> Tick() => App.Services.GetRequiredService<PersonPlanRunner>().Tick(CancellationToken.None);

    protected Task Connect() => App.Services.GetRequiredService<DirectoryTools>().Connect(
        new SetupForm("contoso.com", "svc-existing", "right", Existing: true, null, null, Lab),
        "admin",
        CancellationToken.None);

    protected FakeLdap.Item Row(string dn) => ad.Rows.Single(row => string.Equals(row.Dn, dn, StringComparison.OrdinalIgnoreCase));

    protected FakeLdap.Item? User(string logon) =>
        ad.Rows.FirstOrDefault(row => Text(row, "sAMAccountName") == logon);

    protected bool IsDisabled(string dn) => (int.Parse(Text(Row(dn), "userAccountControl")!) & 2) != 0;

    protected static string? Text(FakeLdap.Item row, string attribute) =>
        row.Values.GetValueOrDefault(attribute)?.FirstOrDefault() as string;

    protected bool Has(string dn, string attribute) => Row(dn).Values.GetValueOrDefault(attribute) is { Length: > 0 };

    protected void RefuseWrites(string to, string attribute) => ad.Fail = operation =>
        operation.StartsWith(to, StringComparison.OrdinalIgnoreCase) && operation.Contains(attribute, StringComparison.OrdinalIgnoreCase)
            ? new LdapRefused(LdapRefused.InsufficientRights, "Insufficient access rights")
            : null;

    protected string InDays(int days, int hour = 17) =>
        App.Clock.GetLocalNow().AddDays(days).Date.AddHours(hour).ToString("yyyy-MM-dd'T'HH:mm");

    protected static object Step(string kind, params (string Key, string Value)[] values) => new
    {
        kind,
        values = values.ToDictionary(v => v.Key, v => v.Value),
    };

    protected static Task<string> Job(HttpClient page, string name, object[] fields, params object[] steps) =>
        page.PostAsJsonAsync("/api/people/jobs", new { name, fields, steps }).Id();

    protected static async Task<List<JsonElement>> Run(HttpClient page, object body) =>
        (await page.PostAsJsonAsync("/api/people/run", body).Json()).Items("plans");

    protected static List<JsonElement> Stages(JsonElement plan) => [.. plan.Items("stages")];

    protected static async Task<List<JsonElement>> Queue(HttpClient page) => [.. (await page.GetJson("/api/queue")).Items("rows")];
}
