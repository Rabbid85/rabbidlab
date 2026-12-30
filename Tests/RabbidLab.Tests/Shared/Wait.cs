namespace RabbidLab.Tests;

/// <summary>waits for something that happens in the background, and no longer than that</summary>
internal static class Wait
{
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(30);

    public static Task Until(Func<bool> isDone, string what = "it") => Until(() => Task.FromResult(isDone()), what);

    public static async Task Until(Func<Task<bool>> isDone, string what = "it")
    {
        var end = DateTime.UtcNow + Longest;
        while (!await isDone())
        {
            Assert.True(DateTime.UtcNow < end, $"waited {Longest.TotalSeconds} seconds for {what}");
            await Task.Delay(10);
        }
    }
}
