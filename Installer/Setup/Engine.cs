using System;
using System.ComponentModel;
using System.IO;
using System.Reflection;

namespace RabbidLab.Setup;

/// <summary>installs and updates the console; the preview build refuses to</summary>
public sealed partial class Engine(Action<string, double> report)
{
    private readonly SetupLog log = new SetupLog(report);

    public static string Version => Assembly.GetExecutingAssembly().GetName().Version.ToString(3);

    /// <summary>how it went with DNS, null when it wasn't touched</summary>
    public string DnsMessage { get; private set; }

    /// <summary>an update failed and the console is down now</summary>
    public bool ServiceLeftStopped { get; private set; }

    /// <summary>files that couldn't be deleted, null when they all went</summary>
    public string LeftoverMessage { get; private set; }

    /// <summary>what happened to this computer's client, null when it isn't this server's</summary>
    public string ClientMessage { get; private set; }

    public string LogPath => log.Path;

    /// <summary>where Setup moved its own exe, a running one can't be deleted</summary>
    public static string MovedSelf { get; private set; }

    public void Install(Choices choices)
    {
#if PREVIEW
        throw new InvalidOperationException("This is a preview build of Setup. It displays the setup pages only and does not install Rabbid Lab.");
#else
        var problem = choices.Problem();
        if (problem != null)
        {
            throw new InvalidOperationException(problem);
        }

        Directory.CreateDirectory(Path.Combine(choices.InstallDir, "Setup"));
        log.Open(ProgramFolder.InstallLog(choices.InstallDir));
        using (log)
        {
            WriteStart($"Rabbid Lab {Version} setup");
            var service = new ConsoleService(log);
            try
            {
                Install(choices, service);
                log.Step("Completed", 1);
                log.Write("Installation completed.");
            }
            catch (Exception e)
            {
                log.Write("FAILED: " + e);
                if (!(e is ServiceStartException))
                {
                    ServiceLeftStopped = !service.StartAgainIfStopped();
                }

                throw;
            }
        }
#endif
    }

    /// <summary>the Allow in Microsoft Defender button: adds the exclusion and starts the service</summary>
    public void AllowAndStart(Choices choices)
    {
#if PREVIEW
        throw new InvalidOperationException("This is a preview build of Setup. It does not change Microsoft Defender.");
#else
        StartAfter(choices, "Allow in Microsoft Defender", () =>
        {
            Exclude(choices.InstallDir);
            ConsoleService.TryStartFor(TimeSpan.FromSeconds(20));
        });
#endif
    }

    /// <summary>the Try again button</summary>
    public void StartAgain(Choices choices)
    {
#if PREVIEW
        throw new InvalidOperationException("This is a preview build of Setup. It does not start the service.");
#else
        StartAfter(choices, "Try again", () =>
        {
            if (isExcluded)
            {
                ConsoleService.TryStartFor(TimeSpan.FromSeconds(10));
            }
        });
#endif
    }

#if !PREVIEW
    // from Defender, in this run of Setup
    private bool isExcluded;

    private void Install(Choices choices, ConsoleService service)
    {
        var folder = choices.InstallDir;
        var server = ProgramFolder.Server(folder);

        log.Step("Stopping the Rabbid Lab service", 0.02);
        service.Stop();
        ProgramFiles.EndRunningCopies(folder, log);

        log.Step("Copying program files", 0.05);
        ProgramFiles.Install(folder, log);

        if (choices.Https)
        {
            log.Step("Configuring the HTTPS certificate", 0.72);
            ConsoleCertificate.Prepare(choices, log);
        }

        log.Step("Saving the console address configuration", 0.78);
        ConsoleJson.Write(choices, log);

        log.Step("Configuring the Windows Firewall rule", 0.81);
        Firewall.Allow(choices, log);

        var aliases = new DnsAliases(log);
        aliases.RemovePrevious(choices);
        if (choices.AddToDns && choices.ExtraName.Length > 0 && ThisComputer.Domain.Length > 0)
        {
            aliases.Add(choices);
            DnsMessage = aliases.Message;
        }

        log.Step("Installing the Rabbid Lab service", 0.84);
        service.Install(server);

        log.Step("Creating shortcuts and registering the application", 0.88);
        Shortcuts.Create(choices, log);
        Registration.Save(choices, aliases);

        if (choices.AllowInDefender && Defender.WouldBlock(folder))
        {
            log.Step("Allowing Rabbid Lab in Microsoft Defender", 0.89);
            isExcluded = Defender.AllowBeforeStart(folder, log);
        }

        log.Step("Starting the Rabbid Lab service", 0.9);
        service.Start(choices.Port, server, isExcluded);
    }

    private void StartAfter(Choices choices, string what, Action prepare)
    {
        log.Open(ProgramFolder.InstallLog(choices.InstallDir));
        using (log)
        {
            WriteStart(what);
            try
            {
                prepare();
                new ConsoleService(log).Start(choices.Port, ProgramFolder.Server(choices.InstallDir), isExcluded);
                log.Write("Installation completed.");
            }
            catch (Exception e)
            {
                log.Write("FAILED: " + e);
                throw;
            }
        }
    }

    private void Exclude(string folder)
    {
        try
        {
            Defender.AddExclusions(folder, log);
            isExcluded = true;
        }
        catch (Exception e) when (e is InvalidOperationException || e is Win32Exception)
        {
            var problem = new StartProblem
            {
                BlockedBy = BlockedBy.ExclusionRefused,
                Server = ProgramFolder.Server(folder),
                Error = e.Message.Trim(),
            };
            throw new ServiceStartException(StartFixes.For(problem), e);
        }
    }

    private void WriteStart(string what) =>
        log.Write($"--- {what}, {DateTime.Now:yyyy-MM-dd HH:mm:ss}, as {Environment.UserDomainName}\\{Environment.UserName}");
#endif
}
