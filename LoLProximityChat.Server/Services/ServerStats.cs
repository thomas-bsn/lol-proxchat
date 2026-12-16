using System.Collections.Concurrent;

namespace LoLProximityChat.Server.Services
{
    // Health counters for /admin: open connections and message rates
    public class ServerStats
    {
        private readonly ConcurrentDictionary<string, byte> _connections = new();
        private readonly TimeProvider _time;
        public RateCounter Positions { get; }
        public RateCounter VolumeMessages { get; }
        public DateTimeOffset Started { get; }

        public ServerStats(TimeProvider? time = null)
        {
            _time = time ?? TimeProvider.System;
            Positions = new RateCounter(_time);
            VolumeMessages = new RateCounter(_time);
            Started = _time.GetUtcNow();
        }

        public void Connected(string connectionId) => _connections[connectionId] = 0;
        public void Disconnected(string connectionId) => _connections.TryRemove(connectionId, out _);
        public int Connections => _connections.Count;
        public TimeSpan Uptime => _time.GetUtcNow() - Started;
    }

    // Events per second over the last full window of at least 2 s
    public class RateCounter(TimeProvider time)
    {
        private long _total;
        private (DateTimeOffset at, long total) _previous = (time.GetUtcNow(), 0), _current = (time.GetUtcNow(), 0);
        private readonly object _lock = new();

        public void Add(long n = 1) => Interlocked.Add(ref _total, n);

        public double PerSecond
        {
            get
            {
                lock (_lock)
                {
                    var now = time.GetUtcNow();
                    if (now - _current.at >= TimeSpan.FromSeconds(2))
                        (_previous, _current) = (_current, (now, Interlocked.Read(ref _total)));
                    var seconds = (_current.at - _previous.at).TotalSeconds;
                    return seconds > 0 ? (_current.total - _previous.total) / seconds : 0;
                }
            }
        }
    }
}
