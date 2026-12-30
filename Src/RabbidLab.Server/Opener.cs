using System.ComponentModel;
using System.Diagnostics;

namespace RabbidLab.Server;

/// <summary>what the Start menu and desktop shortcuts run, --open and an address. Starts the service when nobody answers there</summary>
public static class Opener
{
    /// <summary>the exit code</summary>
    public static async Task<int> Open(string address)
    {
        var isAddress = Uri.TryCreate(address, UriKind.Absolute, out var site);
        if (!isAddress || (site!.Scheme != Uri.UriSchemeHttps && site.Scheme != Uri.UriSchemeHttp))
        {
            return 1;
        }

        // twice, a service that's just starting needs a moment
        if (!await Answers(site) && !await AnswersAfter(TimeSpan.FromSeconds(2), site))
        {
            StartService();
            await WaitForAnswer(site);
        }

        try
        {
            Process.Start(new ProcessStartInfo(site.ToString()) { UseShellExecute = true })?.Dispose();
            return 0;
        }
        catch (Win32Exception)
        {
            // no browser here
            return 1;
        }
    }

    /// <summary>whether our health check answers there. Any certificate will do, nothing secret is sent</summary>
    public static async Task<bool> Answers(Uri site)
    {
        using var handler = new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3) };
        try
        {
            using var answer = await http.GetAsync(new Uri(site, "/api/health"));
            return answer.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }

    private static async Task WaitForAnswer(Uri site)
    {
        for (var second = 0; second < 30; second++)
        {
            if (await AnswersAfter(TimeSpan.FromSeconds(1), site))
            {
                return;
            }
        }
    }

    private static async Task<bool> AnswersAfter(TimeSpan wait, Uri site)
    {
        await Task.Delay(wait);
        return await Answers(site);
    }

    // through Setup, it asks for permission and shows what it's doing
    private static void StartService()
    {
        var setup = Path.Combine(AppContext.BaseDirectory, "Setup", "RabbidLab-Setup.exe");
        if (!OperatingSystem.IsWindows() || !File.Exists(setup))
        {
            return;
        }

        try
        {
            // never wait for it, we run from the program folder and would keep an update from replacing the files
            Process.Start(new ProcessStartInfo(setup, "/service start") { UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception)
        {
            // they said no, the browser opens anyway and says it can't connect
        }
    }
}
