namespace LoLProximityChat.Core.Services
{
    // Every champion icon on the minimap followed frame to frame, own team and enemy apart (#39 "puis mieux"): a
    // constant-velocity prediction (alpha-beta: the blob centre is taken as is, the velocity smoothed) and a greedy
    // assignment, nearest predicted pair first, inside a gate that widens while a track goes unseen.
    // LoLProxChat's research recommends exactly this ("Norfair-style MOT", docs/plans/2026-06-03-cv-tracking-research.md,
    // f78993a) but its tracker never built it: it follows one icon and re-picks it from nearby blobs every frame.
    // Here "ours" is one track's id (MinimapDetector), so an icon that carries on someone else's track is never ours.
    public sealed class IconTracks
    {
        public sealed class Track
        {
            public int Id;
            public bool Teal;
            public float X, Y, Vx, Vy;     // region pixels, pixels per second
            public double LastSeenMs;
            public double RunStartMs;      // first frame of the current unbroken run of sightings
            public int Hits;               // frames matched
            public bool Matched;           // matched on the last Update
            public bool WasMatched;        // ... and on the one before
            public bool SeenWithOurs;      // on screen at the same time as ours: someone else (MinimapDetector)
            // camera dwell samples (CameraDwell)
            public List<(double t, double dt, bool readable, bool inView)> Samples = new();
        }

        // as long as a stack is followed (MinimapDetector.MaxStackedMs): a teammate merged with us comes out on its own track
        public const double TtlMs = 15_000;
        private const float MaxSpeed = 40;        // px/s: a flash, not a teleport (a recall makes a new track)
        private const double MaxCoastMs = 300;    // about a frame: an icon unseen longer has stopped or turned (merged, hidden)
        private readonly List<Track> _tracks = new();
        private readonly Dictionary<MinimapDetector.Blob, Track> _of = new(ReferenceEqualityComparer.Instance);
        private int _nextId = 1;

        public IReadOnlyList<Track> All => _tracks;
        public Track? Of(MinimapDetector.Blob b) => _of.GetValueOrDefault(b);
        public Track? Get(int id) => id <= 0 ? null : _tracks.Find(t => t.Id == id);

        public void Reset() { _tracks.Clear(); _of.Clear(); }

        public static (float x, float y) Predict(Track t, double now)
        {
            float s = (float)(Math.Min(now - t.LastSeenMs, MaxCoastMs) / 1000);
            return (t.X + t.Vx * s, t.Y + t.Vy * s);
        }

        public void Update(IReadOnlyList<MinimapDetector.Blob> teal, IReadOnlyList<MinimapDetector.Blob> red, double now, int diam)
        {
            _of.Clear();
            foreach (var t in _tracks) (t.WasMatched, t.Matched) = (t.Matched, false);
            Assign(teal, true, now, diam);
            Assign(red, false, now, diam);
            _tracks.RemoveAll(t => now - t.LastSeenMs > TtlMs);
        }

        private void Assign(IReadOnlyList<MinimapDetector.Blob> dets, bool teal, double now, int diam)
        {
            var pairs = new List<(float d, MinimapDetector.Blob b, Track t)>();
            foreach (var t in _tracks)
            {
                if (t.Teal != teal) continue;
                var p = Predict(t, now);
                // an icon walks about a third of its width a second; a fresh frame allows most of an icon (a flash
                // shows as a new track, which the detector's own reach rules then judge)
                float gate = diam * (0.8f + 0.3f * (float)Math.Min(4, (now - t.LastSeenMs) / 1000));
                foreach (var b in dets)
                {
                    float d = MathF.Sqrt((b.Cx - p.x) * (b.Cx - p.x) + (b.Cy - p.y) * (b.Cy - p.y));
                    if (d <= gate) pairs.Add((d, b, t));
                }
            }
            pairs.Sort((a, b) => a.d.CompareTo(b.d));
            foreach (var (_, b, t) in pairs)
            {
                if (t.Matched || _of.ContainsKey(b)) continue;
                double dt = Math.Max(1, now - t.LastSeenMs) / 1000;
                float vx = (float)((b.Cx - t.X) / dt), vy = (float)((b.Cy - t.Y) / dt);
                t.Vx = Math.Clamp(t.Vx * 0.5f + vx * 0.5f, -MaxSpeed, MaxSpeed);
                t.Vy = Math.Clamp(t.Vy * 0.5f + vy * 0.5f, -MaxSpeed, MaxSpeed);
                (t.X, t.Y, t.LastSeenMs, t.Matched) = (b.Cx, b.Cy, now, true);
                t.Hits++;
                if (!t.WasMatched) t.RunStartMs = now;
                _of[b] = t;
            }
            foreach (var b in dets)
            {
                if (_of.ContainsKey(b)) continue;
                var t = new Track { Id = _nextId++, Teal = teal, X = b.Cx, Y = b.Cy, LastSeenMs = now, RunStartMs = now, Hits = 1, Matched = true };
                _tracks.Add(t);
                _of[b] = t;
            }
        }

        // Where the detector holds a track it cannot see (ours under an enemy icon, merged with a teammate's): the
        // next frame's prediction starts there, and the track is kept alive.
        public void Pin(int id, float x, float y, double now)
        {
            if (Get(id) is not { } t || t.Matched) return;
            (t.X, t.Y, t.Vx, t.Vy, t.LastSeenMs) = (x, y, 0, 0, now);
        }
    }
}
