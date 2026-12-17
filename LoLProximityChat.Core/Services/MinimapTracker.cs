using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using System.Text.Json;

namespace LoLProximityChat.Core.Services
{
    public class MinimapTracker : IDisposable
    {
        // ── Win32 ──────────────────────────────────────────────────────────────
        [DllImport("user32.dll")] static extern IntPtr FindWindow(string? cls, string title);
        [DllImport("user32.dll")] static extern bool   GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool   PrintWindow(IntPtr h, IntPtr hdc, uint flags);
        [DllImport("user32.dll")] static extern bool   IsWindow(IntPtr h);
        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }

        // ── Config ─────────────────────────────────────────────────────────────
        private int _minimapX, _minimapY, _minimapSize;

        // ── ONNX ───────────────────────────────────────────────────────────────
        private InferenceSession?         _session;
        private Dictionary<int, string>   _labelMap   = new();
        private int                        _localClassIndex = -1;

        // ── State ──────────────────────────────────────────────────────────────
        // Pixel logic (detection, tracking) lives in MinimapDetector, Windows-free and tested on Linux (#39)
        private readonly MinimapDetector _detector = new();
        public  TrackingState State => _detector.State;
        // Diagnostics: what the last tick saw
        public  string Debug { get; private set; } = "no capture yet";
#if DEBUG
        // Debug builds: every captured frame and what the tracker made of it, for CaptureRecorder (#50)
        public  Action<Bitmap, (float x, float y)?>? FrameCaptured;
        public  (int X, int Y, int Size) Region => (_minimapX, _minimapY, _minimapSize);
        public  (float x, float y)? LastPixel => _detector.LastPixel;
        public  Dictionary<string, float> Scores => _detector.Scores;
#endif
        private DateTime _seenAt = DateTime.MinValue; // last time the icon was really found, not extrapolated
        // Adapted from LoLProxChat (server/src/volumes.ts, commit 3d6c76b): past 2 s without seeing the icon, send nothing
        // rather than a guess, so nobody hears this player where they no longer are (#54)
        public static readonly TimeSpan LostAfter = TimeSpan.FromSeconds(2);
        private int ExpectedIconDiam => MinimapDetector.IconDiamFor(_minimapSize);

        // ──────────────────────────────────────────────────────────────────────
        public MinimapTracker(int minimapX, int minimapY, int minimapSize)
        {
            _minimapX    = minimapX;
            _minimapY    = minimapY;
            _minimapSize = minimapSize;
        }

        public static readonly string DebugCapturePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RiftVoice", "minimap.png");

        // Capture area in screen pixels (set at game start from League's settings unless calibrated by hand)
        public void SetRegion(int minimapX, int minimapY, int minimapSize)
            => (_minimapX, _minimapY, _minimapSize) = (minimapX, minimapY, minimapSize);

