using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;

namespace Luce
{
    static class Test
    {
        [STAThread]
        public static int Main()
        {
            AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges", false);
            AppContext.SetSwitch("Switch.System.Windows.DoNotUsePresentationDpiCapabilityTier2OrGreater", false);
            var app = new Application();
            string preferences = Path.GetFullPath(Path.Combine(".build", "prefs-" + Guid.NewGuid().ToString("N")));
            var viewer = new Viewer(preferences)
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -20000, Top = -20000, Width = 900, Height = 560
            };
            int result = 1;
            viewer.Loaded += async delegate
            {
                try
                {
                    await viewer.RunChecks();
                    Console.WriteLine("All regression checks passed.");
                    result = 0;
                }
                catch (Exception error)
                {
                    Console.Error.WriteLine(error);
                }
                finally { viewer.Close(); }
            };
            app.Run(viewer);
            if (Directory.Exists(preferences))
            {
                File.Delete(Path.Combine(preferences, "display.txt"));
                Directory.Delete(preferences);
            }
            return result;
        }
    }

    // Built only by tests/Run.ps1. Exercise the real dispatcher and controls without exposing test APIs.
    partial class Viewer
    {
        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        static async Task Until(Func<bool> ready, string operation)
        {
            for (int i = 0; i < 500; i++)
            {
                if (ready()) return;
                await Task.Delay(40);
            }
            throw new TimeoutException(operation);
        }

        public async Task RunChecks()
        {
            Require(lensCorrection && cache.Colors.LensCorrection && !autoUpdate, "First launch settings");
            foreach (var format in new[] { PixelFormats.Rgb24, PixelFormats.Bgr24, PixelFormats.Bgr32, PixelFormats.Bgra32 })
            {
                int stride = 3 * (format.BitsPerPixel / 8);
                var pixels = Enumerable.Range(0, stride * 3).Select(i => (byte)(i * 7)).ToArray();
                var source = BitmapSource.Create(3, 3, 96, 96, format, null, pixels, stride);
                var reference = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
                Require(Histogram.Measure(source).SequenceEqual(Histogram.Measure(reference)), "Histogram channel order");
            }
            var policy = new PreloadPolicy();
            Require(policy.Before == 25 && policy.After == 25 && policy.RenderBefore == 25 && policy.RenderAfter == 25,
                "Default preload and render windows");
            var custom = policy.WithCounts(true, 4, 31).WithCounts(false, 2, 41);
            Require(custom.Before == 2 && custom.After == 41 && custom.RenderBefore == 2 && custom.RenderAfter == 31,
                "Independent per-side bounds");
            for (int i = 0; i < 3; i++) policy.Observe(340);
            Require(policy.Before == 25 && policy.After == 25, "Manual preload must stay fixed");
            policy = new PreloadPolicy(automatic: true);
            for (int i = 0; i < 3; i++) policy.Observe(340);
            Require(policy.Before == 45 && policy.After == 30, "Slow storage preload window");
            policy = new PreloadPolicy(65, 6, true);
            for (int i = 0; i < 3; i++) policy.Observe(350);
            Require(policy.Before == 65 && policy.After == 30 && policy.AfterCount == 6, "Automatic mode changed manual counts");
            policy = new PreloadPolicy(-1, 999);
            Require(policy.Before == 0 && policy.After == PreloadPolicy.MaxCount, "Invalid preload counts");
            cache.Policy = new PreloadPolicy();

            string folder = Path.GetFullPath(Path.Combine(".build", "checks-" + Guid.NewGuid().ToString("N")));
            var files = new[] { 1, 2, 3, 4, 5, 6, 10 }.Select(i => Path.Combine(folder, i + ".jpg")).ToArray();
            Directory.CreateDirectory(folder);
            try
            {
                foreach (string file in files) File.Copy("windows/Assets/cover.jpg", file);
                showGraph = false;
                Open(files[4]);
                Move(-1);
                Open(folder);
                Move(-1);
                Move(1);
                await Until(() => opening == null && !Navigating && photos.Count == files.Length && photos.All(p => p.Original != null),
                    "Loading the most recent folder");
                Require(index == 0 && photos.Select(p => p.FileName).SequenceEqual(files),
                    "Input during replacement must not be replayed");
                Require(photos.All(p => p.Original.IsFrozen && p.Original.PixelWidth == p.Data.W &&
                    p.Original.PixelHeight == p.Data.H && p.Original != p.Thumb), "Reduced frame in preload window");
                var last = photos.Last().Original;
                Select(photos.Count - 1);
                Require(picture.Source == last && zoom == 0, "First unzoomed frame must be the cached original");
                Select(1);
                Require(picture.Source == Current.Original, "Reverse navigation demoted the original");
                long frameBytes = 4L * Current.Data.W * Current.Data.H;
                var rendered = photos.ToList();
                var empty = new List<Photo>();
                long budget = frameBytes * 3;
                Require(OriginalMemory.Trim(rendered, 1, empty, ref budget) && rendered.Count == 3 && budget == 0,
                    "Full-resolution memory limit");
                rendered = photos.ToList();
                budget = 0;
                Require(OriginalMemory.Trim(rendered, 4, empty, ref budget) && rendered.Count == 4 && budget < 0,
                    "Visible panes were evicted");
                var large = new List<Photo> { new Photo("large.jpg") { FileBytes = 80L << 20 } };
                budget = frameBytes * 4 + (40L << 20);
                Require(OriginalMemory.Trim(rendered, 4, large, ref budget) && large.Count == 0 && budget == (40L << 20),
                    "Evicted large file was scheduled again");
                Require(photos.All(p => p.Bins == null) && scanning == null && !graph.IsVisible &&
                    hdrPhotos.Count == 0 && reviewing == null && reviewed.Count == 0,
                    "Ordinary viewing should not initiate hidden work");
                showGraph = true;
                UpdateGraph();
                await Until(() => Current.Bins != null && graph.IsVisible, "Enable graph on a cached image");
                Require(FocusManager.GetFocusedElement(this) == root, "Missing initial keyboard focus target");
                Require(PhotoData.MetadataText(new[] { "NIKKOR", "Z 24-120mm", " " }) == "NIKKOR Z 24-120mm",
                    "EXIF lens array");
                Move(-1);
                await Until(() => !Navigating && graph.IsVisible, "Graph after navigation");
                CheckPhotoDrag();
                await CheckSingleZoom();
                await CheckRatings(folder);
                await CheckEncoding();
                await CheckInfoDock();
                await CheckSettings();
                await CheckFullscreen();
                await CheckStacks(files);
                await CheckComparison();
                var old = photos;
                Reset(new List<Photo>(), -1, false);
                await Until(() => scanning == null, "Cancelling histogram scans");
                Require(old.All(p => p.Thumb == null && p.Original == null && p.Bins == null),
                    "Old collection retained image buffers");
                Require(picture.Item == null && picture.Fading == null && board.Children.Count == 0, "Detached views");
                await CheckFullWindow(files[0]);
                await CheckMemorySource(files[0]);
                await CheckLibraryTransitions(files);
                await CheckWarmReversal(files);
                await CheckSlideLoading(files[0]);
                await CheckMergeDuringNavigation(files);
                await CheckFailedFrame(files[0]);
                await CheckSeparateWindows(files);
                await CheckColdNavigation(files);
                await CheckLoadingBar(files[0]);
                await CheckFolders(folder);
                await CheckFilmstrip();
                CheckUpdates();
                await CheckPairs(folder);
                CheckBusyClose();
            }
            finally
            {
                foreach (string file in files) File.Delete(file);
                Directory.Delete(folder);
            }
        }

        async Task CheckPairs(string folder)
        {
            string jpg = Path.Combine(folder, "Pair.JPG");
            string raw = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "raw")).FullName, "pair.nef");
            string sidecar = Rating.Sidecar(raw);
            var sample = Environment.GetEnvironmentVariable("LUCE_TEST_NEF");
            File.Copy("windows/Assets/cover.jpg", jpg);
            if (sample == null) File.WriteAllBytes(raw, new byte[] { 1, 2, 3 });
            else File.Copy(sample, raw);
            try
            {
                var a = new Photo(jpg);
                var b = new Photo(raw);
                var other = new Photo(Path.Combine(folder, "elsewhere", "pair.nef"));
                Require(PhotoPairs.Group(new List<Photo> { a, other }).Count == 2, "Cross-folder match");
                var local = new Photo(Path.ChangeExtension(jpg, ".nef"));
                Require(PhotoPairs.Group(new List<Photo> { a, local, other }, true).Count == 2 &&
                    a.Partner == local && other.Partner == null, "Local pair must win");
                Require(PhotoPairs.Group(new List<Photo> { a, local, new Photo(Path.ChangeExtension(local.FileName, ".arw")) }).Count == 3,
                    "Ambiguous RAWs merged");
                Require(PhotoPairs.Group(new List<Photo> { a, b, other }, true).Count == 3, "Ambiguous cross-folder pair");
                Require(PhotoPairs.Group(new List<Photo> { a, b }, true).Count == 1 && a.Partner == b, "Pair missing");
                int errors = 0;
                var writer = new RatingQueue((p, e) => errors++);
                Require(await writer.ApplySuggestionAsync(a, 1, a.Revision, () => true) &&
                    PhotoData.ReadStars(jpg) == 1 && Rating.ReadSidecar(raw, -2) == 1, "Paired suggestion");
                writer.Set(a, 2);
                writer.Set(b, 4);
                await writer.DrainAsync();
                Require(errors == 0 && PhotoData.ReadStars(jpg) == 4 && Rating.ReadSidecar(raw, -2) == 4, "Paired write");
                var original = File.ReadAllBytes(sidecar);
                File.SetAttributes(jpg, FileAttributes.ReadOnly);
                try
                {
                    writer.Set(a, 5);
                    await writer.DrainAsync();
                    Require(errors == 1 && a.Stars == 4 && b.Stars == 4 && File.ReadAllBytes(sidecar).SequenceEqual(original),
                        "Failed JPG write changed XMP");
                }
                finally { File.SetAttributes(jpg, FileAttributes.Normal); }
                writer.Set(b, 0);
                await writer.DrainAsync();
                Require(PhotoData.ReadStars(jpg) == 0 && Rating.ReadSidecar(raw, -2) == 0, "Pair clearing");
                mergePairs = acrossFolders = true;
                SavePreferences();
                mergePairs = acrossFolders = false;
                ReadPreferences();
                Require(mergePairs && acrossFolders, "Pair setting not saved");
                Open(jpg, Path.Combine(folder, "1.jpg"));
                await Until(() => opening == null && photos.Count == 2, "Pair start");
                AddPaths(new[] { raw });
                await Until(() => opening == null && photos.Count == 2 && photos[1].Original != null, "Pair append");
                Select(1);
                await Until(() => Current.FileName == jpg && Current.LoadFinished, "Prefer JPEG");
                Require(Current.Partner != null && Current.Partner.Original == null && Current.Partner.Data == null,
                    "RAW decoded before requested");
                Rate(3);
                await ratings.DrainAsync();
                ToggleStacks();
                await Until(() => grouping == null, "Pair groups");
                Require(fields.Children.OfType<Grid>().Any(row => ((RatingStack)row.Tag).Paths.Contains(raw)),
                    "Missing RAW in stack panel");
                ToggleStacks();
                Require(PhotoData.ReadStars(jpg) == 3 && Rating.ReadSidecar(raw, -2) == 3, "Viewer rating");
                foreach (var format in new[] { RatingStack.Format.Both, RatingStack.Format.Raw, RatingStack.Format.Jpeg })
                {
                    dragFormat = format;
                    var entry = new RatingStack.Entry(Current, format);
                    var stack = RatingStack.Collect(new[] { entry }, System.Threading.CancellationToken.None)[3];
                    var expected = format == RatingStack.Format.Both ? new[] { jpg, raw, sidecar } :
                        format == RatingStack.Format.Raw ? new[] { raw, sidecar } : new[] { jpg };
                    Require(stack.Count == 1 && stack.Items.Single() == Current.Jpeg && stack.Paths.SequenceEqual(expected), "Wrong stack export");
                    Require(PhotoDragPaths(Current, false).SequenceEqual(expected.Where(f => f != sidecar)), "Drag format");
                }
                var held = picture.Source;
                SwapPair();
                Require(Current.FileName == jpg && picture.Source == held && pendingPair != null, "Pair black frame");
                SwapPair();
                Require(!Navigating && Current.FileName == jpg, "Cancel pair");
                SwapPair();
                await Until(() => Current.FileName == raw && Current.LoadFinished, "Switch to RAW");
                if (sample != null)
                    Require(Current.Data.Sensor && Current.Stars == 3 && picture.Source == Current.Original, "Real NEF");
                SwapPair();
                await Until(() => Current.FileName == jpg && Current.Original != null, "Back to JPG");
                TogglePane(0);
                SwapPair();
                await Until(() => Current.FileName == raw && Current.LoadFinished, "Pair compare");
                Require(Comparing && panes.Count == 2, "Pair lost comparison");
                AddPaths(new[] { Path.Combine(folder, "10.jpg") });
                await Until(() => opening == null, "Append during RAW comparison");
                Require(Comparing && Current.FileName == raw && panes.Count == 2, "Append reset comparison");
                Select(0);
                await Until(() => !Navigating && Current == photos[0], "Leave RAW");
                Require(photos.Any(p => p.FileName == jpg), "RAW left in preload window");
                Select(photos.FindIndex(p => p.FileName == jpg));
                await Until(() => Current.FileName == jpg && Current.Original != null, "Restore JPEG");
                Require(!await ratings.ClearAsync(Current, 2) && PhotoData.ReadStars(jpg) == 3, "Wrong group cleared");
                Require(await ratings.ClearAsync(Current, 3) && PhotoData.ReadStars(jpg) == 0 &&
                    Rating.ReadSidecar(raw, -1) == 0 && Current.Stars == 0 && Current.Partner.Stars == 0, "Clear pair");
                TogglePairs();
                await Until(() => photos.Count == 4 && photos.All(p => p.LoadFinished), "Split");
                Require(Current.FileName == jpg && photos.All(p => p.Partner == null), "Split lost selection");
                Console.WriteLine("Pairing, append, ratings, rollback, drag, split and switching passed. Real NEF: " + (sample != null));
            }
            finally
            {
                Reset(new List<Photo>(), -1, false);
                File.Delete(jpg);
                File.Delete(raw);
                File.Delete(sidecar);
                Directory.Delete(Path.GetDirectoryName(raw));
            }
        }

        async Task CheckFullWindow(string fixture)
        {
            // Reuse a local test file with independent photo objects to exercise the entire window.
            var batch = Enumerable.Range(0, 51).Select(i => new Photo(fixture)).ToList();
            cache.Policy = new PreloadPolicy();
            Reset(batch, 25, false);
            await Until(() => cache.Ready == 51, "Full 25 + 1 + 25 original window");
            Require(batch.All(p => p.Original != null && p.Original.PixelWidth == p.Data.W &&
                p.Original.PixelHeight == p.Data.H && p.Original.IsFrozen && p.Bins != null),
                "Far end of the preload window is not at native resolution");
            long before = PhotoStream.Total;
            for (int i = 0; i < 25; i++)
            {
                await Until(() => FrameReady, "Paint before next input");
                var next = batch[26 + i].Original;
                Move(1);
                await Until(() => !Navigating, "Ordered cache hit");
                Require(picture.Source == next && zoom == 0, "First visible frame used a proxy");
            }
            Require(before == PhotoStream.Total, "Navigation reread a ready original");
            Require(batch.Take(25).All(p => p.Original == null) && cache.Ready == 26, "Stale originals outside window");
            Reset(new List<Photo>(), -1, false);
            Require(batch.All(p => p.Original == null), "Window not released");
            Console.WriteLine("51 full-size originals ready, 25 first-frame cache hits and no rereads passed.");
        }

        async Task CheckMemorySource(string fixture)
        {
            // Exercise read-only behavior with an in-memory JPEG, without Shell or a device.
            var bytes = File.ReadAllBytes(fixture);
            var local = new Photo(fixture);
            int calls = 0;
            var remote = new Photo(@"Camera\DCIM\frame.jpg", null, "test:original", delegate { calls++; return bytes; });
            Reset(new List<Photo> { remote, local }, 0, false);
            await Until(() => cache.Ready == 2, "Memory and local playback");
            Require(stars.All(b => !b.IsEnabled) && !deleteButton.IsEnabled && !favorite.IsEnabled &&
                picture.Source == remote.Original && remote.Bins.SequenceEqual(local.Bins), "Read-only camera UI");
            if (remote.Data.SourcePixels)
            {
                var expected = remote.Bins;
                remote.Bins = null;
                UpdateGraph();
                await Until(() => remote.Bins != null, "Re-enable graph");
                Require(calls == 1 && remote.Bins.SequenceEqual(expected), "Graph reread a source-space frame");
            }
            Require(PhotoDragPaths(remote, false) == null && PhotoDragPaths(remote, true) == null,
                "A USB camera path must not be exposed as a local file");
            Rate(4);
            ratings.Set(remote, 2);
            bool applied = await ratings.ApplySuggestionAsync(remote, 3, remote.Revision, () => true);
            Require(!applied && remote.Revision == 0 && !ratings.IsSaving, "Camera rating reached the writer");
            await Step(1);
            Require(stars.All(b => b.IsEnabled) && deleteButton.IsEnabled && picture.Source == local.Original,
                "Local controls stayed locked after device navigation");
            Reset(new List<Photo>(), -1, false);
            Console.WriteLine("In-memory JPEG, read-only selection and local controls passed.");
        }

        async Task CheckLibraryTransitions(string[] files)
        {
            // Keep every file in the preload window while rotating the smaller bitmap window.
            cache.Policy = new PreloadPolicy(7, 7, false, 1, 1);
            var list = files.Select(f => new Photo(f)).ToList();
            Reset(list, 0, false);
            await Until(() => cache.LoadedCount == list.Count && cache.Ready == 2, "Fill encoded window");
            long before = PhotoStream.Total;
            foreach (int n in new[] { 1, 2, 3, 4, 5, 6, 5, 4, 3, 2, 1, 0 })
            {
                Select(n);
                int expected = n == 0 || n == list.Count - 1 ? 2 : 3;
                await Until(() => !Navigating && cache.LoadedCount == list.Count && cache.Ready == expected,
                    "Rotate bitmap window");
                Require(picture.Source == list[n].Original && picture.Source != null, "Wrong promoted frame");
            }
            long extra = PhotoStream.Total - before;

            // Simulate a replacement folder scan while the old picture is still visible.
            using (opening = new System.Threading.CancellationTokenSource())
            {
                Move(1);
                Rate(Current.Stars == 5 ? 4 : 5);
                await ratings.DrainAsync();
                CancelOpen();
            }
            opening = null;
            Reset(new List<Photo>(), -1, false);
            Console.WriteLine("Window rotation: {0} additional bytes, prior rating edits: {1}, graph retained: {2}",
                extra, list[0].Revision, graph.Tag != null);
            Require(list[0].Revision == 0, "Rating was written to a previous library during replacement");
            Require(extra == 0, "Demoted originals reread files within the preload window");
            Require(graph.Tag == null && chart.Tag == null && filename.ToolTip == null &&
                folderAddress.ToolTip == null, "Closed library retained metadata");
        }

        async Task Step(int amount)
        {
            await Until(() => !Navigating && FrameReady, "Ready for input");
            int expected = Neighbor(amount);
            Move(amount);
            await Until(() => !Navigating && index == expected && FrameReady, "Paint requested photo " + expected);
        }

        async Task CheckWarmReversal(string[] files)
        {
            cache.Policy = new PreloadPolicy();
            Reset(files.Take(3).Select(f => new Photo(f)).ToList(), 0, false);
            await Until(() => cache.Ready == 3 && FrameReady && paintedAt.HasValue, "Warm frames");
            // No dispatcher render between these inputs. The second frame must still be shown.
            Move(1);
            Move(1);
            Move(-1);
            Move(1);
            Require(index == 1 && picture.Source == Current.Original && !Navigating, "Reversal bypassed the paint wait");
            await Task.Delay(350);
            Move(1, Key.Right, false, unchecked(paintedAt.Value - 40));
            Require(index == 1 && !Navigating, "Ignored inputs ran after paint");
            await Step(1);
            await Step(-1);
            Console.WriteLine("Warm reversal before rendering passed.");
        }

        async Task CheckSlideLoading(string file)
        {
            var interval = slide.Interval;
            var bytes = File.ReadAllBytes(file);
            using (var gate = new System.Threading.ManualResetEventSlim(false))
            {
                var slow = new Photo(@"camera\slide.jpg", null, "slide", delegate { gate.Wait(15000); return bytes; });
                try
                {
                    slide.Interval = TimeSpan.FromMilliseconds(100);
                    Reset(new List<Photo> { slow, new Photo(file) }, 0, false);
                    await Until(() => photos[1].Original != null, "Load second slide");
                    SlideShow();
                    await Task.Delay(280);
                    Require(Current == slow && slide.IsEnabled && slow.Original == null, "Slideshow skipped a slow first photo");
                    gate.Set();
                    await Until(() => index == 1 && !slide.IsEnabled, "Resume slideshow after first render");
                    gate.Reset();
                    Reset(new List<Photo> { new Photo(file), slow }, 0, false);
                    await Until(() => FrameReady, "Load first slide");
                    SlideShow();
                    await Until(() => Pending == slow, "Wait for delayed slide");
                    SlideShow();
                    Require(!slide.IsEnabled && !Navigating, "Pause kept a pending slide");
                    SlideShow();
                    await Until(() => Pending == slow, "Resume delayed slide");
                    var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(this), 0, Key.Escape)
                    {
                        RoutedEvent = Keyboard.PreviewKeyDownEvent
                    };
                    RaiseEvent(escape);
                    Require(escape.Handled && !slide.IsEnabled && !Navigating, "Escape kept a pending slide");
                    gate.Set();
                    await Until(() => slow.Original != null, "Finish paused preload");
                    Require(index == 0 && picture.Source == Current.Original, "Slide advanced after pause");
                }
                finally
                {
                    gate.Set();
                    Stop();
                    slide.Interval = interval;
                }
            }
            Console.WriteLine("Slow first slide, automatic resume and pause during loading passed.");
        }

        async Task CheckMergeDuringNavigation(string[] files)
        {
            var list = files.Select(f => new Photo(f)).ToList();
            cache.Policy = new PreloadPolicy();
            Reset(new List<Photo> { list[0], list[4], list[6] }, 0, false);
            await Until(() => cache.Ready == 3, "Preload before merge");
            await Until(() => FrameReady, "Paint selection before merging");
            Move(1);
            Move(1);
            MergeLibrary(list);
            await Until(() => FrameReady, "Paint during merge");
            Require(Current == list[4] && !Navigating, "A second move survived a merge");
            TogglePane(1);
            Select(3, true);
            await Step(-1);
            Move(-1);
            var earlier = new Photo(files[0]);
            MergeLibrary(new[] { earlier }.Concat(list).ToList());
            await Until(() => !Navigating, "Reverse in a comparison after merge");
            Require(Current == list[0] && Comparing && panes.Any(p => photos[p.Index] == list[1]),
                "Reverse merge lost the comparison or counted a pinned image");
            Reset(new List<Photo>(), -1, false);
            Console.WriteLine("Forward and reverse steps during library merges passed.");
        }

        async Task CheckFailedFrame(string file)
        {
            int transfers = 0;
            var broken = new Photo(@"camera\interrupted.jpg", null, "interrupted", delegate
            {
                System.Threading.Interlocked.Increment(ref transfers);
                throw new EndOfStreamException();
            });
            var list = new List<Photo> { new Photo(file), broken, new Photo(file) };
            cache.Policy = new PreloadPolicy(1, 1, false, 0, 0);
            Reset(list, 0, false);
            await Until(() => FrameReady, "Before failed transfer");
            Move(1);
            await Until(() => !Navigating && FrameReady && Current == broken && broken.Broken, "Interrupted read");
            Require(!loadTrack.IsVisible && picture.Source == null && loading.Text.Length > 0, "Failed frame held old pixels");
            Move(1);
            await Until(() => !Navigating && Current == list[2] && picture.Source != null, "Recover after failed transfer");
            Require(picture.Source == Current.Original && loading.Text.Length == 0, "Failed transfer blocked next frame");
            Require(transfers == 1, "Failed camera read was retried by a decoder");
            Require(cache.FailedCount == 1 && PreloadText.Contains("解码失败"), "Failed read was shown as pending");
            Reset(new List<Photo>(), -1, false);
            Console.WriteLine("Interrupted camera read and recovery passed.");
        }

        async Task CheckSeparateWindows(string[] files)
        {
            cache.Policy = new PreloadPolicy(3, 3, false, 1, 2);
            var list = files.Select(f => new Photo(f)).ToList();
            Reset(list, 3, false);
            await Until(() => cache.LoadedCount == 7 && cache.Ready == 4, "Separate read and render windows");
            Require(list.Where(p => p.Original != null).SequenceEqual(list.Skip(2).Take(4)),
                "Asymmetric render window");
            long read = PhotoStream.Total;
            ApplyPreload(new PreloadPolicy(3, 3));
            await Until(() => cache.Ready == 7, "Decode from encoded data");
            Require(PhotoStream.Total == read && cache.LoadedCount == 7, "Promoting preloaded files reread storage");
            ApplyPreload(new PreloadPolicy(3, 3, false, 1, 1));
            await Step(-1);
            await Step(1);
            await Step(1);
            await Step(-1);
            await Until(() => !Navigating && cache.LoadedCount == 7 && cache.Ready == 3, "Rapid forward and reverse cache turnover");
            Require(Current == list[3] && list.Skip(2).Take(3).All(p => p.Original != null) &&
                picture.Source == Current.Original, "A late decode replaced the active image");
            ApplyPreload(new PreloadPolicy(3, 3, true, 0, 0));
            Require(cache.Ready == 1 && Current.Original == picture.Source, "Zero pre-render lost the active frame");
            await Until(() => cache.LoadedCount == 7, "Read without speculative rendering");
            TogglePane(0);
            await Until(() => cache.Ready == 2 && panes.All(p => p.PhotoView.Source == list[p.Index].Original),
                "Pin comparison outside render window");
            TogglePane(0);
            Require(cache.Ready == 1 && !Comparing, "Unpin comparison after removing a pane");
            cache.Policy = new PreloadPolicy();
            ReadPreferences();
            Require(cache.Policy.Automatic && cache.Policy.RenderBefore == 0 && cache.Policy.RenderAfter == 0 &&
                cache.Policy.BeforeCount == 3 && cache.Policy.AfterCount == 3, "Saved render counts");
            for (int i = 0; i < 3; i++) cache.Policy.Observe(360);
            Require(cache.Before == 45 && cache.After == 30 && cache.Policy.RenderAfter == 0 &&
                cache.Policy.RenderBefore == 0, "Slow storage expanded the render window");
            Reset(new List<Photo>(), -1, false);
            Require(cache.LoadedCount == 0 && cache.Ready == 0, "Read-ahead cache retained after reset");
            File.WriteAllLines(Path.Combine(directory, "display.txt"), new[] { "0", "1", "0", "7", "11", "0", "0" });
            lensCorrection = false;
            ReadPreferences();
            Require(lensCorrection && !autoUpdate, "Upgrade without a lens preference must enable correction only");
            Require(cache.Policy.RenderBefore == 7 && cache.Policy.RenderAfter == 11, "Upgrade from previous preferences");
            File.WriteAllLines(Path.Combine(directory, "display.txt"),
                new[] { "0", "1", "0", "25", "25", "0", "0", "21", "23", "4", "210" });
            lensCorrection = false;
            ReadPreferences();
            Require(lensCorrection && cache.MemoryGiB == 4 && preferredPitch == 210 && cache.Policy.RenderAfter == 23,
                "Upgrade from 1.8.0 overwrote settings");
            cache.MemoryGiB = preferredPitch = 0;
            ApplyPreload(new PreloadPolicy());
            Console.WriteLine("Independent preload, cached promotion, zero render radius, comparison and saved settings passed.");
        }

        async Task CheckColdNavigation(string[] files)
        {
            // No speculative work. All key presses run before the dispatcher can publish a decode.
            cache.Policy = new PreloadPolicy(0, 0);
            var list = files.Select(f => new Photo(f)).ToList();
            Reset(list, 0, false);
            await Until(() => FrameReady, "Cold start");
            var first = picture.Source;
            string name = filename.Text;
            Select(2);
            Require(Pending == list[2] && PhotoDragPaths(Current, false).Single() == files[0] &&
                PhotoDragPaths(Pending, true).Single() == files[2] && PhotoDragPaths(Pending, false) == null,
                "A pending thumbnail must not redirect a main-image drag");
            StopNavigation();
            Move(1);
            Move(1);
            Require(Pending == list[1] && picture.Source == first && Current == list[0] && filename.Text == name,
                "A cold move cleared the old frame or advanced its metadata");
            Rate(5);
            Require(list.All(p => p.Revision == 0), "Rating recorded between frames");
            Move(-1);
            Require(Pending == list[1], "Reverse input redirected a slow step");
            StopNavigation();
            Require(Pending == null && Current == list[0] && picture.Source == first, "Cancelled move lost the frame");
            Move(1, Key.Right);
            ReleaseStep(Key.Right);
            Move(1);
            Move(-1);
            await Until(() => Current == list[1] && Pending == null && FrameReady, "Cold tap");
            await Task.Delay(300);
            Require(index == 1 && !Navigating, "Slow tap replayed extra arrows");
            Require(picture.Source == Current.Original && Current.Original != null && cache.Ready == 1 &&
                list[0].Original == null && graph.Tag == Current, "A stale result replaced the target");
            Move(-1, Key.Left);
            Move(-1, Key.Left, true);
            Require(Pending == list[0], "Left hold did not wait for a cold frame");
            RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(this),
                Environment.TickCount, Key.Left) { RoutedEvent = Keyboard.PreviewKeyUpEvent });
            await Task.Delay(350);
            Require(index == 1 && !Navigating && picture.Source == list[1].Original, "Key-up replayed a left step");
            var seen = new List<int>();
            EventHandler capture = delegate
            {
                if (picture.Source == Current.Original && Current.Original != null &&
                    (seen.Count == 0 || seen.Last() != index)) seen.Add(index);
            };
            CompositionTarget.Rendering += capture;
            try
            {
                for (int i = 0; i < 5; i++) await Step(1);
                await Until(() => !Navigating && seen.LastOrDefault() == 6, "Render accepted steps");
                Require(seen.Where(n => n != 1).SequenceEqual(new[] { 2, 3, 4, 5, 6 }), "Skipped an uncached photo");
                for (int i = 0; i < 5; i++) await Step(-1);
                await Until(() => !Navigating && seen.LastOrDefault() == 1, "Render reverse steps");
                Require(seen.Skip(seen.IndexOf(6)).SequenceEqual(new[] { 6, 5, 4, 3, 2, 1 }), "Reverse order");
            }
            finally { CompositionTarget.Rendering -= capture; }
            Move(1);
            Move(1);
            StopNavigation();
            await Task.Delay(275);
            Require(!Navigating && Current == list[1], "Stopped navigation resumed");
            TogglePane(2);
            await Until(() => FrameReady && list[2].Original != null, "Cold comparison");
            var old = ActivePane.PhotoView.Source;
            Move(1);
            Require(pendingIndex == 3 && ActivePane.PhotoView.Source == old, "Comparison blinked");
            await Until(() => Current == list[3], "Cold comparison move");
            Require(ActivePane.PhotoView.Source == Current.Original && list[2].Original != null, "Wrong comparison frame");
            Select(index);
            ToggleHdr();
            await Step(1);
            await Until(() => Current == list[4] && scanning == null, "HDR transition");
            Require(hdrPhotos.ContainsKey(Current) && picture.Source == Current.Original, "SDR JPEG changed after HDR probe");
            ToggleHdr();
            Move(1);
            Reset(new List<Photo>(), -1, false);
            Require(Pending == null && picture.Source == null, "Cold selection survived reset");
            cache.Policy = new PreloadPolicy();
            Console.WriteLine("Cold frame hold, rating lock, reversal, comparison, HDR and reset passed.");
        }

        async Task CheckLoadingBar(string file)
        {
            // Deterministic slow reads without touching a real device.
            byte[] bytes = File.ReadAllBytes(file);
            using (var gate = new System.Threading.ManualResetEventSlim(false))
            {
                var first = new Photo(file);
                var slow = new Photo(@"camera\delayed.jpg", null, "slow", delegate
                {
                    gate.Wait(15000);
                    return bytes;
                });
                var batch = new List<Photo> { first, slow };
                try
                {
                    cache.Policy = new PreloadPolicy(1, 1);
                    Reset(batch, 0, false);
                    await Until(() => first.Original != null, "Load first frame");
                    await Task.Delay(550);
                    Require(!loadTrack.IsVisible && !loadDelay.IsEnabled, "Preloading showed a progress bar");
                    Move(1, Key.Right);
                    await Until(() => Pending == slow, "Wait for uncached neighbor");
                    Require(!loadTrack.IsVisible && picture.Source == first.Original, "Fast-path flash");
                    await Until(() => loadTrack.IsVisible, "Slow step should show progress");
                    Require(!loadTrack.IsHitTestVisible && picture.Source == first.Original, "Overlay intercepted input");
                    for (int i = 0; i < 15; i++) Move(1, Key.Right, true);
                    ReleaseStep(Key.Left);
                    Require(Pending == slow, "Unrelated key-up cancelled the move");
                    ReleaseStep(Key.Right);
                    Require(!loadTrack.IsVisible && !loadDelay.IsEnabled && !Navigating, "Held step survived release");
                    Select(1);
                    var added = new Photo(file);
                    MergeLibrary(new List<Photo> { first, added, slow });
                    Require(Pending == slow && pendingIndex == 2, "Merge redirected a direct selection");
                    await Task.Delay(550);
                    Require(!loadTrack.IsVisible && !loadDelay.IsEnabled, "Direct selection showed progress");
                    Select(1);
                    await Until(() => FrameReady && Current == added, "Select inserted photo");
                    Move(1);
                    await Until(() => loadTrack.IsVisible, "Second wait");
                    var inserted = new Photo(file);
                    MergeLibrary(new List<Photo> { first, added, inserted, slow });
                    await Until(() => FrameReady && Current == inserted && !Navigating, "Resolve pending step after insertion");
                    Require(!loadTrack.IsVisible && !loadDelay.IsEnabled, "Stale wait after merge");
                    Move(1);
                    await Until(() => loadTrack.IsVisible, "Wait for delayed frame after merge");
                    gate.Set();
                    await Until(() => FrameReady && Current == slow && !Navigating, "Release delayed frame");
                    Require(!loadTrack.IsVisible && !loadShift.HasAnimatedProperties && picture.Source == slow.Original,
                        "Progress persisted after swap");
                    Move(-1);
                    await Until(() => Current == inserted, "Warm step");
                    Require(!loadTrack.IsVisible && !loadDelay.IsEnabled, "Warm navigation showed progress");
                }
                finally { gate.Set(); }
            }
            cache.Policy = new PreloadPolicy();
            Reset(new List<Photo>(), -1, false);
            Console.WriteLine("No import / preload / direct-selection bar. Slow arrows, reversal, cleanup passed.");
        }

        void CheckBusyClose()
        {
            var window = new Viewer(directory)
            {
                ShowInTaskbar = false, ShowActivated = false, Width = 600, Height = 400,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000
            };
            int closed = 0;
            window.Closed += delegate { closed++; };
            window.Show();
            try
            {
                window.busy = true;
                window.Close();
                window.Close();
                Require(closed == 0 && window.closeRequested && window.message.IsVisible, "Close lost during batch write");
                window.busy = false;
                Require(window.ResumeClose() && closed == 1 && !window.closeRequested, "Deferred close did not run once");
            }
            finally
            {
                window.busy = false;
                if (closed == 0) window.Close();
            }
            Console.WriteLine("Busy close waits for writes and resumes once.");
        }

        void CheckUpdates()
        {
            var version = new Version(1, 6, 0, 0);
            Require(Release.NewerTag("v1.10.0", version) == "v1.10.0" &&
                Release.NewerTag("v1.6.0", version) == null && Release.NewerTag("v1.5.1", version) == null,
                "Stable update selection");
            try { Release.NewerTag("v2.0.0-rc.1", version); throw new Exception("Accepted prerelease"); }
            catch (InvalidDataException) { }
            StartUpdateCheck();
            Require(updateCheck == null, "Disabled updates started a request");
            autoUpdate = true;
            Require(SavePreferences(), "Saving the update preference");
            autoUpdate = false;
            ReadPreferences();
            Require(autoUpdate, "Restoring the update preference");
            using (var request = updateCheck = new System.Threading.CancellationTokenSource())
            {
                SetUpdateStatus("New version", "v2.0.0");
                Require(updateDot.IsVisible && newerTag == "v2.0.0", "Missing update indicator");
                ToggleUpdates();
                Require(request.IsCancellationRequested && newerTag == null && !updateDot.IsVisible, "Pending update survived opt-out");
            }
            ReadPreferences();
            Require(!autoUpdate, "Opt-out did not persist");
            Console.WriteLine("Stable tags, update dot, opt-in and cancellation passed.");
        }

        async Task ScrollFilmstrip(params int[] deltas)
        {
            // Deliver the whole burst before WPF can commit a layout pass.
            foreach (int delta in deltas)
            {
                var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
                    { RoutedEvent = Mouse.PreviewMouseWheelEvent };
                track.RaiseEvent(wheel);
                Require(wheel.Handled, "Filmstrip wheel escaped to the viewer");
            }
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }

        async Task CheckFilmstrip()
        {
            Reset(Enumerable.Range(0, 80).Select(i => new Photo(i + ".jpg") { Broken = true }).ToList(), 0, false);
            double originalWidth = Width;
            foreach (int width in new[] { 480, 570, 675, 765, 805, 865, 900, 950, 1030, 1420 })
            {
                Width = width;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                UpdateCapture(new PhotoData { Date = "2026:12:18 13:14:15", Exposure = "50 mm   ƒ/2   1/2000 s   ISO 100" });
                meter.Text = "读取  12345.6 MB/s     内存  12345 MB";
                root.UpdateLayout();
                Require(capture.Text.Contains("13:14:15") && capture.Text.Contains("50 mm") &&
                    ((string)capture.ToolTip).EndsWith("2026-12-18 13:14:15") &&
                    captureStatus.TranslatePoint(new Point(), footer).X >= footer.ActualWidth / 2 + 60 &&
                    zoomTools.ActualWidth <= captureStatus.ActualWidth, "Overlapping right status at " + width);
                double left = tools.TranslatePoint(new Point(tools.ActualWidth, 0), header).X;
                double right = viewTools.TranslatePoint(new Point(), header).X;
                Require(left < right && (!filename.IsVisible || left < (header.ActualWidth - filename.MaxWidth) / 2),
                    "Overlapping toolbar at width " + width);
            }
            Width = originalWidth;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            await Until(() => film.ScrollableWidth > 1000 && !resize.IsEnabled, "Filmstrip layout");
            double normal = track.Height;
            SetStripSize(210);
            root.UpdateLayout();
            Require(track.Height > normal && cells.Values.All(tile => tile.Width == pitch - 2) &&
                stripGrip.IsVisible && track.Height < root.ActualHeight / 3, "Manual filmstrip size");
            cache.MemoryGiB = 4;
            SavePreferences();
            preferredPitch = cache.MemoryGiB = 0;
            ReadPreferences();
            Require(preferredPitch == 210 && cache.MemoryGiB == 4, "Strip and memory preferences");
            SetStripSize(1);
            Require(pitch == 48, "Minimum pitch");
            preferredPitch = cache.MemoryGiB = 0;
            AdaptLayout();
            UpdateCapture(null);
            await Until(() => !resize.IsEnabled, "Resize finish");
            await ScrollFilmstrip(-120);
            double step = film.HorizontalOffset;
            Require(step > 0, "Wheel did not move the filmstrip");
            await ScrollFilmstrip(-120, -120, 120, -60, -60);
            Require(Math.Abs(film.HorizontalOffset - 3 * step) < 1, "Lost wheel steps during a burst");
            await ScrollFilmstrip(120, -120);
            Require(Math.Abs(film.HorizontalOffset - 3 * step) < 1, "Reversing the wheel caused drift");
            await ScrollFilmstrip(-12000, 120);
            Require(Math.Abs(film.HorizontalOffset - film.ScrollableWidth + step) < 1, "Reverse from right edge");
            await ScrollFilmstrip(12000, -120);
            Require(Math.Abs(film.HorizontalOffset - step) < 1 && index == 0, "Reverse from left edge");
            film.ScrollToHorizontalOffset(4 * step);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            await ScrollFilmstrip(120);
            Require(Math.Abs(film.HorizontalOffset - 3 * step) < 1, "Wheel lost scrollbar position");
            ScheduleResize();
            await ScrollFilmstrip(120);
            await Task.Delay(200);
            Require(Math.Abs(film.HorizontalOffset - 2 * step) < 1, "Resize undid a manual scroll");
            Move(1);
            await Until(() => film.HorizontalOffset == 0, "Keyboard navigation should still center the selection");
            Reset(new List<Photo>(), -1, false);
            Console.WriteLine("Filmstrip wheel bursts, reversal, bounds and recentering passed.");
        }

        async Task CheckFullscreen()
        {
            var before = WindowState;
            Opacity = 0;
            for (int i = 0; i < 3; i++)
            {
                Fullscreen();
                await Task.Delay(60);
                Require(fullScreen && exitScreen.IsVisible && !header.IsVisible, "Missing fullscreen controls");
                exitScreen.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(60);
                Require(!fullScreen && !exitScreen.IsVisible && header.IsVisible && WindowState == before, "Fullscreen restore");
            }
            await Task.Delay(170);
            Console.WriteLine("Repeated fullscreen entry and button exit passed.");
        }

        async Task CheckStacks(string[] files)
        {
            cache.Policy = new PreloadPolicy(1, 2);
            Select(2);
            await Until(() => !Navigating && cache.Ready == 4, "Fill asymmetric cache");
            Require(photos.Where(p => p.Original != null).SequenceEqual(photos.Skip(1).Take(4)), "Asymmetric cache eviction");
            cache.Policy = new PreloadPolicy(0, 0);
            Plan();
            Require(photos.Count(p => p.Original != null) == 1 && Current.Original != null, "Zero-radius cache");
            Rate(5);
            var button = tools.Children.OfType<Button>().Single(b => Equals(b.ToolTip, "按星级分组"));
            Require(button.IsVisible && Equals(play.ToolTip, "播放或暂停照片  F5"), "Toolbar actions");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(panelMode == PanelMode.Stacks, "Rating button did not open the stacks");
            await Until(() => grouping == null, "Group after pending rating");
            var stacks = fields.Children.OfType<Grid>().Select(row => (RatingStack)row.Tag).ToArray();
            Require(stacks.Sum(g => g.Count) == photos.Count && stacks[0].Paths.SequenceEqual(new[] { Current.FileName }),
                "Stacks must reflect the active filmstrip and saved rating");
            Rate(3);
            Rate(4);
            await Until(() => grouping == null, "Refreshing groups after re-rating");
            Require(PhotoData.ReadStars(Current.FileName) == 4, "Cold metadata reading");
            var group = (RatingStack)fields.Children.OfType<Grid>().First().Tag;
            var data = FileDrop(group.Paths.ToArray());
            Require(data.GetFileDropList().Cast<string>().SequenceEqual(new[] { Current.FileName }) &&
                ((MemoryStream)data.GetData("Preferred DropEffect")).ReadByte() == (int)DragDropEffects.Copy, "Copy-only drop");
            ClosePanel(false);
            var raw = Path.ChangeExtension(files[0], ".NEF");
            var broken = files[0] + ".broken.jpg";
            var tiff = files[0] + ".broken.tif";
            try
            {
                File.WriteAllBytes(raw, new byte[4]);
                File.WriteAllBytes(broken, new byte[4]);
                File.WriteAllBytes(tiff, new byte[] { 73, 73, 42, 0, 8, 0, 0, 0, 0, 0 });
                Rating.Save(raw, 4);
                var cold = new[] { raw, broken, tiff, raw + ".missing.jpg", files[2], files[2] }
                    .Select(p => new RatingStack.Entry(new Photo(p))).ToArray();
                var groups = RatingStack.Collect(cold, System.Threading.CancellationToken.None);
                Require(groups.Sum(g => g.Count) == 2 && groups[4].Paths.SequenceEqual(new[] { raw, Rating.Sidecar(raw), files[2] }),
                    "Only active items and matching sidecars; no duplicates or history");
            }
            finally
            {
                File.Delete(tiff);
                File.Delete(broken);
                File.Delete(Rating.Sidecar(raw));
                File.Delete(raw);
            }
            Open(files[0], files[1]);
            await Until(() => opening == null && Current.Original != null, "Small replacement list");
            ToggleStacks();
            await Until(() => grouping == null, "Rebuilding group snapshot");
            Require(cache.Before == 0 && cache.After == 0 && fields.Children.OfType<Grid>()
                .SelectMany(row => ((RatingStack)row.Tag).Paths).OrderBy(s => s).SequenceEqual(files.Take(2)), "Old group survived replacement");
            ClosePanel(false);
            cache.Policy = new PreloadPolicy();
            Open(files);
            await Until(() => opening == null && photos.All(p => p.Original != null && p.Bins != null), "Restore test collection");
            Console.WriteLine("Custom preloading, drag payload, XMP, rating updates and session isolation passed.");
        }

        async Task CheckFolders(string rootPath)
        {
            var a = Path.Combine(rootPath, "B", "拍摄2");
            var b = Path.Combine(rootPath, "A", "拍摄10");
            var c = Path.Combine(rootPath, "A", "拍摄2");
            var files = new[] { Path.Combine(c, "2.jpg"), Path.Combine(a, "2.jpg"), Path.Combine(a, "10.jpg"),
                Path.Combine(b, "1.jpg"), Path.Combine(b, "2.jpg") };
            foreach (var path in new[] { a, b, c }) Directory.CreateDirectory(path);
            try
            {
                foreach (var path in files) File.Copy("windows/Assets/cover.jpg", path);
                Open(b, a, a + Path.DirectorySeparatorChar, Path.Combine(rootPath, "missing"));
                await Until(() => opening == null && photos.All(p => p.Original != null), "Multi-folder preload");
                Require(MultipleFolders && photos.Select(p => p.FileName).SequenceEqual(files.Skip(1)),
                    "Folder names before file names, natural order, path deduplication");
                await Step(1);
                await Step(1);
                Require(Current.FileName == files[3] && Current.Original != null, "Forward across a folder boundary");
                root.UpdateLayout();
                Require(Equals(folderAddress.ToolTip, b) && folderAddress.Text.EndsWith("拍摄10"), "Wrong folder address");
                Move(-1);
                await Until(() => !Navigating, "Reverse folder transition");
                Require(Current.FileName == files[2] && Equals(folderAddress.ToolTip, a), "Back across a folder boundary");
                Select(0);
                Rate(4);
                Zoom(1, null);
                await Until(() => Current.Original != null && !renderingZoom, "Original before merge");
                var current = Current;
                var sharp = picture.Source;
                OpenDropped(new[] { c, a }, false);
                await Until(() => opening == null && photos.All(p => p.Original != null), "Add a different parent folder");
                Require(photos.Select(p => p.FileName).SequenceEqual(files) && index == 1 && Current == current &&
                    picture.Source == sharp && ZoomFactor() == 1 && Current.Stars == 4, "Merge lost selection, zoom or original");
                await ratings.DrainAsync();
                Require(Decoder.Load(files[1], 300).Data.Stars == 4 && Decoder.Load(files[0], 300).Data.Stars != 4,
                    "Identically named files must have independent ratings");
                var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Require(BatchPath(photos[0], rootPath, used) != BatchPath(photos[1], rootPath, used), "Duplicate batch output");
                ShowFolders();
                var list = (StackPanel)((ScrollViewer)((Border)menu.Child).Child).Content;
                var rows = list.Children.OfType<Grid>().ToArray();
                Require(rows.Length == 3 && menu.IsOpen, "Folder menu");
                ((Button)rows[0].Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(!menu.IsOpen && Current == current && photos.Count == 4 && File.Exists(files[0]), "Remove only from view");
                await Until(() => photos.All(p => p.Original != null), "Reload after removal");
                TogglePane(2);
                Activate(panes[1]);
                Require(Equals(folderAddress.ToolTip, b), "Active comparison folder");
                Activate(panes[0]);
                ZoomPanes(panes[0], 2, null, true);
                var before = panes.Select(p => photos[p.Index]).ToArray();
                AddPaths(new[] { c });
                AddPaths(new[] { a, b });
                await Until(() => opening == null, "Queued additions");
                Require(Current == current && Comparing && panes.All(p => p.Ratio == 2) &&
                    panes.Select(p => photos[p.Index]).SequenceEqual(before) && photos.Count == 5, "Re-indexing compared photos");
                Open(files[4], files[2]);
                await Until(() => opening == null, "Multiple files");
                Require(photos.Select(p => p.FileName).SequenceEqual(new[] { files[2], files[4] }), "Explicit files only");
                openPhoto.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                list = (StackPanel)((ScrollViewer)((Border)menu.Child).Child).Content;
                Require(menu.IsOpen && list.Children.OfType<Button>().Select(x => x.ToolTip as string)
                    .SequenceEqual(new[] { "打开照片…", "添加照片…" }), "Open and add photo menu");
                menu.IsOpen = false;
                current = Current;
                TogglePane(1);
                AddPaths(new[] { files[1] });
                await Until(() => opening == null, "Add one photo");
                Require(Current == current && photos.Select(p => p.FileName).SequenceEqual(new[] { files[1], files[2], files[4] }),
                    "Adding one file included unselected siblings or lost the current photo");
                AddPaths(new[] { files[3], files[1], files[0] });
                await Until(() => opening == null, "Add individual photos across folders");
                Require(Current == current && photos.Select(p => p.FileName).SequenceEqual(files) &&
                    panes.Select(p => p.Index).SequenceEqual(new[] { 2, 4 }), "Added files changed the comparison or were duplicated");
                Open(files[4]);
                await Until(() => opening == null, "Single file");
                Require(!MultipleFolders && index == 1 && photos.Count == 2 && Current.FileName == files[4], "Single file siblings");
                Open(a, c);
                AddPaths(new[] { b });
                Open(b);
                await Until(() => opening == null, "Superseded multi-folder request");
                Require(photos.Count == 2 && photos.All(p => p.Folder == b), "An obsolete folder request survived");
                Console.WriteLine("Folder order, duplicate names, boundary navigation, additions, removal and selection passed.");
            }
            finally
            {
                Reset(new List<Photo>(), -1, false);
                foreach (var file in files) File.Delete(file);
                foreach (var path in new[] { a, b, c, Path.GetDirectoryName(a), Path.GetDirectoryName(b) })
                    Directory.Delete(path);
            }
        }

        async Task CheckRatings(string folder)
        {
            var target = Current;
            var proposal = new Candidate(target) { Result = new Verdict { Stars = 3 } };
            Rate(5);
            Rate(1);
            Rate(4);
            await ratings.DrainAsync();
            Require(Current == target && target.Stars == 4 && Decoder.Load(target.FileName, 300).Data.Stars == 4,
                "Last manual rating must persist without advancing");
            Rate(0);
            await ratings.DrainAsync();
            Require(!proposal.CanApply, "Clearing a rating must invalidate earlier reviews");
            bool stale = await ratings.ApplySuggestionAsync(target, 3, proposal.Revision, () => true);
            bool changed = await ratings.ApplySuggestionAsync(target, 3, target.Revision, () => false);
            Require(!stale && !changed && target.Stars == 0, "Rejected stale review or changed file");
            bool applied = await ratings.ApplySuggestionAsync(target, 3, target.Revision, () => true);
            Require(applied && target.Stars == 3, "Current suggestion");
            Rate(2);
            Open(folder);
            await Until(() => opening == null && Current != target && photos.All(p => p.Original != null), "Reopening folder");
            Require(Current.Stars == 2, "Folder switch lost a pending rating");

            int errors = 0;
            var queue = new RatingQueue((photo, error) => errors++);
            var rejected = new Photo(Path.Combine(folder, "rejected.nef"));
            rejected.Apply(new PhotoData { Rejected = true });
            rejected.Inspection = new Loaded { Data = new PhotoData() };
            var conflict = new Candidate(rejected) { Result = new Verdict { Stars = 5 } };
            var checkedFile = false;
            Require(!conflict.CanApply, "Unrated preview bypassed a known rejection");
            bool wrote = await queue.ApplySuggestionAsync(rejected, 5, 0, delegate { checkedFile = true; return false; });
            Require(!wrote && !checkedFile && rejected.Rejected, "Rejected photo reached the suggestion writer");
            var missing = new Photo(Path.Combine(folder, "missing.jpg"));
            missing.Apply(new PhotoData { Stars = 2 });
            queue.Set(missing, 4);
            await queue.DrainAsync();
            Require(errors == 1 && missing.Stars == 2, "Failed writes must restore the saved rating");
            Console.WriteLine("Folder switching, rating persistence, rollback and review conflicts passed.");
        }

        async Task CheckEncoding()
        {
            var item = Current;
            var original = File.ReadAllBytes(item.FileName);
            var encoded = await Task.Run(() => EncodeJpeg(item, 85, 0, false));
            Require(encoded.Width == item.Data.W && encoded.Height == item.Data.H, "Export changed the resolution");
            var request = await Task.Run(() => new Candidate(item).Encode());
            Require(request.StartsWith("data:image/jpeg;base64,"), "Review image format");
            Require(original.SequenceEqual(File.ReadAllBytes(item.FileName)), "Encoding modified the source");
            await Until(() => item.Bins != null, "Full-resolution histogram");
            Require(item.Bins.Sum() == 3 * item.Data.W * item.Data.H, "Histogram pixel count");
        }

        static Rect GraphBounds(GraphFrame frame)
        {
            var region = (Grid)frame.Parent;
            return new Rect(frame.TranslatePoint(new Point(), region), frame.RenderSize);
        }

        static void CheckGraphCorner(GraphFrame frame)
        {
            var region = (Grid)frame.Parent;
            var bounds = GraphBounds(frame);
            Require(frame.IsVisible && Math.Abs(bounds.Top - frame.Margin.Top) < 2 &&
                Math.Abs(region.ActualWidth - bounds.Right - frame.Margin.Right) < 2,
                "Histogram must stay in the top right of its viewport");
        }

        byte[] RenderFit()
        {
            root.UpdateLayout();
            int width = (int)Math.Ceiling(canvas.ActualWidth * Dpi);
            int height = (int)Math.Ceiling(canvas.ActualHeight * Dpi);
            var frame = new RenderTargetBitmap(width, height, 96 * Dpi, 96 * Dpi, PixelFormats.Pbgra32);
            frame.Render(canvas);
            var pixels = new byte[width * height * 4];
            frame.CopyPixels(pixels, width * 4, 0);
            Require(pixels.Any(v => v != 0), "Empty frame");
            return pixels;
        }

        void CheckPhotoDrag()
        {
            root.UpdateLayout();
            var centre = new Point(picture.ActualWidth / 2, picture.ActualHeight / 2);
            Require(CanDragImage(picture, centre) && !CanDragImage(picture, new Point(-1, 0)),
                "Only the photo, not the letterbox, should start a file drag");
            Require(!PastDragThreshold(new Vector(.1, -.1)) &&
                PastDragThreshold(new Vector(-SystemParameters.MinimumHorizontalDragDistance, 0)) &&
                PastDragThreshold(new Vector(0, SystemParameters.MinimumVerticalDragDistance)), "Drag threshold");
            var data = FileDrop(PhotoDragPaths(Current, false));
            Require(data.GetFileDropList().Cast<string>().SequenceEqual(new[] { Current.FileName }) &&
                !data.GetDataPresent(DataFormats.Bitmap) &&
                ((MemoryStream)data.GetData("Preferred DropEffect")).ReadByte() == (int)DragDropEffects.Copy,
                "Single photo drag must offer only the original file for copying");
            Require(PhotoDragPaths(photos[index + 1], false) == null, "Stale selection dragged another photo");
        }

        async Task CheckSingleZoom()
        {
            root.UpdateLayout();
            CheckGraphCorner(graph);
            var initial = GraphBounds(graph);
            var transform = picture.RenderTransform;
            var centre = new Point(canvas.ActualWidth / 2, canvas.ActualHeight / 2);
            var before = ZoomFactor();
            var firstPaint = RenderFit();
            for (int n = 0; n < 16; n++) Zoom(ZoomFactor() * WheelStep(15), centre);
            Require(Math.Abs(ZoomFactor() - before * WheelStep(240)) < .0001, "Fractional wheel deltas");
            await Until(() => !renderingZoom, "Single motion did not finish");
            Require(picture.RenderTransform == transform && GraphBounds(graph) == initial, "Zoom moved the histogram");
            Zoom(1, centre);
            await Until(() => !renderingZoom && Current.Original != null, "Single detail decode");
            var sharp = picture.Source;
            var reference = Decoder.Thumbnail(Current.Original);
            var tile = Current.Thumb;
            int stride = reference.PixelWidth * 4;
            var expected = new byte[stride * reference.PixelHeight];
            var actual = new byte[expected.Length];
            reference.CopyPixels(expected, stride, 0);
            tile.CopyPixels(actual, stride, 0);
            Require(Current.OriginalThumb && tile.PixelWidth == reference.PixelWidth &&
                tile.PixelHeight == reference.PixelHeight && expected.SequenceEqual(actual), "Filmstrip differs from original");
            var matrix = picture.RenderTransform.Value;
            Require(Current.Original.PixelWidth == Current.Data.W && Current.Original.PixelHeight == Current.Data.H &&
                Math.Abs(matrix.M11 * Dpi - 1) < 1e-7 && Math.Abs(matrix.M22 * Dpi - 1) < 1e-7 &&
                Math.Abs(matrix.OffsetX * Dpi - Math.Round(matrix.OffsetX * Dpi)) < 1e-7 &&
                Math.Abs(matrix.OffsetY * Dpi - Math.Round(matrix.OffsetY * Dpi)) < 1e-7, "1:1 pixel alignment");
            Require(!CanDragImage(picture, centre) && PhotoDragPaths(Current, true).Single() == Current.FileName,
                "Zoomed main image should pan while its thumbnail can still be dragged out");
            pan += new Vector(32, 0);
            LayoutImage();
            root.UpdateLayout();
            Require(picture.RenderTransform.Value.OffsetX != matrix.OffsetX && GraphBounds(graph) == initial,
                "Panning must move only the photo");
            Fit();
            await Until(() => !renderingZoom, "Fit did not settle");
            Require(RenderFit().SequenceEqual(firstPaint), "Fit pixels changed after zooming");
            Zoom(1, centre);
            await Until(() => !renderingZoom, "Second zoom did not settle");
            Require(picture.Source == sharp && Current.Original == sharp && GraphBounds(graph) == initial,
                "Fit then zoom should reuse the sharp bitmap");
            Require(RenderOptions.GetBitmapScalingMode(picture) == BitmapScalingMode.HighQuality, "Final sampling quality");
            var old = Current;
            await Step(1);
            Require(old.Original == sharp && picture.Source == Current.Original && !renderingZoom,
                "Navigation dropped a cached original or switched to a thumbnail");
            await Step(-1);
            Console.WriteLine("Early navigation, EXIF, fractional zoom, fixed histogram and detail reuse passed.");
        }

        async Task CheckInfoDock()
        {
            var current = Current;
            int openingSamples = 0, closingSamples = 0;
            foreach (int duration in new[] { Motion.Panel, Motion.Close, 90, 55, Motion.Panel, Motion.Close })
            {
                Info();
                var elapsed = System.Diagnostics.Stopwatch.StartNew();
                do
                {
                    await Task.Delay(16);
                    root.UpdateLayout();
                    if (!details.IsVisible) break;
                    var left = details.TranslatePoint(new Point(), stage).X;
                    var right = graph.TranslatePoint(new Point(graph.ActualWidth, 0), stage).X;
                    Require(graph.IsVisible && Math.Abs(left - right - graph.Margin.Right) < 2, "Histogram detached from inspector");
                    if (left > stage.ActualWidth - panelWidth + 2 && left < stage.ActualWidth - 2)
                    {
                        if (panelMode == PanelMode.Info) openingSamples++;
                        else closingSamples++;
                    }
                } while (elapsed.ElapsedMilliseconds < duration);
            }
            await Until(() => !details.IsVisible, "Rapidly reversing the inspector");
            CheckGraphCorner(graph);
            Require(Current == current && Math.Abs(photoArea.ActualWidth - stage.ActualWidth) < 1, "Dock left an inset");
            Require(!Motion.Enabled || (openingSamples > 0 && closingSamples > 0), "Inspector skipped motion");
            Console.WriteLine("Inspector alignment passed on {0} opening and {1} closing samples.", openingSamples, closingSamples);
        }

        async Task CheckSettings()
        {
            var photo = Current;
            connections = new Connections();
            Zoom(2, null);
            ShowSettings();
            await Task.Delay(Motion.Panel + 60);
            root.UpdateLayout();
            double w = photoArea.ActualWidth;
            Require(w > 0 && graph.IsVisible && w + details.ActualWidth <= stage.ActualWidth + 1,
                "Settings must dock beside the photo");
            CheckGraphCorner(graph);
            var correction = fields.Children.OfType<ToggleButton>().Single(t =>
                System.Windows.Automation.AutomationProperties.GetName(t) == "RAW 镜头配置文件校正");
            Require(correction.IsChecked == true && lensCorrection, "RAW correction should start on");
            var original = photo.Original;
            var thumb = photo.Thumb;
            correction.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(!cache.Colors.LensCorrection && photo.Original == original && photo.Thumb == thumb,
                "RAW switch invalidated an unrelated JPEG");
            lensCorrection = true;
            ReadPreferences();
            Require(!lensCorrection && !autoUpdate, "Explicit opt-out was not retained");
            correction.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            lensCorrection = false;
            ReadPreferences();
            Require(lensCorrection && cache.Colors.LensCorrection, "RAW correction preference lost");
            foreach (int page in new[] { 1, 2, 0, 1, 3 })
            {
                tabButtons[page].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                root.UpdateLayout();
                Require(panelMode == Pages[page] && Math.Abs(w - photoArea.ActualWidth) < 1 &&
                    Grid.GetColumn(tabMark) == page && graph.Tag == photo, "Switching settings moved the preview");
            }
            tabButtons[2].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var saved = connections.List[0].Model;
            fields.Children.OfType<TextBox>().First().Text = "unsaved-model";
            ShowConnection(1);
            ShowConnection(0);
            tabButtons[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            tabButtons[2].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(fields.Children.OfType<TextBox>().First().Text == "unsaved-model" && connections.List[0].Model == saved,
                "Switching tabs should keep the draft separate from the active model");
            tabButtons[3].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Width = 480;
            Height = 360;
            await Until(() => !photoArea.IsVisible && panelScroll.ScrollableHeight > 0, "Compact settings layout");
            Require(fields.Children.OfType<ToggleButton>().Single().IsChecked == false && !autoUpdate,
                "Automatic updates must be opt-in");
            Require(panelHeader.IsVisible && tabButtons.All(t => t.IsVisible) &&
                Math.Abs(stage.ActualWidth - details.ActualWidth) < 1, "Narrow window clipped the settings");
            Require(fields.Children.OfType<Button>().Count() == 7, "Application, component and font credits");
            for (int i = 0; i < 7; i++)
            {
                var component = fields.Children.OfType<Button>().ElementAt(i);
                component.BringIntoView();
                root.UpdateLayout();
                double offset = panelScroll.VerticalOffset;
                component.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                root.UpdateLayout();
                Require(panelMode == PanelMode.License && fields.Children.OfType<TextBlock>().Any(t => t.Text.Length > 450),
                    "Missing offline license");
                panelScroll.ScrollToEnd();
                root.UpdateLayout();
                BackOrClose();
                root.UpdateLayout();
                Require(panelMode == PanelMode.About && Math.Abs(panelScroll.VerticalOffset - offset) < 1,
                    "Lost the component list position on return");
            }
            ClosePanel();
            Width = 900;
            Height = 560;
            await Until(() => photoArea.IsVisible && photoArea.ActualWidth > 850, "Returning to the preview");
            Require(Current == photo && ZoomFactor() == 2 && graph.IsVisible, "Settings lost the photo or zoom");
            await Until(() => !details.IsVisible && panelBody.Children.Count == 1, "Closing settings with active transitions");
            Require(drafts == null && readConnectionForm == null, "Closing settings retained the connection form");
            Fit();
            Console.WriteLine("Settings, rapid page changes, responsive layout and all seven license pages passed.");
        }

        async Task CheckComparison()
        {
            var sizes = new[] { new Size(480, 360), new Size(720, 1080), new Size(1280, 720), new Size(2400, 720) };
            for (int i = 1; i < MaxPanes; i++)
            {
                photos[i].Turns = i % 2;
                TogglePane(i);
                Require(panes.Count == i + 1, "Adding a pane");
                foreach (var size in sizes)
                {
                    Width = size.Width;
                    Height = size.Height;
                    await Task.Delay(60);
                    root.UpdateLayout();
                    foreach (var pane in panes) CheckPane(pane);
                }
            }
            Width = 900;
            Height = 560;
            await Task.Delay(100);
            var first = panes[0];
            Require(panes.All(p => CanDragImage(p.PhotoView, new Point(1, 1))), "Fit panes must support drag-out");
            Activate(panes[1]);
            Require(PhotoDragPaths(panes[1].PhotoView.Item, false).Single() == photos[panes[1].Index].FileName &&
                PhotoDragPaths(first.PhotoView.Item, false) == null, "Wrong comparison file selected");
            Activate(first);
            var frames = panes.Select(p => GraphBounds(p.Graph)).ToArray();
            ZoomPanes(first, 3, null, false);
            Require(!CanDragImage(first.PhotoView, new Point(1, 1)) && CanDragImage(panes[1].PhotoView, new Point(1, 1)),
                "Zooming one pane should preserve drag-out on the other");
            Require(panes[1].Ratio == 1, "Independent zoom affected a neighbour");
            ZoomPanes(first, 12, null, true);
            Require(panes.All(p => p.Ratio > 1), "Linked zoom");
            await Until(() => panes.All(p => photos[p.Index].Original != null), "Full-resolution detail");
            foreach (var p in panes)
            {
                var item = photos[p.Index];
                Require(item.Original.PixelWidth == item.Data.W && item.Original.PixelHeight == item.Data.H,
                    "Comparison silently downscaled an original");
            }
            var sharp = Current.Original;
            ZoomPanes(first, 1, null, false);
            await Until(() => !renderingZoom, "Comparison zoom did not settle");
            Require(first.PhotoView.Source == sharp && panes[1].Ratio > 1, "Zoom out discarded detail too early");
            Require(panes.Select(p => GraphBounds(p.Graph)).SequenceEqual(frames), "Linked zoom moved histograms");
            ZoomPanes(first, 12, null, false);
            Require(first.PhotoView.Source == sharp, "Lost detail on quick reversal");
            ZoomPanes(first, 1, null, false);
            await Until(() => !renderingZoom, "Comparison fit did not settle");
            Require(first.PhotoView.Source == sharp && Current.Original == sharp && panes[1].Ratio > 1,
                "Comparison fit replaced an original or changed a neighbour");
            while (Comparing)
            {
                var removed = panes[0];
                removed.Remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(!panes.Contains(removed) && removed.PhotoView.Source == null, "Close button and release");
            }
            Require(index == MaxPanes - 1 && board.Children.Count == 0, "Return to the last remaining photo");
            Console.WriteLine("Comparison layouts, per-photo controls, linked zoom and cache release passed.");
        }

        void CheckPane(Pane pane)
        {
            var corner = pane.Remove.TranslatePoint(new Point(), pane.Frame);
            Require(pane.Remove.IsVisible && pane.Remove.IsEnabled && pane.Remove.ActualWidth > 22 &&
                corner.Y < 1 && Math.Abs(corner.X + pane.Remove.ActualWidth - pane.Frame.ActualWidth) < 1,
                "Close button missing from top right");
            Require(pane.Graph.IsVisible && pane.Graph.Tag == photos[pane.Index], "Histogram bound to a different photo");
            CheckGraphCorner(pane.Graph);
            var image = pane.Display;
            Require(image.Width > 0 && image.Height > 0 && image.Left >= -1 && image.Top >= -1 &&
                image.Right <= pane.Bounds.Width + 1 && image.Bottom <= pane.Bounds.Height - CaptionHeight + 1,
                "Fit cropped a photo");
            foreach (var other in panes.Where(p => p != pane))
                Require(!pane.Bounds.IntersectsWith(other.Bounds) && pane.Bounds.Size == other.Bounds.Size,
                    "Overlapping or unequal panes");
        }
    }
}
