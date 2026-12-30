using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>tests that save jobs and look at their runs</summary>
public abstract class JobsTestsBase : AppTests
{
    protected static async Task<JsonElement> Listed(HttpClient page, string id) =>
        (await page.GetJson("/api/jobs")).Items("jobs").Single(j => j.Text("id") == id);

    protected static async Task<List<JsonElement>> Runs(HttpClient page, string id) =>
        [.. (await page.GetJson($"/api/jobs/{id}/runs")).EnumerateArray()];

    protected JobRunner Engine => App.Services.GetRequiredService<JobRunner>();
}
