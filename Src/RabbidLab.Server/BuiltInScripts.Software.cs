namespace RabbidLab.Server;

public static partial class BuiltInScripts
{
    // SYSTEM has no winget on its path, the one windows came with is under WindowsApps
    private const string FindWinget = """
        $winget = Get-ChildItem "$env:ProgramFiles\WindowsApps\Microsoft.DesktopAppInstaller_*_x64__8wekyb3d8bbwe\winget.exe" -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTime | Select-Object -Last 1
        if (-not $winget) { 'winget is not on this computer.'; exit 1 }
        """;

    private static ScriptOption WingetApp(string before) => new()
    {
        Key = "app",
        Kind = ScriptOptions.Text,
        Label = "winget ID",
        Hint = "Google.Chrome",
        Pattern = "^[A-Za-z0-9][A-Za-z0-9._+-]*$",
        Before = [before],
    };

    private static BuiltIn[] SoftwareScripts =>
    [
        new("winget-install", "Install an app with winget")
        {
            About = "Installs an app for all users by its winget ID.",
            Says = "Install {app}",
            Minutes = 30,
            Options = [WingetApp("Google.Chrome")],
            Body = $"""
                {FindWinget}
                & $winget.FullName install --id $app --exact --silent --scope machine --accept-package-agreements --accept-source-agreements
                exit $LASTEXITCODE
                """,
        },
        new("winget-uninstall", "Uninstall an app with winget")
        {
            About = "Uninstalls an app by its winget ID.",
            Says = "Uninstall {app}",
            Minutes = 30,
            Options = [WingetApp("Valve.Steam")],
            Body = $"""
                {FindWinget}
                & $winget.FullName uninstall --id $app --exact --silent --accept-source-agreements
                exit $LASTEXITCODE
                """,
        },
        new("winget-update", "Update apps with winget")
        {
            About = "Updates every app installed for all users that winget has a newer version of.",
            Minutes = 120,
            Body = $"""
                {FindWinget}
                & $winget.FullName upgrade --all --silent --scope machine --disable-interactivity --accept-package-agreements --accept-source-agreements
                exit $LASTEXITCODE
                """,
        },
        new("installed-software", "Installed software")
        {
            About = "Lists the software installed for all users, with versions. Read-only.",
            Body = """
                Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue |
                    Where-Object { $_.DisplayName -and -not $_.SystemComponent } | Sort-Object DisplayName -Unique |
                    Format-Table DisplayName, DisplayVersion, Publisher -AutoSize | Out-String -Width 200
                """,
        },
    ];
}
