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
        readonly DispatcherTimer detailDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(370) };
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
        bool showGraph = true, settled;
        int sourceSpace;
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
                        cache.Policy = new PreloadPolicy(ahead, behind, values[5] == "1");
                    autoUpdate = values.Length >= 7 && values[6] == "1";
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
                    autoUpdate ? "1" : "0" });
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
            releaseDetail.Tick += delegate
            {
                releaseDetail.Stop();
                keepDetail = false;
                Plan();
            };
            detailDelay.Tick += delegate
            {
                detailDelay.Stop();
                settled = true;
                Plan();
                ScanNext();
            };
            sampling.Tick += delegate
            {
                Sample();
                CheckRenderer();
                CheckDisplay();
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
                CancelOpen();
                sampling.Stop();
                detailDelay.Stop();
                resize.Stop();
                ResetZoomSession();
                slide.Stop();
                toast.Stop();
                ResetReview();
                CancelStacks();
                cache.Clear();
                settled = false;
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
            string status = "预加载    " + PreloadText;
            meter.ToolTip = "本程序读取的照片数据（含系统缓存）与工作集内存\n" + status;
            UpdatePreloadStatus();
        }

        void CheckDisplay()
        {
            var next = ColorPipeline.ForWindow(new WindowInteropHelper(this).Handle, sourceSpace);
            var old = cache.Colors;
            if (next.Source == old.Source && next.Monitor == old.Monitor && next.Modified == old.Modified) return;
            CancelScan();
            hdrPhotos.Clear();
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
            if ((!showGraph && !hdr) || !settled || scanning != null || exiting || Current == null) return;
            var targets = Comparing ? panes.Select(p => photos[p.Index]).ToArray() : new[] { Current };
            var item = targets.FirstOrDefault(p => p.Preview != null && hdr && !hdrPhotos.ContainsKey(p));
            bool checkHdr = item != null;
            if (!checkHdr && showGraph)
                item = targets.FirstOrDefault(p => p.Preview != null && p.Inspection == null && !p.ExactBins && !p.ScanFailed &&
                    HdrFor(p) == null && !cache.LoadingOriginal(p));
            if (item == null) return;
            scanning = item;
            var pending = scan = new CancellationTokenSource();
            try
            {
                if (checkHdr)
                {
                    var colors = cache.Colors;
                    var gain = await Task.Run(() => GainMap.Read(item, colors, pending.Token));
                    if (!pending.IsCancellationRequested && item.Preview != null && hdr && colors == cache.Colors)
                    {
                        hdrPhotos[item] = gain;
                        if (gain != null)
                        {
                            Plan();
                            RefreshImage();
                        }
                    }

                    return;
                }

                bool sensor = item.Data != null && item.Data.Sensor;
                var bins = await Task.Run(() => sensor
                    ? RawDecoder.Load(item.FileName, 256, cache.Colors, false, true, null).Bins
                    : Histogram.ReadFull(item.FileName, pending.Token));
                if (!pending.IsCancellationRequested && item.Preview != null)
                {
                    item.Bins = bins;
                    item.ExactBins = true;
                }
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
                if (!exiting)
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
