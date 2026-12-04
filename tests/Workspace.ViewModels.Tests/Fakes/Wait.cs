namespace Workspace.ViewModels.Tests.Fakes;

internal static class Wait
{
    /// <summary>Polls until <paramref name="condition"/> holds; fails the test after 10 s.</summary>
    public static async Task UntilAsync(Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (!condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }
}
