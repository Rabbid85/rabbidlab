using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>packages everyone gets, all of them install for every user</summary>
public static class BuiltInApps
{
    public const string Prefix = "builtin-";

    public static bool Is(string? id) => id is not null && id.StartsWith(Prefix, StringComparison.Ordinal);

    public static DeviceApp? Find(string? id) => Is(id) ? All.FirstOrDefault(a => a.Id == id) : null;

    public static readonly IReadOnlyList<DeviceApp> All =
    [
        App("chrome", "Google Chrome", "Google", "Browsers", "Google.Chrome", "^Google Chrome$", "Web browser."),
        App("firefox", "Mozilla Firefox", "Mozilla", "Browsers", "Mozilla.Firefox", "^Mozilla Firefox", "Web browser."),
        App("vscode", "Visual Studio Code", "Microsoft", "Developer tools", "Microsoft.VisualStudioCode", "^Microsoft Visual Studio Code$",
            "Code editor. Adds the Claude Code extension for each user of the computer.", new VsCodeExtension("anthropic.claude-code", "Claude Code")),
        App("git", "Git", "The Git Development Community", "Developer tools", "Git.Git", "^Git($| version )", "Version control, with Git Bash."),
        App("github-cli", "GitHub CLI", "GitHub", "Developer tools", "GitHub.cli", "^GitHub CLI", "GitHub from the command line (gh)."),
        App("nodejs", "Node.js LTS", "OpenJS Foundation", "Developer tools", "OpenJS.NodeJS.LTS", @"^Node\.js$", "JavaScript runtime, the long-term support version, with npm."),
        App("notepad-plus-plus", "Notepad++", "Notepad++ Team", "Developer tools", "Notepad++.Notepad++", @"^Notepad\+\+", "Text and code editor."),
        App("winmerge", "WinMerge", "WinMerge", "Developer tools", "WinMerge.WinMerge", "^WinMerge", "Compares and merges files and folders."),
        App("putty", "PuTTY", "Simon Tatham", "Admin tools", "PuTTY.PuTTY", "^PuTTY", "SSH and serial terminal."),
        App("winscp", "WinSCP", "Martin Prikryl", "Admin tools", "WinSCP.WinSCP", "^WinSCP", "Copies files over SFTP, SCP and FTP."),
        App("mremoteng", "mRemoteNG", "Next Generation Software", "Admin tools", "mRemoteNG.mRemoteNG", "^mRemoteNG", "Remote Desktop, SSH and VNC connections in tabs."),
        App("wireshark", "Wireshark", "Wireshark Foundation", "Admin tools", "WiresharkFoundation.Wireshark", "^Wireshark", "Captures and reads network traffic."),
        App("7zip", "7-Zip", "Igor Pavlov", "Utilities", "7zip.7zip", "^7-Zip", "Creates and opens zip, 7z and other archives."),
        App("everything", "Everything", "voidtools", "Utilities", "voidtools.Everything", "^Everything( |$)", "Instant file search by name."),
        App("windirstat", "WinDirStat", "The WinDirStat Team", "Utilities", "WinDirStat.WinDirStat", "^WinDirStat", "Disk usage by folder and file type."),
        App("treesize", "TreeSize Free", "JAM Software", "Utilities", "JAMSoftware.TreeSize.Free", "^TreeSize Free", "Folder sizes on a drive."),
        App("crystaldiskinfo", "CrystalDiskInfo", "Crystal Dew World", "Utilities", "CrystalDewWorld.CrystalDiskInfo", "^CrystalDiskInfo", "Drive health from SMART."),
        App("greenshot", "Greenshot", "Greenshot", "Utilities", "Greenshot.Greenshot", "^Greenshot", "Screenshots with annotations."),
        App("sharex", "ShareX", "ShareX Team", "Utilities", "ShareX.ShareX", "^ShareX", "Screenshots and screen recording."),
        App("keepassxc", "KeePassXC", "KeePassXC Team", "Utilities", "KeePassXCTeam.KeePassXC", "^KeePassXC", "Password manager with a local database file."),
        App("acrobat-reader", "Adobe Acrobat Reader", "Adobe", "Office", "Adobe.Acrobat.Reader.64-bit", "^Adobe Acrobat", "Reads, signs and prints PDF files."),
        App("libreoffice", "LibreOffice", "The Document Foundation", "Office", "TheDocumentFoundation.LibreOffice", "^LibreOffice", "Documents, spreadsheets and slides."),
        App("thunderbird", "Mozilla Thunderbird", "Mozilla", "Office", "Mozilla.Thunderbird", "^Mozilla Thunderbird", "Mail and calendar."),
        App("zoom", "Zoom Workplace", "Zoom", "Office", "Zoom.Zoom", @"^Zoom( Workplace)?( ?\(|$)", "Meetings and chat."),
        App("vlc", "VLC media player", "VideoLAN", "Media", "VideoLAN.VLC", "^VLC media player", "Plays most video and audio files."),
        App("paint-net", "paint.net", "dotPDN", "Media", "dotPDN.PaintDotNet", @"^paint\.net", "Picture and photo editor."),
        App("vcredist-x64", "Visual C++ Redistributable (x64)", "Microsoft", "Runtimes", "Microsoft.VCRedist.2015+.x64", @"^Microsoft Visual C\+\+ (2015-20\d\d|v14) Redistributable \(x64\)",
            "The Visual C++ 2015 to 2022 runtime that many programs need."),
        App("dotnet-desktop-8", ".NET Desktop Runtime 8", "Microsoft", "Runtimes", "Microsoft.DotNet.DesktopRuntime.8", @"^Microsoft Windows Desktop Runtime - 8\.", "Runs Windows apps built on .NET 8."),
    ];

    private static DeviceApp App(
        string id,
        string name,
        string publisher,
        string category,
        string winget,
        string shows,
        string about,
        params VsCodeExtension[] extensions) => new()
    {
        Id = Prefix + id,
        Name = name,
        Publisher = publisher,
        Category = category,
        Winget = winget,
        About = about,
        BuiltIn = true,
        Extensions = extensions,
        Pattern = new Regex(shows, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromSeconds(1)),
        Changed = new DateTime(2026, 11, 18, 0, 0, 0, DateTimeKind.Utc),
    };
}
