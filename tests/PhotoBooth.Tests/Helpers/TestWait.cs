namespace PhotoBooth.Tests.Helpers;

public static class TestWait
{
    /// <summary>Polls until <paramref name="condition"/> holds; fails the test after <paramref name="timeoutMs"/>.</summary>
    public static async Task UntilAsync(Func<bool> condition, string because, int timeoutMs = 5000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline)
            {
                Assert.Fail($"Timed out waiting for: {because}");
            }

            await Task.Delay(1);
        }
    }

    /// <summary>
    /// Advances manual time in steps until the operation finishes. Needed when the code under test waits on
    /// timers that are only created after earlier awaits complete.
    /// </summary>
    public static async Task PumpAsync(ManualTimeProvider time, Task operation, TimeSpan step, int maxIterations = 1000)
    {
        for (var i = 0; i < maxIterations && !operation.IsCompleted; i++)
        {
            time.Advance(step);
            await Task.Delay(1);
        }

        Assert.True(operation.IsCompleted, "The operation did not complete while time was advancing.");
        await operation;
    }
}
