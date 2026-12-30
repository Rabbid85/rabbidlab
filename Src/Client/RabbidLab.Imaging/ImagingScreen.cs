using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RabbidLab.Imaging;

/// <summary>the whole screen of a computer in Windows PE: captures it, reimages it, or waits until it's approved</summary>
internal sealed class ImagingScreen : Form
{
    private readonly Media media;
    private Status status = new("Starting", "Connecting to the network.");

    public ImagingScreen(Media media)
    {
        this.media = media;
        Text = "Rabbid Lab imaging";
        FormBorderStyle = FormBorderStyle.None;
        WindowState = FormWindowState.Maximized;
        BackColor = Color.FromArgb(10, 26, 51);
        DoubleBuffered = true;
        KeyPreview = true;
        SetStyle(ControlStyles.ResizeRedraw, true);
        Cursor.Hide();

        // closing it would restart the computer
        FormClosing += (_, e) => e.Cancel = e.CloseReason == CloseReason.UserClosing;
        Shown += async (_, _) => await Start();
    }

    protected override void OnPaint(PaintEventArgs e) => ScreenPainter.Draw(e.Graphics, ClientSize, status);

    private async Task Start()
    {
        using var capture = await Task.Run(() => DiskCapture.Find(media));
        if (capture is not null)
        {
            await CaptureImage(capture);
            return;
        }

        var reimage = await Task.Run(() => DiskInstall.Find(media));
        if (reimage is not null && await InstallImage(reimage))
        {
            return;
        }

        await WaitForApproval();
    }

    private async Task CaptureImage(DiskCapture capture)
    {
        var (end, isDone) = await Task.Run(() => capture.Run(Show));
        Show(end);
        if (isDone)
        {
            await Task.Delay(10000);
            await RunWpeUtil("shutdown");
        }
    }

    private async Task WaitForApproval()
    {
        using var list = await Task.Run(() => new WaitingList(media, ThisComputer.Read()));
        while (true)
        {
            var now = await Task.Run(list.Report);
            Show(now);
            if (now.IsRemoved)
            {
                return;
            }

            if (now.Token is null)
            {
                await Task.Delay(now.IsWaiting ? 5000 : 4000);
                continue;
            }

            if (await InstallImage(new DiskInstall(media, now.Token)))
            {
                return;
            }

            list.StartOver();
        }
    }

    // false when it failed with no Windows to go back to, then it waits in Rabbid Lab again, which says why
    private async Task<bool> InstallImage(DiskInstall install)
    {
        using (install)
        {
            var (end, mustRestart) = await Task.Run(() => install.Run(Show));
            Show(end);
            await Task.Delay(mustRestart ? 15000 : 30000);
            if (mustRestart)
            {
                await RunWpeUtil("reboot");
            }

            return mustRestart;
        }
    }

    private static Task RunWpeUtil(string command) => Task.Run(() => new WindowsTool("wpeutil.exe", command).Run());

    private void Show(Status now)
    {
        if (InvokeRequired)
        {
            BeginInvoke(new Action(() => Show(now)));
        }
        else if (!now.LooksLike(status))
        {
            status = now;
            Invalidate();
        }
    }
}
