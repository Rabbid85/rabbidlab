using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RabbidLab.Setup;

// --snapshot <folder>: a picture of every page, the preview build has more switches for it
public partial class MainWindow
{
    private bool isSnapshot;
    private FrameworkElement drawn;

    /// <summary>draws every page into the folder, off screen</summary>
    public void Snapshot(string folder)
    {
        isSnapshot = true;
        Directory.CreateDirectory(folder);
        drawn = (FrameworkElement) Content;
        Content = null;
#if PREVIEW
        ApplyPreviewSwitches();
#endif
        for (var i = 0; i < pages.Count; i++)
        {
            if (pages[i].IsSkipped())
            {
                continue;
            }

            PreparePage(pages[i].Key);
            Show(i);
            Draw(folder, $"{i + 1}-{pages[i].Key}");
        }

#if PREVIEW
        DrawEditPages(folder);
#endif
    }

    private void PreparePage(string key)
    {
        switch (key)
        {
            case "address":
                LookUpNow();
                break;
            case "work":
                WorkHeading.Text = $"Setup is performing the following actions on {Environment.MachineName}";
                ShowTask("Checking this computer");
                ShowTask("Stopping the Rabbid Lab service");
                ShowTask("Copying program files");
                ShowProgress(0.46);
                break;
            case "done":
                ShowPreviewResult();
                break;
        }
    }

    private void LookUpNow()
    {
        var typed = new Choices { ExtraName = TypedName };
        var (found, where) = LookUp(typed.ExtraFullName);
        ShowDns(typed, found, where);
    }

    private void Draw(string folder, string name)
    {
        LayOut();
        var before = Height;
        GrowToFit();
        if (Height != before)
        {
            LayOut();
        }

        var bitmap = new RenderTargetBitmap((int) Width * 2, (int) Height * 2, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(drawn);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(Path.Combine(folder, name + ".png")))
        {
            png.Save(file);
        }

        // as on screen, only the first page makes the window taller
        isSized = true;
    }

    private void LayOut()
    {
        drawn.Measure(new Size(Width, Height));
        drawn.Arrange(new Rect(0, 0, Width, Height));
        drawn.UpdateLayout();
    }

#if PREVIEW
    private static string PreviewSwitch(string name) => CommandLine.ValueOf(App.StartArgs, "preview" + name);

    // /previewcert=own, /previewdefender=yes, /previewport80=<program> and /previewnewer=<version>
    private void ApplyPreviewSwitches()
    {
        if (PreviewSwitch("cert") == "own")
        {
            OwnCertChoice.IsChecked = true;
        }

        if (PreviewSwitch("defender") == "yes")
        {
            defenderWouldBlock = true;
            DefenderSection.Visibility = Visibility.Visible;
        }

        if (!string.IsNullOrEmpty(PreviewSwitch("port80")))
        {
            port80User = PreviewSwitch("port80");
            ShowRedirect();
        }

        if (!string.IsNullOrEmpty(PreviewSwitch("newer")))
        {
            newer = new SetupUpdate { Version = PreviewSwitch("newer") };
            DescribeUpdate();
        }
    }

    // /previewfail=<kind>, and /previewtried=yes for after a Try again
    private void ShowPreviewResult()
    {
        var kind = PreviewSwitch("fail");
        if (kind == null)
        {
            ShowResult(null);
            return;
        }

        ShowResult(new ServiceStartException(StartFixes.For(PreviewProblem(kind)), null));
        if (PreviewSwitch("tried") == "yes")
        {
            ShowLastAttempt();
        }
    }

    private StartProblem PreviewProblem(string kind)
    {
        var problem = new StartProblem
        {
            Server = ProgramFolder.Server(choices.InstallDir),
            Rule = "01443614-cd74-433a-b99e-2ecdc07bfc25",
            Hash = "3A7F2C9E41B05D86E2F4A9C1077B3D58C6E1F2A49B8D0E7C35A6F1B2C4D9E087",
        };
        switch (kind)
        {
            case "asr":
                problem.BlockedBy = BlockedBy.DefenderRule;
                break;
            case "asr-excluded":
                problem.BlockedBy = BlockedBy.DefenderRule;
                problem.WasExcluded = true;
                break;
            case "asr-managed":
                problem.BlockedBy = BlockedBy.DefenderRule;
                problem.LocalExclusionsCount = false;
                break;
            case "asr-intune":
                problem.BlockedBy = BlockedBy.DefenderRule;
                problem.LocalExclusionsCount = false;
                problem.ManagedBy = "Intune";
                break;
            case "asr-gpo":
                problem.BlockedBy = BlockedBy.DefenderRule;
                problem.LocalExclusionsCount = false;
                problem.ManagedBy = "Group Policy";
                break;
            case "defender":
                problem.BlockedBy = BlockedBy.DefenderAntivirus;
                break;
            case "applocker":
                problem.BlockedBy = BlockedBy.AppLocker;
                break;
            case "wdac":
                problem.BlockedBy = BlockedBy.ApplicationControl;
                break;
            case "stopped":
                problem.BlockedBy = BlockedBy.Crash;
                problem.Error = "Failed to bind to address http://[::]:8420: address already in use.";
                break;
            case "silent":
                problem.BlockedBy = BlockedBy.NoAnswer;
                problem.Error = "8420";
                break;
            case "notallowed":
                problem.BlockedBy = BlockedBy.ExclusionRefused;
                problem.Error = "Add-MpPreference : Operation failed with the following error: 0x800106ba.";
                break;
            case "error":
                problem.BlockedBy = BlockedBy.WindowsError;
                problem.Error = "The service did not respond to the start or control request in a timely fashion (error 1053)";
                break;
        }

        return problem;
    }

    // /previewedit=yes: the settings of an update, and the pages that Change opens
    private void DrawEditPages(string folder)
    {
        if (mode != Mode.Install || PreviewSwitch("edit") != "yes")
        {
            return;
        }

        ShowPage("settings");
        Draw(folder, "edit-settings");
        foreach (var key in new[] { "address", "security", "options" })
        {
            editing = key;
            ShowPage(key);
            if (key == "address")
            {
                LookUpNow();
            }

            Draw(folder, "edit-" + key);
        }

        editing = null;
    }
#else
    private void ShowPreviewResult() => ShowResult(null);
#endif
}
