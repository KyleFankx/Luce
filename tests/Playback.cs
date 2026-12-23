using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace Luce
{
    // Read-only stress run with a local JPEG or RAW fixture. No ratings, uploads or file changes.
    static class Test
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length != 1) return 2;
            bool large = File.Exists(args[0]) && (Rating.IsJpeg(args[0]) || Photo.IsRaw(args[0]));
            if (!large && !Directory.Exists(args[0])) return 2;
            var app = new Application();
            var window = new Viewer(Path.GetFullPath(@".build\playback-prefs")) { Left = -20000, Top = -20000, Width = 1280, Height = 800,
                ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
            int result = 1;
            window.Loaded += async delegate
            {
                try { await window.Playback(args[0], large); result = 0; }
                catch (Exception e) { Console.Error.WriteLine(e); }
                finally { window.Close(); }
            };
            app.Run(window);
            return result;
        }
    }

    partial class Viewer
    {
        public async Task Playback(string path, bool large)
        {
            // Single-file mode stresses full-size decoding, not SD-card throughput.
            bool raw = large && Photo.IsRaw(path);
            var files = large ? Enumerable.Repeat(Path.GetFullPath(path), raw ? 10 : 21).ToArray() :
                Directory.GetFiles(Path.GetFullPath(path)).Where(Rating.IsJpeg).OrderBy(f => f).ToArray();
            if (!large && files.Length < 60) throw new InvalidOperationException("Use at least 60 JPEGs.");
            bool jpeg = large && !raw;
            cache.Policy = jpeg ? new PreloadPolicy(4, 4, false, 2, 2) : new PreloadPolicy();
            showGraph = true;
            Console.WriteLine("Display ICC active: {0}, source setting: {1}", cache.Colors.Monitor != null, cache.Colors.Source);
            var samples = new List<double>();
            var released = new List<WeakReference>();
            int ready = 0;
            // Report RAW startup separately from input latency on fully developed frames.
            int warm = raw ? files.Length : jpeg ? 1 : 26;
            long peak = 0;
            int passes = raw ? 1 : jpeg ? 2 : 5;
            for (int pass = 0; pass < passes; pass++)
            {
                var startup = Stopwatch.StartNew();
                Reset(files.Select(file => new Photo(file)).ToList(), 0, false);
                while (!Current.Broken && !FrameReady && startup.ElapsedMilliseconds < 60000) await Task.Delay(10);
                long first = startup.ElapsedMilliseconds;
                while (cache.Ready < warm && !Current.Broken && startup.ElapsedMilliseconds < 60000) await Task.Delay(25);
                if (!jpeg && cache.RenderLimited) throw new InvalidOperationException("Insufficient memory for fixture window");
                if (cache.Ready < warm) throw new TimeoutException("Initial preload");
                if (Current.Original == null || Current.Broken) throw new InvalidOperationException("First frame missing");
                if (raw && photos.Any(p => p.Data == null || !p.Data.Sensor))
                    throw new InvalidOperationException("RAW fixture used fallback pixels");
                Console.WriteLine("{0} x {1}, first frame {2} ms, {3} ready in {4} ms",
                    Current.Original.PixelWidth, Current.Original.PixelHeight, first, warm, startup.ElapsedMilliseconds);
                int shown = 0;
                bool wrongFrame = false;
                var clock = Stopwatch.StartNew();
                var requested = new double[photos.Count];
                EventHandler rendered = delegate
                {
                    if (index == shown) return;
                    if (index != shown + 1 || picture.Source != Current.Original || Current.Original == null ||
                        Current.Original.PixelWidth != Current.Data.W || Current.Original.PixelHeight != Current.Data.H)
                        wrongFrame = true;
                    shown = index;
                    peak = Math.Max(peak, Environment.WorkingSet);
                    samples.Add(clock.Elapsed.TotalMilliseconds - requested[index]);
                };
                CompositionTarget.Rendering += rendered;
                try
                {
                    for (int n = 1; n < photos.Count; n++)
                    {
                        int delay = (int)(300L * n - clock.ElapsedMilliseconds);
                        if (delay > 0) await Task.Delay(delay);
                        if (Navigating || !FrameReady || index != n - 1)
                            throw new InvalidOperationException("Previous frame still busy at 300 ms, input would be discarded at " + n);
                        if (photos[n].Original != null) ready++;
                        requested[n] = clock.Elapsed.TotalMilliseconds;
                        Move(1);
                        if (cache.Ready > (jpeg ? 5 : 51)) throw new InvalidOperationException("Cache limit");
                    }
                    for (int n = 0; shown < photos.Count - 1 && n < 200; n++) await Task.Delay(50);
                    if (wrongFrame || shown != photos.Count - 1) throw new InvalidOperationException("Sequence or quality");
                }
                finally { CompositionTarget.Rendering -= rendered; }
                released.AddRange(photos.Where(p => p.Original != null).Select(p => new WeakReference(p.Original)));
                Reset(new List<Photo>(), -1, false);
                await Task.Delay(600);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                using (var process = Process.GetCurrentProcess())
                    Console.WriteLine("Pass {0} after reset: private {1} MiB, live old originals {2}/{3}, handles {4}",
                        pass + 1, process.PrivateMemorySize64 >> 20, released.Count(r => r.IsAlive), released.Count, process.HandleCount);
            }
            Console.WriteLine("Ordered {0}, within 300 ms {1}, sampled peak working set {2} MiB",
                samples.Count, samples.Count(t => t <= 300), peak >> 20);
            samples.Sort();
            Console.WriteLine("Ready {0}/{1}. Input to WPF rendering callback median {2:F2} ms, p95 {3:F2} ms",
                ready, samples.Count, samples[samples.Count / 2], samples[samples.Count * 95 / 100]);
            if (released.Any(r => r.IsAlive)) throw new InvalidOperationException("Original retained after reset");
            if (samples.Any(t => t > 300)) throw new TimeoutException("Ordered playback exceeded 300 ms per step");
        }
    }
}
