using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace RabbidLab.Tests;

public sealed class ReadsTests : AppTests
{
    [Fact]
    public async Task No_read_asks_for_the_header_that_only_changes_carry()
    {
        var client = await App.SignedIn();
        await client.PostAsJsonAsync("/api/brand", new { accent = "#1FA3A8" });
        client.DefaultRequestHeaders.Remove("X-Rabbid-Lab"); // signed in, and from here on asking as the page's reads do

        var reads = App.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains("GET") == true)
            .Select(e => "/" + e.RoutePattern.RawText!.TrimStart('/'))
            .Where(path => path.StartsWith("/api/", StringComparison.Ordinal) && !path.Contains('{'))
            .Distinct().Order().ToList();
        var refused = new List<string>();
        foreach (var path in reads)
        {
            using var answer = await client.GetAsync(path);
            if ((await answer.Content.ReadAsStringAsync()).Contains("header is missing", StringComparison.Ordinal))
            {
                refused.Add(path);
            }
        }

        var brand = await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/brand");

        Assert.Contains("/api/brand", reads); // the list is the real one
        Assert.True(reads.Count > 20, $"only {reads.Count} reads were found");
        Assert.Empty(refused);
        Assert.Equal("#1FA3A8", brand.Text("accent"));
    }
}
