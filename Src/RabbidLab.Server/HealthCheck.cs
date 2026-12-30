namespace RabbidLab.Server;

/// <summary>--health, for Docker. The image has no curl</summary>
public static class HealthCheck
{
    private static readonly string[] EveryAddress = ["://+", "://*", "://0.0.0.0", "://[::]"];

    /// <summary>0 when the console answers, 1 when it doesn't</summary>
    public static async Task<int> Run()
    {
        var urls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS") ?? $"http://+:{Product.DefaultPort}";
        var url = urls.Split(';')[0];
        foreach (var address in EveryAddress)
        {
            url = url.Replace(address, "://127.0.0.1");
        }

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
        try
        {
            using var answer = await http.GetAsync(url.TrimEnd('/') + "/api/health");
            return answer.IsSuccessStatusCode ? 0 : 1;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return 1;
        }
    }
}
