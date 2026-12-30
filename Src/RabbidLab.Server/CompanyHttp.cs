namespace RabbidLab.Server;

/// <summary>the tests put a pretend Microsoft and Google in here</summary>
public sealed class CompanyHttp(HttpMessageHandler? handler = null)
{
    public HttpClient Client { get; } = new(handler ?? new HttpClientHandler()) { Timeout = TimeSpan.FromSeconds(20) };
}
