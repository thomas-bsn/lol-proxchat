using LoLProximityChat.Core.Services;

namespace LoLProximityChat.Tests;

public class TrackerLoopTests
{
    [Fact]
    public async Task Sends_each_position_and_never_runs_two_ticks_at_once()
    {
        int running = 0, maxRunning = 0, sent = 0;
        var tenSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loop = new TrackerLoop(
            () =>
            {
                maxRunning = Math.Max(maxRunning, Interlocked.Increment(ref running));
                Thread.Sleep(2);
                Interlocked.Decrement(ref running);
                return (100f, 200f);
            },
            async (x, y) =>
            {
                Assert.Equal((100f, 200f), (x, y));
                await Task.Delay(2); // a slow server send must not let the next tick start
                if (++sent == 10) tenSent.TrySetResult();
            },
            intervalMs: 1);

        loop.Start();
        loop.Start(); // already running: no second loop
        await tenSent.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await loop.StopAsync();

        Assert.Equal(1, maxRunning);
    }

    [Fact]
    public async Task Keeps_tracking_after_a_failed_tick()
    {
        int ticks = 0;
        var recovered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loop = new TrackerLoop(
            () => ++ticks <= 3 ? throw new InvalidOperationException("window gone") : (1f, 1f),
            (_, _) => { recovered.TrySetResult(); return Task.CompletedTask; },
            intervalMs: 1);

        loop.Start();
        await recovered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await loop.StopAsync();
    }

    [Fact]
    public async Task No_tick_runs_once_stopped()
    {
        int ticks = 0;
        var loop = new TrackerLoop(() => { Interlocked.Increment(ref ticks); return null; }, (_, _) => Task.CompletedTask, intervalMs: 1);

        loop.Start();
        await Task.Delay(20);
        await loop.StopAsync();
        var after = ticks;
        await Task.Delay(20);

        Assert.True(after > 0);
        Assert.Equal(after, ticks);
    }
}
