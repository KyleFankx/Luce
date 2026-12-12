using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace Luce
{
    // Read-only stress run with a local JPEG fixture. No ratings, uploads or file changes.
    static class Test
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length != 1 || !Directory.Exists(args[0])) return 2;
            var app = new Application();
            var window = new Viewer { Left = -20000, Top = -20000, Width = 1280, Height = 800,
                ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
            int result = 1;
            window.Loaded += async delegate
            {
                try { await window.Playback(args[0]); result = 0; }
                catch (Exception e) { Console.Error.WriteLine(e); }
                finally { window.Close(); }
            };
            app.Run(window);
            return result;
        }
    }

    partial class Viewer
    {
        public async Task Playback(string directoryPath)
        {
            var files = Directory.GetFiles(Path.GetFullPath(directoryPath)).Where(Rating.IsJpeg).OrderBy(f => f).ToArray();
            if (files.Length < 60) throw new InvalidOperationException("Use at least 60 JPEGs.");
            cache.Policy = new PreloadPolicy();
            showGraph = true;
            var samples = new List<double>();
            var released = new List<WeakReference>();
            int ready = 0;
            for (int pass = 0; pass < 5; pass++)
            {
                Reset(files.Select(path => new Photo(path)).ToList(), 0, false);
                for (int n = 0; n < 800 && photos.Take(26).Any(p => p.Preview == null); n++) await Task.Delay(25);
                if (photos.Take(26).Any(p => p.Preview == null)) throw new TimeoutException("Initial preload");
                for (int n = 1; n < photos.Count; n++)
                {
                    if (photos[n].Preview != null) ready++;
                    var watch = Stopwatch.StartNew();
                    Move(1);
                    samples.Add(watch.Elapsed.TotalMilliseconds);
                    if (photos.Count(p => p.Preview != null) > 51) throw new InvalidOperationException("Cache limit");
                    await Task.Delay(50);
                }
                released.AddRange(photos.Where(p => p.Preview != null).Select(p => new WeakReference(p.Preview)));
                Reset(new List<Photo>(), -1, false);
                await Task.Delay(600);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                using (var process = Process.GetCurrentProcess())
                    Console.WriteLine("Pass {0} after reset: private {1} MiB, live old previews {2}/{3}, handles {4}",
                        pass + 1, process.PrivateMemorySize64 >> 20, released.Count(r => r.IsAlive), released.Count, process.HandleCount);
            }
            samples.Sort();
            Console.WriteLine("Ready {0}/{1}. Dispatcher Move median {2:F2} ms, p95 {3:F2} ms",
                ready, samples.Count, samples[samples.Count / 2], samples[samples.Count * 95 / 100]);
            if (released.Any(r => r.IsAlive)) throw new InvalidOperationException("Preview retained after reset");
        }
    }
}
