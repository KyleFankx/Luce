using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Interop;
using System.Windows.Media;

namespace Luce
{
    partial class Viewer
    {
        readonly Image chart = new Image();
        readonly TextBlock meter = Label("", 12, Dim);
        readonly DispatcherTimer sampling = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        readonly Stopwatch elapsed = Stopwatch.StartNew();
        readonly string directory;
        GraphFrame graph;
        int channel;
        readonly string[] channels =
        {
            "RGB",
            "红色",
            "绿色",
            "蓝色"
        };
        CancellationTokenSource scan;
        Photo scanning;
        long lastBytes;
        bool showGraph = true;
        int sourceSpace;
        bool lensCorrection = true, mergePairs, acrossFolders;
        TextBlock displayStatus, cacheStatus;
        void ReadPreferences()
        {
            try
            {
                string path = Path.Combine(directory, "display.txt");
                if (!File.Exists(path)) return;
                var values = File.ReadAllLines(path);
                int code;
                if (values.Length >= 2 && int.TryParse(values[0], out code) && code >= 0 && code < ColorPipeline.Names.Length)
                {
                    sourceSpace = code;
                    showGraph = values[1] != "0";
                    if (values.Length > 2 && int.TryParse(values[2], out code) && code >= 0 && code <= 3)
                        channel = code;
                    int ahead, behind;
                    if (values.Length >= 6 && int.TryParse(values[3], out ahead) && int.TryParse(values[4], out behind))
                    {
                        int left, right;
                        bool saved = values.Length >= 9;
                        cache.Policy = new PreloadPolicy(ahead, behind, values[5] == "1",
                            saved && int.TryParse(values[7], out left) ? left : ahead,
                            saved && int.TryParse(values[8], out right) ? right : behind);
                    }
                    mergePairs = values.Length > 12 && values[12] == "1";
                    acrossFolders = mergePairs && values.Length > 13 && values[13] == "1";
                    lensCorrection = values.Length <= 11 || values[11] != "0";
                    autoUpdate = values.Length >= 7 && values[6] == "1";
                    if (values.Length > 9 && int.TryParse(values[9], out code) && code >= 0 && code <= OriginalMemory.MaxGiB)
                        cache.MemoryGiB = code;
                    if (values.Length > 10 && int.TryParse(values[10], out code) && (code == 0 || code >= 48 && code <= MaxPitch))
                        preferredPitch = code;
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        bool SavePreferences()
        {
            try
            {
                Directory.CreateDirectory(directory);
                File.WriteAllLines(Path.Combine(directory, "display.txt"), new[] {
                    sourceSpace.ToString(), showGraph ? "1" : "0", channel.ToString(),
                    cache.Policy.BeforeCount.ToString(), cache.Policy.AfterCount.ToString(), cache.Policy.Automatic ? "1" : "0",
                    autoUpdate ? "1" : "0", cache.Policy.RenderBefore.ToString(), cache.Policy.RenderAfter.ToString(),
                    cache.MemoryGiB.ToString(), preferredPitch.ToString(), lensCorrection ? "1" : "0", mergePairs ? "1" : "0", acrossFolders ? "1" : "0" });
                return true;
            }
            catch (Exception)
            {
                Notify("无法保存偏好设置");
                return false;
            }
        }

        void CheckRenderer()
        {
            var source = PresentationSource.FromVisual(this) as HwndSource;
            cache.LimitedRendering = RenderCapability.Tier < (2 << 16) ||
                RenderOptions.ProcessRenderMode == RenderMode.SoftwareOnly ||
                (source != null && source.CompositionTarget.RenderMode == RenderMode.SoftwareOnly);
        }

        void SetupMonitoring()
        {
            bool moved = false;
            int ticks = 0;
            LocationChanged += delegate { moved = true; };
            sampling.Tick += delegate
            {
                Sample();
                CheckRenderer();
                // Coalesce moves, but also notice a profile replaced on a stationary display.
                if (moved || ++ticks >= 10)
                {
                    moved = false;
                    ticks = 0;
                    CheckDisplay();
                }
            };
            Loaded += delegate
            {
                CheckRenderer();
                CheckDisplay();
                Sample();
                sampling.Start();
            };
            Closed += delegate
            {
                exiting = true;
                CancelUpdate();
                CancelOpen();
                CancelNavigation();
                sampling.Stop();
                resize.Stop();
                StopZoom();
                slide.Stop();
                toast.Stop();
                ResetReview();
                CancelStacks();
                cache.Clear();
                CancelScan();
                ClearPanes();
                SetGraph(graph, null);
                SetPhoto(picture, null, null);
                hdrPhotos.Clear();
            };
        }

        void Sample()
        {
            long bytes = PhotoStream.Total;
            double speed = (bytes - lastBytes) / Math.Max(.001, elapsed.Elapsed.TotalSeconds) / 1000000;
            lastBytes = bytes;
            elapsed.Restart();
            readout = speed.ToString("0.0") + " MB/s";
            memory = Math.Round(Environment.WorkingSet / 1000000.0) + " MB";
            UpdateMeter();
            cache.CheckMemory();
            meter.ToolTip = "本程序读取的照片数据（含系统缓存）与工作集内存\n" + PreloadText;
            UpdatePreloadStatus();
        }

        void CheckDisplay()
        {
            var next = ColorPipeline.ForWindow(new WindowInteropHelper(this).Handle, sourceSpace, lensCorrection);
            var old = cache.Colors;
            bool lensOnly = next.SameDisplay(old);
            if (lensOnly && next.LensCorrection == old.LensCorrection) return;
            if (!lensOnly || (scanning != null && Photo.IsRaw(scanning.FileName))) CancelScan();
            if (!lensOnly) hdrPhotos.Clear();
            cache.ChangeColors(next);
            if (displayStatus != null)
                displayStatus.Text = next.DisplayName;
            Plan();
            RefreshImage();
            PaintStrip();
            if (panelMode == PanelMode.Stacks) RefreshStacks();
        }

        void UpdateGraph()
        {
            cache.ShowHistogram = showGraph;
            TrimHdr();
            SetGraph(graph, Comparing ? null : Current);
            foreach (var pane in panes)
                SetGraph(pane.Graph, photos[pane.Index]);
            ScanNext();
        }

        void CancelScan()
        {
            if (scan != null)
                scan.Cancel();
        }

        async void ScanNext()
        {
            if ((!showGraph && !hdr) || scanning != null || exiting || Current == null) return;
            var targets = Comparing ? panes.Select(p => photos[p.Index]).ToArray() : new[] { Current };
            var item = Pending != null && Pending.Original != null && NeedsHdr(Pending) ? Pending :
                targets.FirstOrDefault(p => p.Original != null && NeedsHdr(p));
            bool checkHdr = item != null;
            if (!checkHdr && showGraph)
                item = targets.FirstOrDefault(p => p.Original != null && p.Inspection == null && p.Bins == null && !p.ScanFailed &&
                    HdrFor(p) == null);
            if (item == null) return;
            var original = item.Original;
            var colors = cache.Colors;
            var bytes = cache.Buffered(item);
            scanning = item;
            var pending = scan = new CancellationTokenSource();
            try
            {
                if (checkHdr)
                {
                    var gain = await Task.Run(() => GainMap.Read(item, colors, pending.Token, bytes));
                    if (!pending.IsCancellationRequested && item.Original != null && hdr && colors == cache.Colors)
                    {
                        hdrPhotos[item] = gain;
                        if (gain != null && item != Pending)
                        {
                            Plan();
                            RefreshImage();
                        }
                    }

                    return;
                }

                var data = item.Data;
                var bins = await Task.Run(() =>
                {
                    // Rotations preserve the histogram. Display-profile conversions do not.
                    if (data.SourcePixels) return Histogram.Measure(original, pending.Token);
                    var input = bytes ?? item.CameraBytes();
                    return data.Sensor ? RawDecoder.Load(item.LocalPath, 256, colors, false, true, null, input).Bins
                        : Histogram.ReadFull(item.FileName, pending.Token, input);
                }, pending.Token);
                if (!pending.IsCancellationRequested && item.Original == original) item.Bins = bins;
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception)
            {
                if (!pending.IsCancellationRequested)
                {
                    if (checkHdr)
                        hdrPhotos[item] = null;
                    else
                        item.ScanFailed = true;
                }
            }
            finally
            {
                scan = null;
                scanning = null;
                pending.Dispose();
                if (!exiting && item == Pending && checkHdr && hdrPhotos.ContainsKey(item))
                    Present(pendingIndex, pendingPane);
                else if (!exiting)
                    UpdateGraph();
            }
        }

        void CycleGraph()
        {
            if (showGraph)
                channel = (channel + 1) % 4;
            showGraph = true;
            UpdateGraph();
            SavePreferences();
            Notify(channels[channel] + " 直方图");
            UpdatePreviewControls();
        }

        void ToggleGraph()
        {
            showGraph = !showGraph;
            if (!showGraph)
                CancelScan();
            UpdateGraph();
            SavePreferences();
            UpdatePreviewControls();
        }
    }
}
