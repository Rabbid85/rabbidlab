namespace RabbidLab.Tests;

/// <summary>the files of the repository, for tests that read the code itself</summary>
public static class Repo
{
    public static string Root { get; } = FindRoot();

    public static string Server { get; } = Path.Combine(Root, "Src", "RabbidLab.Server");

    public static string Web { get; } = Path.Combine(Server, "wwwroot");

    public static string Assets { get; } = Path.Combine(Web, "Assets");

    public static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Root, .. parts]));

    public static string ReadAsset(string name) => File.ReadAllText(Path.Combine(Assets, name));

    private static string FindRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "RabbidLab.slnx")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new InvalidOperationException("Can't find the repository.");
    }
}
