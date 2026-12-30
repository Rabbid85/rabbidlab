using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Xml;
using Mode = RabbidLab.Setup.MainWindow.Mode;

namespace RabbidLab.Setup;

// RabbidLab-Setup.exe                      installs or updates, in the window
//   /config=RabbidLab.xml                  answers from that file; one next to Setup is found by itself
//   /quiet /acceptlicense [/log=file]      without the window
//   /port= /name= /installname= /adddns /certsubject= /http /nofirewall /noredirect /dir= /nostartmenu /desktop /nodesktop /nodefender
//   /uninstall [/everything] [/quiet]      removes it; the uninstaller removes everything unless there's a /keepdata
//   /service start|stop|restart            the shortcut starts a stopped service with it
//   --snapshot folder                      a picture of every page
// quiet exit codes: 0 it worked, 1 it failed and the log says why, 2 the license wasn't accepted
public partial class App : Application
{
#if UNINSTALLER
    private static readonly bool IsUninstaller = true;
#else
    private static readonly bool IsUninstaller = false;
#endif

    /// <summary>a newer Setup is started with the same command line</summary>
    public static string[] StartArgs = [];

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        StartArgs = e.Args;
        Exit += (_, _) => DeleteMovedSelf();
        if (ArgumentAfter("snapshot") is string folder)
        {
            DrawPages(folder);
            Shutdown(0);
        }
        else if (Has("service"))
        {
            ControlService((ArgumentAfter("service") ?? "restart").ToLowerInvariant());
            Shutdown(0);
        }
        else if (IsUninstaller || Has("uninstall"))
        {
            Remove();
        }
        else
        {
            Install();
        }
    }

    private static bool Has(string name) => CommandLine.Has(StartArgs, name);

    private static bool IsQuiet => Has("quiet") || Has("silent") || Has("q");

    private static QuietSetup QuietSetup()
    {
        var log = CommandLine.ValueOf(StartArgs, "log");
        var usual = Path.Combine(Path.GetTempPath(), "RabbidLab-Setup.log");
        return new QuietSetup(string.IsNullOrEmpty(log) ? usual : log);
    }

    // null when the switch isn't there or is the last one
    private static string ArgumentAfter(string name)
    {
        var at = Array.FindIndex(StartArgs, arg => CommandLine.Split(arg).Name == name);
        return at >= 0 ? StartArgs.ElementAtOrDefault(at + 1) : null;
    }

    private static void DrawPages(string folder)
    {
        var choices = Choices.Load(StartArgs);
#if PREVIEW
        // /previewinstalled=<version> draws an update, none a new installation
        var installed = CommandLine.ValueOf(StartArgs, "previewinstalled");
        if (!string.IsNullOrEmpty(installed))
        {
            choices.InstalledVersion = installed == "none" ? null : installed;
        }
#endif
        new MainWindow(Has("uninstall") ? Mode.Uninstall : Mode.Install, choices).Snapshot(folder);
    }

    private void Remove()
    {
        if (!IsQuiet)
        {
            Open(new MainWindow(Mode.Uninstall, new Choices()));
            return;
        }

        var everything = IsUninstaller ? !Has("keepdata") : Has("everything") || Has("deletedata");
        Shutdown(QuietSetup().Remove(everything));
    }

    private void Install()
    {
        Choices choices;
        try
        {
            choices = Choices.Load(StartArgs);
        }
        catch (Exception e) when (IsBadAnswerFile(e))
        {
            QuietSetup().Write("Installation did not start. Setup cannot use the answer file. " + e.Message);
            if (!IsQuiet)
            {
                new MessageWindow($"Setup cannot use the answer file. {e.Message}\n\nCorrect the answer file, and then run Setup again.").ShowDialog();
            }

            Shutdown(1);
            return;
        }

        // only an answer file named with /config= can make it quiet
        if (IsQuiet || (choices.ConfigNamed && choices.Quiet))
        {
            Shutdown(QuietSetup().Install(choices, StartArgs));
        }
        else
        {
            Open(new MainWindow(Mode.Install, choices));
        }
    }

    private void Open(MainWindow window)
    {
        MainWindow = window;
        MainWindow.Show();
    }

    private static bool IsBadAnswerFile(Exception e) => e is IOException
        || e is XmlException
        || e is InvalidDataException
        || e is UnauthorizedAccessException
        || e is SecurityException
        || e is ArgumentException
        || e is NotSupportedException;

    // stopping and starting can take a minute each, so the window opens first
    private static void ControlService(string action)
    {
        var window = new MessageWindow($"{Doing(action)} the {Edition.Name} service…") { IsBusy = true };
        window.ContentRendered += async (_, _) =>
        {
            var (worked, message) = await Task.Run(() => TryControl(action));
            window.Message = message;
            window.IsBusy = false;

            // from the shortcut, there's nothing left to click once it runs
            if (action == "start" && worked)
            {
                await Task.Delay(2500);
                window.Close();
            }
        };
        window.ShowDialog();
    }

    private static string Doing(string action)
    {
        switch (action)
        {
            case "stop":
                return "Stopping";
            case "restart":
                return "Restarting";
            default:
                return "Starting";
        }
    }

    private static (bool Worked, string Message) TryControl(string action)
    {
        try
        {
            return (true, ConsoleService.Control(action));
        }
        catch (Exception e)
        {
            return (false, $"Could not {action} the Rabbid Lab service. {e.Message}\n\nFor more information, see Event Viewer > Windows Logs > Application.");
        }
    }

    // a running exe can't delete itself, so cmd does it once this one is gone
    private static void DeleteMovedSelf()
    {
        if (Engine.MovedSelf == null)
        {
            return;
        }

        Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping 127.0.0.1 -n 3 > nul & del /f /q \"{Engine.MovedSelf}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            WindowStyle = ProcessWindowStyle.Hidden,
        });
    }

    // the × in a text box
    private void ClearBox_Click(object sender, RoutedEventArgs e)
    {
        var box = (TextBox) ((Button) sender).TemplatedParent;
        box.Clear();
        box.Focus();
    }
}
