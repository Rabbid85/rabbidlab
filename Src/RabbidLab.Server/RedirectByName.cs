using System.Net;
using System.Security.Cryptography;

namespace RabbidLab.Server;

/// <summary>when IIS or another web server has port 80, we ask Windows for the console's names only and leave it the rest</summary>
public sealed class RedirectByName(Redirect.Plan plan, ConsoleNames names, ILogger<RedirectByName> log) : BackgroundService
{
    private const string CheckPath = "/.rabbidlab-redirect";
    private const string CheckHeader = "X-Rabbid-Lab-Redirect";
    private const int AlreadyExists = 183;

    private readonly string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
    private readonly Dictionary<string, HttpListener> open = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim wake = new(0);
    private volatile IReadOnlyList<Claim> claims = [];

    /// <summary>whether requests for a name get here, or why not</summary>
    public sealed record Claim(string Name, bool Works, string? Problem);

    public IReadOnlyList<Claim> Claims => claims;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        names.Changed += Wake;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    await ClaimNames(stop);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // tried again when a name changes
                    log.LogWarning(e, "The names on port {Port} could not be looked at", plan.Port);
                }

                await wake.WaitAsync(stop);
            }
        }
        catch (OperationCanceledException)
        {
            // the server is stopping
        }
        finally
        {
            names.Changed -= Wake;
            foreach (var listener in open.Values)
            {
                listener.Close();
            }

            open.Clear();
        }
    }

    private void Wake() => wake.Release();

    private async Task ClaimNames(CancellationToken stop)
    {
        var added = names.All().SelectMany(n => new[] { n.Name, n.Full });
        var wanted = Redirect.OwnNames(names.Install.Name(), added, Environment.MachineName, Addresses.ComputerDomain());
        foreach (var gone in open.Keys.Except(wanted, StringComparer.OrdinalIgnoreCase).ToList())
        {
            open[gone].Close();
            open.Remove(gone);
        }

        var found = new List<Claim>();
        foreach (var name in wanted)
        {
            var problem = open.ContainsKey(name) ? null : Listen(name);

            // a web server that took every name first still gets the requests
            if (problem is null && await GetsHere(name, stop) == false)
            {
                problem = $"Another web server on this computer handles every name on port {plan.Port} first.";
            }

            if (problem is not null)
            {
                log.LogWarning(
                    "Port {Port} is shared with another web server, and http://{Name}/ can't be redirected to {Product}: {Problem}",
                    plan.Port,
                    name,
                    Product.Name,
                    problem);
            }

            found.Add(new Claim(name, problem is null, problem));
        }

        var working = found.Where(c => c.Works).Select(c => $"http://{c.Name}/").ToList();
        if (working.Count > 0)
        {
            log.LogInformation(
                "Port {Port} is shared with another web server: {Names} redirect to {Product}",
                plan.Port,
                string.Join(", ", working),
                Product.Name);
        }

        claims = found;
    }

    /// <summary>null means Windows gave us the name</summary>
    private string? Listen(string name)
    {
        var listener = new HttpListener();
        listener.Prefixes.Add($"http://{name}:{plan.Port}/");
        try
        {
            listener.Start();
        }
        catch (HttpListenerException e)
        {
            listener.Close();
            return e.NativeErrorCode == AlreadyExists ? $"Another web server on this computer already serves http://{name}/." : e.Message;
        }

        open[name] = listener;
        _ = Serve(listener);
        return null;
    }

    private async Task Serve(HttpListener listener)
    {
        while (listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync();
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }

            try
            {
                Answer(context);
            }
            catch (Exception e) when (e is HttpListenerException or InvalidOperationException or ObjectDisposedException)
            {
                // the browser went away
            }
        }
    }

    private void Answer(HttpListenerContext context)
    {
        var response = context.Response;
        var raw = context.Request.RawUrl;
        if (context.Request.Url is not { } url)
        {
            response.StatusCode = 400;
        }
        else if (url.AbsolutePath == CheckPath)
        {
            response.StatusCode = 204;
            response.Headers[CheckHeader] = token;
        }
        else
        {
            response.Redirect(Redirect.Target(plan, url.Host, raw?.StartsWith('/') == true ? raw : url.PathAndQuery));
        }

        response.Close();
    }

    /// <summary>asks this computer for the name and looks who answers, null when nobody did</summary>
    private async Task<bool?> GetsHere(string name, CancellationToken stop)
    {
        try
        {
            using var handler = new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
            using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{plan.Port}{CheckPath}");
            request.Headers.Host = name;
            using var response = await http.SendAsync(request, stop);
            return response.Headers.TryGetValues(CheckHeader, out var values) && values.Contains(token);
        }
        catch (Exception e) when (e is HttpRequestException || (e is TaskCanceledException && !stop.IsCancellationRequested))
        {
            return null;
        }
    }
}
