using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>installing Microsoft's ADK and making the boot media with it</summary>
public sealed partial class BootMedia
{
    // ADK 10.1.26100.9457
    private const string AdkUrl = "https://go.microsoft.com/fwlink/?linkid=2289980";
    private const string PeUrl = "https://go.microsoft.com/fwlink/?linkid=2289981";

    private static readonly AdkPart[] AdkParts =
    [
        new("the Windows ADK", AdkUrl, "adksetup.exe", "OptionId.DeploymentTools"),
        new("the Windows PE add-on", PeUrl, "adkwinpesetup.exe", "OptionId.WindowsPreinstallationEnvironment"),
    ];

    // it worked, but windows wants a restart
    private const int RestartNeeded = 3010;

    // enough of the output to find out what went wrong
    private const int LinesKept = 12;

    private const string StartFile = """
        [LaunchApps]
        %SYSTEMROOT%\System32\wpeinit.exe
        %SYSTEMDRIVE%\RabbidLab\RabbidLab-Imaging.exe

        """;

    private async Task DownloadAdk(CancellationToken stop)
    {
        var work = tools.WorkFolder();
        try
        {
            foreach (var part in AdkParts)
            {
                await DownloadAndInstall(part, Path.Combine(work, part.Setup), stop);
            }

            if (!HasAdk)
            {
                throw new BootProblem("The setups finished, but the Windows ADK was not found on this server.");
            }
        }
        finally
        {
            DeleteFolder(work);
        }
    }

    private async Task DownloadAndInstall(AdkPart part, string setup, CancellationToken stop)
    {
        Step = $"Downloading {part.Name} from Microsoft";
        await tools.Download(part.Url, setup, stop);
        if (!await tools.FromMicrosoft(setup, stop))
        {
            throw new BootProblem($"The download of {part.Name} is not signed by Microsoft, so it was not run.");
        }

        Step = $"Installing {part.Name}";
        var code = await tools.Run(setup, $"/quiet /norestart /ceip off /features {part.Feature}", _ => { }, TimeSpan.FromHours(1), stop);
        if (code is not (0 or RestartNeeded))
        {
            throw new BootProblem($"The setup of {part.Name} ended with code {code}. "
                + "Its log is in the Temp folder of the account Rabbid Lab runs as, under adk.");
        }
    }

    private async Task Make(IReadOnlyList<string> servers, CancellationToken stop)
    {
        var key = tools.Key()!;
        var work = tools.WorkFolder();
        try
        {
            await WriteToolFiles(work, key, servers, stop);
            await RunMakeScript(work, stop);
            await Keep(work, key, servers, stop);
        }
        finally
        {
            DeleteFolder(work);
        }
    }

    private async Task WriteToolFiles(string work, string key, IReadOnlyList<string> servers, CancellationToken stop)
    {
        var folderOnMedia = Directory.CreateDirectory(Path.Combine(work, "tool")).FullName;
        foreach (var path in Directory.GetFiles(tools.Tool()!))
        {
            File.Copy(path, Path.Combine(folderOnMedia, Path.GetFileName(path)));
        }

        var server = JsonSerializer.Serialize(new { name = Environment.MachineName, key, servers });
        await File.WriteAllTextAsync(Path.Combine(folderOnMedia, "server.json"), server, stop);
        await File.WriteAllTextAsync(Path.Combine(work, "winpeshl.ini"), StartFile.ReplaceLineEndings("\r\n"), stop);
        await File.WriteAllTextAsync(Path.Combine(work, "make.cmd"), Script(tools.Adk()!, work), stop);
    }

    private async Task RunMakeScript(string work, CancellationToken stop)
    {
        var lastLines = new Queue<string>();
        void Read(string line)
        {
            if (line.StartsWith("##", StringComparison.Ordinal))
            {
                Step = line[2..].Trim();
            }
            else if (!string.IsNullOrWhiteSpace(line) && !DismProgress().IsMatch(line))
            {
                lastLines.Enqueue(line.Trim());
                if (lastLines.Count > LinesKept)
                {
                    lastLines.Dequeue();
                }
            }
        }

        var command = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        var code = await tools.Run(command, $"/d /c \"{Path.Combine(work, "make.cmd")}\"", Read, TimeSpan.FromMinutes(45), stop);
        string[] wanted = ["imaging.iso", "imaging-2023.iso", "boot.wim"];
        if (code == 0 && wanted.All(name => File.Exists(Path.Combine(work, name))))
        {
            return;
        }

        logger.LogWarning("Making boot media ended with {Code}: {Last}", code, string.Join(" | ", lastLines));
        var error = lastLines.LastOrDefault(line => line.StartsWith("Error", StringComparison.OrdinalIgnoreCase))
            ?? lastLines.LastOrDefault();
        throw new BootProblem($"{Step} failed{(error is null ? "." : $": {error}")}");
    }

