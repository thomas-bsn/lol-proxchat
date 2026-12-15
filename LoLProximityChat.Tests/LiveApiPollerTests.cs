using LoLProximityChat.Core.Models;
using LoLProximityChat.Core.Services;

namespace LoLProximityChat.Tests;

public class LiveApiPollerTests
{
    // Plays the given Live API answers (true = in game, false = request failed), then keeps failing.
    private static async Task<(int started, int ended)> Run(params bool[] answers)
    {
        int i = 0, started = 0, ended = 0;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var poller = new LiveApiPoller(() =>
        {
            var ok = i < answers.Length ? answers[i] : false;
            if (++i == answers.Length + LiveApiPoller.FailuresBeforeGameEnd + 2) done.TrySetResult();
            return ok ? Task.FromResult(new GameState { IsInGame = true })
                      : Task.FromException<GameState>(new HttpRequestException("timeout"));
        }, pollIntervalMs: 1);
        poller.OnGameStarted += () => started++;
        poller.OnGameEnded   += () => ended++;
        poller.Start();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
        poller.Stop();
        return (started, ended);
    }

    [Fact]
    public async Task A_lag_shorter_than_the_failure_limit_does_not_end_the_game()
    {
        var lag = Enumerable.Repeat(false, LiveApiPoller.FailuresBeforeGameEnd - 1);
        var answers = new[] { true }.Concat(lag).Append(true).ToArray();

        var (started, ended) = await Run(answers);

        Assert.Equal(1, started);
        Assert.Equal(1, ended); // only the real end, after the answers run out
    }

    [Fact]
    public async Task The_game_ends_once_after_enough_consecutive_failures()
    {
        var (started, ended) = await Run(true, true);

        Assert.Equal(1, started);
        Assert.Equal(1, ended);
    }
}
