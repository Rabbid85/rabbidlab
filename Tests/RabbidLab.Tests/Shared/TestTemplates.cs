namespace RabbidLab.Tests;

/// <summary>what a company has that goes into a template file</summary>
internal static class TestTemplates
{
    public const string Msi = @"\\contoso-fs01\software\Forti\FortiClient.msi";
    public const string Mst = @"\\contoso-fs01\software\Forti\Company.mst";

    public static void AddInstallers(this TestApp app)
    {
        app.Installers.Files[Msi] = "the installer";
        app.Installers.Files[Mst] = "the transform";
    }

    public static Task<string> AddScript(
        this HttpClient admin,
        string name,
        string text = "Write-Output 'Cleaned'",
        string[]? categories = null) =>
        admin.PostAsJsonAsync("/api/devices/scripts", new { name, language = "powershell", text, minutes = 5, categories }).Id();

    /// <summary>a package with both installers in it</summary>
    public static Task<string> AddPackage(this HttpClient admin) => admin.PostAsJsonAsync("/api/devices/apps", new
    {
        name = "FortiClient",
        type = "msi",
        path = Msi,
        version = "7.4",
        switches = "/qn",
        files = new[] { Mst },
        detect = new { type = "product", value = "{0DC51760-4FB7-41F3-8967-D3DEC9D320EB}" },
    }).Id();

    public static Task<string> AddSoftwareGroup(this HttpClient admin, string package) =>
        admin.PostAsJsonAsync("/api/devices/swgroups", new { name = "Office PCs", apps = new[] { package, "builtin-7zip" } }).Id();
}