        // League's window in screen pixels, or null when it is not running
        public static (int X, int Y, int W, int H)? FindLoLWindowRect()
        {
            var hwnd = FindLoLWindow();
            if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out RECT r)) return null;
            return (r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        }

        // ── Load model ─────────────────────────────────────────────────────────
        public void LoadModel(string onnxPath, string labelMapPath, string localChampionName, string localRawChampionName = "")
        {
            var json = File.ReadAllText(labelMapPath);
            var raw  = JsonSerializer.Deserialize<Dictionary<string, string>>(json)!;
            _labelMap = raw.ToDictionary(kv => int.Parse(kv.Key), kv => kv.Value);

            _localClassIndex = ChampionLabels.FindIndex(_labelMap, localChampionName, localRawChampionName);
            if (_localClassIndex < 0)
                Console.WriteLine($"[Tracker] Champion '{localChampionName}' absent des labels du modèle — classifieur désactivé");

            _session ??= new InferenceSession(onnxPath); // same model every game: only the champion index changes
            Console.WriteLine($"[Tracker] Model loaded — champion={localChampionName} classIdx={_localClassIndex}");
        }

        // ── Main entry point ───────────────────────────────────────────────────
        /// <summary>Returns the local player's position in LoL game units (0–15000),
        /// or null if not yet locked.</summary>
        public (float x, float y)? Tick()
        {
            using var bmp = CaptureMinimapBitmap();
            if (bmp == null) { Debug = $"capture failed · region {_minimapX},{_minimapY} size {_minimapSize}"; return SeenRecently(); }

            var (pixels, w, h) = LockBitmap(bmp);
            bool hasClassifier = _session != null && _localClassIndex >= 0;
            _detector.Process(pixels, w, h, Environment.TickCount64,
                hasClassifier ? icons => icons.Select(b => ScoreBlob(pixels, w, h, b)).ToArray() : null);
            if (_detector.Seen) _seenAt = DateTime.UtcNow;

            Debug = $"region {_minimapX},{_minimapY} size {_minimapSize} · {_detector.Debug}" +
                    (hasClassifier ? $" · champion class {_localClassIndex}" : " · champion unknown to the classifier");
            // dev build: what the tracker sees, to compare with the real minimap
            if (Models.AppConfig.DevBuild && State == TrackingState.Scanning && ++_devSaveTick % 20 == 0)
                try { Directory.CreateDirectory(Path.GetDirectoryName(DebugCapturePath)!); bmp.Save(DebugCapturePath, System.Drawing.Imaging.ImageFormat.Png); } catch (Exception) { }

#if DEBUG
            FrameCaptured?.Invoke(bmp, SeenRecently());
#endif
            return SeenRecently();
        }

        private (float x, float y)? SeenRecently() => DateTime.UtcNow - _seenAt <= LostAfter ? _detector.Position : null;
        private int _devSaveTick;

        // One icon's square centred on the icon, not the blob's box (LoLProxChat tracking-helpers.ts iconCropBox,
        // commit f78993a: the box takes in whatever the dilated ring merged with)
        private float ScoreBlob(byte[] pixels, int w, int h, MinimapDetector.Blob b)
        {
            if (_session == null) return 0f;

            int side  = Math.Min(Math.Max(4, ExpectedIconDiam), Math.Min(w, h));
            int cropX = Math.Clamp((int)MathF.Round(b.Cx - side / 2f), 0, w - side);
            int cropY = Math.Clamp((int)MathF.Round(b.Cy - side / 2f), 0, h - side);
            int cropW = side, cropH = side;

            var tensor = new DenseTensor<float>(new[] { 1, 3, 32, 32 });
            for (int ty = 0; ty < 32; ty++)
            {
                for (int tx = 0; tx < 32; tx++)
                {
                    int sx = cropX + (int)(tx / 31f * (cropW - 1));
                    int sy = cropY + (int)(ty / 31f * (cropH - 1));
                    int pi = (sy * w + sx) * 4;
                    tensor[0, 0, ty, tx] = pixels[pi]     / 255f; // R
                    tensor[0, 1, ty, tx] = pixels[pi + 1] / 255f; // G
                    tensor[0, 2, ty, tx] = pixels[pi + 2] / 255f; // B
                }
            }

            var inputs  = new List<NamedOnnxValue> { NamedOnnxValue.CreateFromTensor("input", tensor) };
            using var results = _session.Run(inputs);
            var logits  = results.First().AsEnumerable<float>().ToArray();

            float maxL  = logits.Max();
            float sumE  = logits.Sum(l => MathF.Exp(l - maxL));
            float localE = MathF.Exp(logits[_localClassIndex] - maxL);
            return localE / sumE;
        }

        // ── Screen capture ─────────────────────────────────────────────────────
        private IntPtr _hwnd; // cached: looking the process up on every tick is slow

        private Bitmap? CaptureMinimapBitmap()
        {
            if (!IsWindow(_hwnd)) _hwnd = FindLoLWindow();
            var hwnd = _hwnd;
            if (hwnd == IntPtr.Zero)
            {
                // Fallback: screen capture
                try
                {
                    var bmp = new Bitmap(_minimapSize, _minimapSize);
                    using var g = Graphics.FromImage(bmp);
                    g.CopyFromScreen(_minimapX, _minimapY, 0, 0,
                        new System.Drawing.Size(_minimapSize, _minimapSize));
                    return bmp;
                }
                catch { return null; }
            }

            GetWindowRect(hwnd, out RECT rect);
            int winW = rect.Right - rect.Left, winH = rect.Bottom - rect.Top;
            if (winW <= 0 || winH <= 0) return null;

            using var full = new Bitmap(winW, winH);
            using (var g = Graphics.FromImage(full))
            {
                var hdc = g.GetHdc();
                PrintWindow(hwnd, hdc, 2);
                g.ReleaseHdc(hdc);
            }

            int relX = Math.Max(0, Math.Min(_minimapX - rect.Left, winW - _minimapSize));
            int relY = Math.Max(0, Math.Min(_minimapY - rect.Top,  winH - _minimapSize));
            return full.Clone(new Rectangle(relX, relY, _minimapSize, _minimapSize),
                              full.PixelFormat);
        }

        private static IntPtr FindLoLWindow()
        {
            var procs = System.Diagnostics.Process.GetProcessesByName("League of Legends");
            if (procs.Length > 0 && procs[0].MainWindowHandle != IntPtr.Zero)
                return procs[0].MainWindowHandle;
            var h = FindWindow(null, "League of Legends (TM) Client");
            return h != IntPtr.Zero ? h : FindWindow(null, "League of Legends");
        }

        // ── Lock bitmap pixels ─────────────────────────────────────────────────
        private static (byte[] pixels, int w, int h) LockBitmap(Bitmap bmp)
        {
            int w   = bmp.Width, h = bmp.Height;
            var bd  = bmp.LockBits(new Rectangle(0, 0, w, h),
                          ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var px  = new byte[w * h * 4];
            Marshal.Copy(bd.Scan0, px, 0, px.Length);
            bmp.UnlockBits(bd);
            // ARGB → RGBA reorder
            for (int i = 0; i < px.Length; i += 4)
                (px[i], px[i+2]) = (px[i+2], px[i]);
            return (px, w, h);
        }

        public void Reset()
        {
            _detector.Reset();
            _seenAt = DateTime.MinValue;
        }

        public void Dispose() => _session?.Dispose();
    }
}