    private async Task Keep(string work, string key, IReadOnlyList<string> servers, CancellationToken stop)
    {
        Step = "Saving the boot media";
        var iso = Path.Combine(work, "imaging.iso");
        var wim = Path.Combine(work, "boot.wim");
        var made = new BootFile
        {
            Made = clock.GetUtcNow().UtcDateTime,
            Form = Form,
            Key = key,
            Tool = ToolHash() ?? "",
            Servers = [.. servers],
            IsoHash = await HashOf(iso, stop),
            IsoSize = new FileInfo(iso).Length,
            WimHash = await HashOf(wim, stop),
            WimSize = new FileInfo(wim).Length,
        };

        File.Move(iso, Iso, overwrite: true);
        File.Move(Path.Combine(work, "imaging-2023.iso"), Iso2023, overwrite: true);
        File.Move(wim, Wim, overwrite: true);
        lock (file.Gate)
        {
            file.Save(made);
        }
    }

    private static async Task<string> HashOf(string path, CancellationToken stop)
    {
        await using var read = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(read, stop));
    }

    private void DeleteFolder(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("The folder {Folder} could not be removed: {Problem}", path, e.Message);
        }
    }

    // how DISM draws its progress: [==== 40.0% ]
    [GeneratedRegex(@"^\s*\[[= ]*\d+(\.\d+)?%[= ]*\]\s*$")]
    private static partial Regex DismProgress();

    // a line starting with ## is a step in words, undo closes the image again when something fails
    internal static string Script(string adk, string work) => $"""
        @echo off
        call "{adk}\Deployment Tools\DandISetEnv.bat" >nul
        set "OCS=%WinPERoot%\amd64\WinPE_OCs"
        echo ##Copying Windows PE
        call copype.cmd amd64 "{work}\pe" || exit /b 11
        md "{work}\image"
        dism.exe /English /Cleanup-Mountpoints >nul
        echo ##Opening the boot image
        dism.exe /English /Mount-Image /ImageFile:"{work}\pe\media\sources\boot.wim" /Index:1 /MountDir:"{work}\image" || exit /b 12
        echo ##Adding .NET to the boot image
        for %%p in (WinPE-WMI en-us\WinPE-WMI_en-us WinPE-NetFx en-us\WinPE-NetFx_en-us) do dism.exe /English /Image:"{work}\image" /Add-Package /PackagePath:"%OCS%\%%p.cab" || goto undo
        dism.exe /English /Image:"{work}\image" /Set-ScratchSpace:512 || goto undo
        echo ##Adding the imaging tool
        xcopy "{work}\tool" "{work}\image\RabbidLab\" /e /i /q /y || goto undo
        copy /y "{work}\winpeshl.ini" "{work}\image\Windows\System32\winpeshl.ini" || goto undo
        echo ##Saving the boot image
        dism.exe /English /Unmount-Image /MountDir:"{work}\image" /Commit || goto undo
        copy /y "{work}\pe\media\sources\boot.wim" "{work}\boot.wim" || exit /b 14
        echo ##Making the ISO files
        md "{work}\pe\media\EFI\RabbidLab"
        copy /y "{work}\pe\bootbins\bootmgfw_EX.efi" "{work}\pe\media\EFI\RabbidLab\bootmgfw-2023.efi" || exit /b 15
        call MakeWinPEMedia.cmd /ISO "{work}\pe" "{work}\imaging.iso" || exit /b 16
        call MakeWinPEMedia.cmd /ISO "{work}\pe" "{work}\imaging-2023.iso" /bootex || exit /b 17
        exit /b 0
        :undo
        dism.exe /English /Unmount-Image /MountDir:"{work}\image" /Discard >nul
        exit /b 13
        """.ReplaceLineEndings("\r\n");

    private sealed record AdkPart(string Name, string Url, string Setup, string Feature);
}
