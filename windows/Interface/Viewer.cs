using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

[assembly: System.Reflection.AssemblyProduct("Luce")]
[assembly: System.Reflection.AssemblyTitle("Luce")]
namespace Luce
{
    partial class Viewer
    {
        readonly DispatcherTimer slide = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        readonly DispatcherTimer toast = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.2) };
        readonly DispatcherTimer resize = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        readonly PhotoCache cache;
        List<Photo> photos = new List<Photo>();
        int index = -1, direction = 1;
        bool fullScreen, syncZoom, isFavorites, busy;
        WindowState previousState;
        Button exitScreen;
        double zoom;
        Vector pan;
        Point? drag;
        Photo Current { get { return index < 0 ? null : photos[index]; } }

        [STAThread]
        static void Main(string[] args)
        {
            AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges", false);
            AppContext.SetSwitch("Switch.System.Windows.DoNotUsePresentationDpiCapabilityTier2OrGreater", false);
            var app = new Application();
            var viewer = new Viewer();
            if (args.Length > 0)
                viewer.Loaded += delegate { viewer.Open(args); };
            viewer.Loaded += delegate { viewer.StartUpdateCheck(); };
            app.Run(viewer);
            viewer.FinishUpdate();
        }

        public Viewer(string dataDirectory = null)
        {
            directory = dataDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Luce");
            cache = new PhotoCache(LoadedPhoto);
            ratings = new RatingQueue(RatingFailed);
            nextStep.Tick += delegate { nextStep.Stop(); Advance(); };
            ReadPreferences();
            SetupShortcuts();
            Layout();
            SetupMonitoring();
            AllowDrop = true;
            Drop += delegate (object sender, DragEventArgs e)
            {
                var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (paths != null && paths.Length > 0)
                    OpenDropped(paths, (e.KeyStates & DragDropKeyStates.ControlKey) != 0);
            };
            root.Focusable = true;
            root.FocusVisualStyle = null;
            FocusManager.SetFocusedElement(this, root);
            Activated += delegate { if (!IsKeyboardFocusWithin) FocusViewer(); };
            photoArea.PreviewMouseDown += delegate { FocusViewer(); };
            film.PreviewMouseDown += delegate { centerAfterResize = false; FocusViewer(); };
            PreviewKeyDown += OnKey;
            Closing += OnClosing;
            slide.Tick += delegate
            {
                if (Navigating || !FrameReady) return;
                if (index + 1 >= photos.Count)
                    Stop();
                else
                    Select(index + 1);
            };
            toast.Tick += delegate
            {
                toast.Stop();
                message.Visibility = Visibility.Collapsed;
            };
            resize.Tick += delegate
            {
                resize.Stop();
                if (centerAfterResize) CenterStrip();
                Plan();
            };
            photoArea.MouseWheel += delegate (object sender, MouseWheelEventArgs e)
            {
                if (Comparing) return;
                e.Handled = true;
                Zoom(ZoomFactor() * WheelStep(e.Delta), e.GetPosition(canvas));
            };
            canvas.MouseLeftButtonDown += delegate (object sender, MouseButtonEventArgs e)
            {
                if (e.ClickCount == 2)
                    ToggleZoom(e.GetPosition(canvas));
                else if (zoom != 0)
                {
                    drag = e.GetPosition(canvas);
                    canvas.CaptureMouse();
                }
            };
            canvas.MouseMove += delegate (object sender, MouseEventArgs e)
            {
                if (drag.HasValue && canvas.IsMouseCaptured)
                {
                    var point = e.GetPosition(canvas);
                    pan += point - drag.Value;
                    drag = point;
                    LayoutImage();
                }
            };
            canvas.MouseLeftButtonUp += delegate
            {
                drag = null;
                canvas.ReleaseMouseCapture();
            };
            canvas.LostMouseCapture += delegate { drag = null; };
            canvas.MouseRightButtonUp += delegate
            {
                if (!fullScreen)
                    ShowMenu();
            };
            ReadFavorites();
            Reset(new List<Photo>(), -1, false);
        }

        void FocusViewer()
        {
            if (IsActive && !root.IsKeyboardFocused) Keyboard.Focus(root);
        }

        void Reset(List<Photo> list, int first, bool favoritesOnly)
        {
            Stop();
            StopZoom();
            CancelScan();
            ClearPanes();
            hdrPhotos.Clear();
            ResetReview();
            isFavorites = favoritesOnly;
            CancelNavigation();
            photos = list;
            if (menu != null) menu.IsOpen = false;
            direction = 1;
            index = -1;
            ResetStrip();
            bool any = photos.Count > 0;
            if (!any && fullScreen)
                Fullscreen();
            foreach (var divider in tools.Children.OfType<Border>())
                divider.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            meter.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            foreach (var control in activeTools)
                control.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            AdaptLayout();
            emptyView.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
            footer.Visibility = any && !fullScreen ? Visibility.Visible : Visibility.Collapsed;
            film.Visibility = any && showStrip && !fullScreen ? Visibility.Visible : Visibility.Collapsed;
            ClosePanel(false);
            if (any)
                Select(first);
            else
            {
                SetPhoto(picture, null, null);
                SetGraph(graph, null);
                loading.Text = filename.Text = summary.Text = position.Text = folderAddress.Text = "";
                filename.ToolTip = position.ToolTip = folderAddress.ToolTip = null;
                Title = "Luce";
                Plan();
            }
        }

        void Plan()
        {
            var onScreen = Comparing ? panes.Select(p => photos[p.Index]).ToArray() :
                pendingIndex >= 0 ? new[] { Current } : new Photo[0];
            int travel = pendingIndex < 0 ? direction : Math.Sign(pendingIndex - index);
            cache.ShowHistogram = showGraph;
            cache.Plan(photos, pendingIndex < 0 ? index : pendingIndex, travel, FirstVisible, LastVisible, onScreen);
        }

        void BindPhoto(PhotoImage view, Photo photo)
        {
            SetPhoto(view, photo, photo == null ? null : photo.DisplayImage);
        }

        void LoadedPhoto(Photo photo)
        {
            if (photo == Pending && photo.LoadFinished)
            {
                Present(pendingIndex, pendingPane);
                return;
            }
            if (photo == Current)
            {
                RefreshImage();
                RefreshRating();
                if (photo.LoadFinished) AwaitPaint();
                return;
            }
            if (panes.Any(p => photos[p.Index] == photo))
            {
                ArrangePanes(false);
                UpdateGraph();
            }

            RefreshThumbnail(photo);
        }

        double Dpi { get { return VisualTreeHelper.GetDpi(this).DpiScaleX; } }

        void ScheduleResize()
        {
            centerAfterResize = true;
            resize.Stop();
            resize.Start();
        }

        void RefreshImage()
        {
            var p = Current;
            if (p == null) return;
            BindPhoto(picture, Comparing ? null : p);
            UpdateGraph();
            loading.Text = p.Broken ? "无法预览此照片，请检查文件或系统解码器" : "";
            var d = p.Data;
            string format = Path.GetExtension(p.FileName).TrimStart('.').ToUpperInvariant();
            summary.Text = d == null ? "" : format + (d.Embedded ? " 机内预览" : "") +
                "    ·    " + d.W + " × " + d.H + "    ·    " + d.Size;
            if (details.IsVisible && panelMode == PanelMode.Info)
                ShowInfo();
            LayoutImage();
        }

        void RefreshRating()
        {
            if (Current == null) return;
            favorite.IsEnabled = deleteButton.IsEnabled = reviewButton.IsEnabled = !Current.IsCamera;
            for (int i = 0; i < stars.Length; i++)
            {
                stars[i].IsEnabled = !Current.IsCamera;
                bool filled = i < Current.Stars;
                if (Equals(stars[i].Tag, filled)) continue;
                stars[i].Tag = filled;
                stars[i].Content = Icon("star", 15, filled ? Yellow : Dim, filled);
            }

            bool liked = favorites.Contains(Current.FileName);
            if (!Equals(favorite.Tag, liked))
            {
                favorite.Tag = liked;
                favorite.Content = Icon("heart", 18, liked ? Ink("#FF8093") : White, liked);
            }
            RefreshThumbnail(Current);
        }

        void SlideShow()
        {
            if (slide.IsEnabled)
            {
                Stop();
                return;
            }

            if (photos.Count < 2 || Navigating || ReplacingLibrary || busy || exiting) return;
            if (Comparing)
                Select(index);
            if (index == photos.Count - 1)
                Select(0);
            slide.Start();
            play.Content = Icon("pause", 16);
            Notify("照片播放中    ·    Esc 停止");
        }

        void Stop()
        {
            if (slide.IsEnabled)
            {
                slide.Stop();
                StopNavigation();
                play.Content = Icon("play", 16);
            }
        }

        void Fullscreen()
        {
            if (Current == null && !fullScreen) return;
            Stop();
            if (menu != null) menu.IsOpen = false;
            ClosePanel(false);
            fullScreen = !fullScreen;
            if (IsMouseCaptureWithin) Mouse.Capture(null);
            if (fullScreen)
            {
                previousState = WindowState;
                WindowState = WindowState.Normal;
                WindowChrome.SetWindowChrome(this, null);
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                WindowState = WindowState.Maximized;
                Notify("按 Esc 退出全屏");
            }
            else
            {
                WindowState = WindowState.Normal;
                ResizeMode = ResizeMode.CanResize;
                WindowStyle = WindowStyle.SingleBorderWindow;
                WindowChrome.SetWindowChrome(this, chrome);
                WindowState = previousState;
                HideNotice();
            }

            ShowTool(header, !fullScreen);
            ShowTool(footer, !fullScreen && Current != null);
            ShowTool(film, !fullScreen && Current != null && showStrip);
            ShowTool(exitScreen, fullScreen);
            FocusViewer();
            ScheduleResize();
        }

        void HideNotice()
        {
            toast.Stop();
            message.Visibility = Visibility.Collapsed;
        }

        void Notify(string value)
        {
            toast.Stop();
            notice.Text = value;
            message.Visibility = Visibility.Visible;
            toast.Start();
        }

        void Error(string title, Exception e)
        {
            Stop();
            HideNotice();
            MessageBox.Show(this, e.Message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
