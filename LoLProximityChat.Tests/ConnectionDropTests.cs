using LoLProximityChat.Core.Voice;
using SIPSorcery.Net;

namespace LoLProximityChat.Tests;

// When a voice connection counts as lost: a 1 s Wi-Fi blip ("disconnected", then "connected" again) must not redial
public class ConnectionDropTests
{
    readonly List<(TimeSpan time, TaskCompletionSource done)> _waits = [];
    readonly ConnectionDrop _drop;
    int _failed;

    public ConnectionDropTests()
    {
        _drop = new ConnectionDrop(time => { var tcs = new TaskCompletionSource(); _waits.Add((time, tcs)); return tcs.Task; });
        _drop.Failed += () => _failed++;
    }

    void ReleaseWaits() { foreach (var w in _waits.ToList()) w.done.SetResult(); }

    [Fact]
    public void Failed_is_lost_at_once()
    {
        _drop.OnState(RTCPeerConnectionState.failed);
        Assert.Equal(1, _failed);
    }

    [Fact]
    public void Disconnected_is_lost_only_if_it_lasts_the_grace_period()
    {
        _drop.OnState(RTCPeerConnectionState.connected);
        _drop.OnState(RTCPeerConnectionState.disconnected);
        Assert.Equal(0, _failed);
        Assert.Equal(ConnectionDrop.Grace, Assert.Single(_waits).time);

        ReleaseWaits();
        Assert.Equal(1, _failed);
    }

    [Fact]
    public void Disconnected_then_connected_again_within_the_grace_period_is_not_lost()
    {
        _drop.OnState(RTCPeerConnectionState.disconnected);
        _drop.OnState(RTCPeerConnectionState.connected);
        ReleaseWaits();
        Assert.Equal(0, _failed);
    }

    [Fact]
    public void A_second_blip_restarts_the_grace_period()
    {
        _drop.OnState(RTCPeerConnectionState.disconnected);
        _drop.OnState(RTCPeerConnectionState.connected);
        _drop.OnState(RTCPeerConnectionState.disconnected);
        _waits[0].done.SetResult(); // the first blip's timer ends: the second one is still within its grace
        Assert.Equal(0, _failed);
        _waits[1].done.SetResult();
        Assert.Equal(1, _failed);
    }
}
