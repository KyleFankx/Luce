using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shell;
using System.Xml.Linq;

namespace Luce
{
    partial class Viewer : Window
    {
        static Brush Ink(string color)
        {
            var b = (SolidColorBrush)new BrushConverter().ConvertFromString(color);
            b.Freeze();
            return b;
        }

        static readonly Brush White = Ink("#EBEBED"), Dim = Ink("#ABABB1"), Accent = Ink("#DBDBDF"), Yellow = Ink("#F0BA78"), Subtle = Ink("#13FFFFFF");
        static readonly XElement Icons = XElement.Load(Assembly.GetExecutingAssembly().GetManifestResourceStream("icons"));
        new static FrameworkElement Icon(string name, double size = 18, Brush color = null, bool filled = false)
        {
            var layer = new Canvas { Width = 24, Height = 24 };
            foreach (var part in Icons.Element(name).Elements())
            {
                Func<string, double> num = key => (double?)part.Attribute(key) ?? 0;
                Geometry g;
                switch (part.Name.LocalName)
                {
                    case "circle":
                        g = new EllipseGeometry(new Point(num("cx"), num("cy")), num("r"), num("r"));
                        break;
                    case "rect":
                        g = new RectangleGeometry(new Rect(num("x"), num("y"), num("width"), num("height")), num("rx"), num("rx"));
                        break;
                    case "line":
                        g = new LineGeometry(new Point(num("x1"), num("y1")), new Point(num("x2"), num("y2")));
                        break;
                    default:
                        g = Geometry.Parse((string)part.Attribute("d"));
                        break;
                }

                layer.Children.Add(new System.Windows.Shapes.Path
                {
                    Data = g,
                    Stroke = color ?? White,
                    StrokeThickness = 1.6,
                    StrokeLineJoin = PenLineJoin.Round,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    Fill = filled || part.Attribute("fill") != null ? color ?? White : null
                });
            }

            return new Viewbox
            {
                Width = size,
                Height = size,
                Child = layer
            };
        }

        static TextBlock Label(string text, double size = 13, Brush color = null)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = size,
                Foreground = color ?? White,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
        }

        static StackPanel Line(HorizontalAlignment side)
        {
            return new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = side,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        static T Place<T>(Grid grid, T control, int row = 0)
            where T : UIElement
        {
            Grid.SetRow(control, row);
            grid.Children.Add(control);
            return control;
        }

        Button ActionButton(Panel panel, string icon, string hint, Action run, double width = 38, string text = null, double size = 18)
        {
            var b = new Button
            {
                Background = Brushes.Transparent,
                Height = 34,
                Width = width,
                Template = (ControlTemplate)Resources["ButtonTemplate"],
                HorizontalContentAlignment = HorizontalAlignment.Center,
                ToolTip = hint,
                Foreground = White,
                Cursor = Cursors.Hand
            };
            AutomationProperties.SetName(b, hint);
            if (text != null)
            {
                var row = Line(HorizontalAlignment.Center);
                if (icon != null)
                    row.Children.Add(Icon(icon, size));
                var caption = Label(text);
                if (icon != null)
                    caption.Margin = new Thickness(8, 0, 0, 0);
                row.Children.Add(caption);
                b.Content = row;
                b.Background = Subtle;
            }
            else if (icon != null)
                b.Content = Icon(icon, size);
            b.ToolTipOpening += delegate
            {
                string title = hint.Split(new[] { "  " }, StringSplitOptions.None)[0];
                var command = shortcuts.FirstOrDefault(x => x.Run == run || x.Title == title);
                if (title.StartsWith("原始大小"))
                    command = shortcuts.First(x => x.Id == "zoom");
                if (command != null)
                {
                    b.ToolTip = command.Title + "    " + FormatKey(command.Gesture);
                    if (command.Id == "folder")
                        b.ToolTip += "\n支持多选    添加文件夹  " + KeyHint("addFolder");
                    if (command.Id.StartsWith("star") && command.Id != "star0")
                        b.ToolTip += "    清除评分  " + KeyHint("star0");
                }
            };
            b.Click += delegate { run(); };
            panel.Children.Add(b);
            return b;
        }

        readonly Grid root = new Grid(), header = new Grid(), stage = new Grid(), footer = new Grid();
        readonly Canvas canvas = new Canvas { ClipToBounds = true, Background = Brushes.Transparent };
        readonly PhotoImage picture = new PhotoImage();
        readonly TextBlock filename = Label("Luce", 13), summary = Label("", 11.5, Dim), position = Label("", 12);
        readonly DockPanel photoStatus = new DockPanel { HorizontalAlignment = HorizontalAlignment.Left, ClipToBounds = true };
        readonly DockPanel captureStatus = new DockPanel { HorizontalAlignment = HorizontalAlignment.Right, ClipToBounds = true };
        readonly TextBlock capture = Label("", 11.5, Dim);
        readonly TextBlock folderAddress = Label("", 11.5, Dim);
        readonly TextBlock loading = Label("", 14, Dim), notice = Label("", 13), emptyTitle = Label("Luce", 27);
        readonly Border message = new Border
        {
            Background = Ink("#EF303033"),
            Padding = new Thickness(15, 8, 15, 8),
            CornerRadius = new CornerRadius(7),
            VerticalAlignment = VerticalAlignment.Bottom,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 16, 0, 22),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };
        readonly StackPanel emptyView = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        readonly Slider scale = new Slider
        {
            Width = 85,
            Minimum = -6,
            Maximum = 3,
            VerticalAlignment = VerticalAlignment.Center,
            IsMoveToPointEnabled = true
        };
        readonly Button[] stars = new Button[5];
        readonly WindowChrome chrome = new WindowChrome
        {
            CaptionHeight = 43,
            ResizeBorderThickness = new Thickness(6),
            CornerRadius = new CornerRadius(0),
            GlassFrameThickness = new Thickness(0),
            UseAeroCaptionButtons = false
        };
        StackPanel tools, viewTools, zoomTools;
        readonly List<Button> windowButtons = new List<Button>();
        Button folderButton, favorite, play, zoomText, stripButton, more, openPhoto, rotateButton, infoButton, deleteButton, screenButton, fitButton;
        Popup menu;
        readonly List<FrameworkElement> activeTools = new List<FrameworkElement>();
        static Border Divider()
        {
            return new Border
            {
                Width = 1,
                Height = 17,
                Margin = new Thickness(6, 0, 6, 0),
                Background = Ink("#424245")
            };
        }

        void Layout()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("templates"))
                Resources = (ResourceDictionary)XamlReader.Load(stream);
            Title = "Luce";
            Width = Math.Min(1420, SystemParameters.WorkArea.Width * 0.92);
            Height = Math.Min(940, SystemParameters.WorkArea.Height * 0.92);
            MinWidth = 480;
            MinHeight = 360;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = new FontFamily(new Uri("pack://application:,,,/"), "./fonts/#Inter, ./fonts/#HarmonyOS Sans SC, Segoe UI, Microsoft YaHei UI");
            FontSize = 13;
            Language = System.Windows.Markup.XmlLanguage.GetLanguage("zh-CN");
            System.Windows.Documents.Typography.SetNumeralAlignment(root, FontNumeralAlignment.Tabular);
            filename.FontWeight = FontWeights.Medium;
            position.FontWeight = FontWeights.Medium;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            WindowChrome.SetWindowChrome(this, chrome);
            UseLayoutRounding = true;
            Background = Ink("#101011");
            root.Background = Background;
            Content = root;
            foreach (var height in new[]
            {
                GridLength.Auto,
                new GridLength(1, GridUnitType.Star),
                GridLength.Auto,
                GridLength.Auto
            })
                root.RowDefinitions.Add(new RowDefinition { Height = height });
            Place(root, header).Height = 45;
            Place(root, stage, 1);
            Place(root, film, 2);
            Place(root, stripGrip, 2);
            Place(root, footer, 3).Height = 34;
            footer.Background = header.Background = Ink("#202022");
            Place(header, new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom, Background = Ink("#0D0D0E") });
            Place(footer, new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top, Background = Ink("#343437") });
            BuildToolbar();
            BuildStage();
            BuildFilmstrip();
            BuildFooter();
            StateChanged += delegate
            {
                root.Margin = WindowState == WindowState.Maximized && !fullScreen ? new Thickness(8) : new Thickness(0);
            };
            root.SizeChanged += delegate { AdaptLayout(); ScheduleResize(); };
            stage.SizeChanged += delegate { PlacePanel(); };
            DpiChanged += delegate (object sender, DpiChangedEventArgs e)
            {
                // Newly realized thumbnails also raise this routed event.
                if (e.OriginalSource != this) return;
                double ratio = e.OldDpi.DpiScaleX / e.NewDpi.DpiScaleX;
                pan *= ratio;
                foreach (var pane in panes)
                    pane.Offset *= ratio;
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    CheckDisplay();
                    AdaptLayout();
                    LayoutImage();
                    ScheduleResize();
                }));
            };
        }

        void BuildToolbar()
        {
            tools = Place(header, Line(HorizontalAlignment.Left));
            tools.Margin = new Thickness(12, 0, 0, 0);
            WindowChrome.SetIsHitTestVisibleInChrome(tools, true);
            activeTools.Add(folderButton = ActionButton(tools, "folder-open", "打开或添加文件夹", ShowFolders, 40));
            activeTools.Add(openPhoto = ActionButton(tools, "image", "打开或添加照片", ShowPhotos));
            tools.Children.Add(Divider());
            activeTools.Add(favorite = ActionButton(tools, "heart", "收藏  H", ToggleFavorite));
            activeTools.Add(rotateButton = ActionButton(tools, "rotate-ccw", "向左旋转预览  R", Rotate));
            activeTools.Add(infoButton = ActionButton(tools, "info", "照片信息  I", Info));
            activeTools.Add(deleteButton = ActionButton(tools, "trash-2", "移到回收站  Delete", Recycle));
            tools.Children.Add(Divider());
            activeTools.Add(reviewButton = ActionButton(tools, null, "AI 审片  A", Review, 65, "AI 审片"));
            reviewButton.Background = Brushes.Transparent;
            activeTools.Add(hdrButton = ActionButton(tools, null, "HDR 预览", ToggleHdr, 44, "HDR"));
            hdrButton.Height = 24;
            hdrButton.Content = Label("HDR", 11, Dim);
            hdrButton.Background = Brushes.Transparent;
            activeTools.Add(ActionButton(tools, "layers", "按星级分组", ToggleStacks));
            more = ActionButton(tools, "ellipsis", "更多操作", ShowMenu);
            Place(header, filename).HorizontalAlignment = HorizontalAlignment.Center;
            filename.IsHitTestVisible = false;
            viewTools = Place(header, Line(HorizontalAlignment.Right));
            WindowChrome.SetIsHitTestVisibleInChrome(viewTools, true);
            viewTools.Children.Add(meter);
            meter.Margin = new Thickness(0, 0, 12, 0);
            meter.TextAlignment = TextAlignment.Right;
            meter.Foreground = Ink("#B9B9BE");
            meter.Visibility = Visibility.Collapsed;
            BuildSettingsButton();
            activeTools.Add(screenButton = ActionButton(viewTools, "expand", "全屏  F11", Fullscreen));
            windowButtons.Add(ActionButton(viewTools, "minus", "最小化", delegate { WindowState = WindowState.Minimized; }, 48, null, 16));
            windowButtons.Add(ActionButton(viewTools, "square", "最大化或还原", delegate
            {
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            }, 46, null, 14));
            windowButtons.Add(ActionButton(viewTools, "x", "关闭", Close, 48, null, 17));
        }

        void BuildStage()
        {
            Place(stage, photoArea);
            Place(photoArea, canvas);
            canvas.Children.Add(picture);
            canvas.SizeChanged += delegate
            {
                bool animate = animateDock;
                animateDock = false;
                if (Comparing) return;
                LayoutImage(animate);
                if (picture.MotionState.Moving) QueueZoom();
            };
            Place(photoArea, loading).HorizontalAlignment = HorizontalAlignment.Center;
            loading.IsHitTestVisible = false;
            Place(photoArea, emptyView);
            Welcome();
            graph = MakeGraph(photoArea, chart, false);
            Arrow(false);
            Arrow(true);
            Place(photoArea, board);
            BuildLoadingBar();
            board.SizeChanged += delegate { ArrangePanes(false); };
            exitScreen = ActionButton(stage, "shrink", "退出全屏  Esc", Fullscreen, 36, null, 18);
            exitScreen.Background = Ink("#B91A1A1C");
            exitScreen.HorizontalAlignment = HorizontalAlignment.Right;
            exitScreen.VerticalAlignment = VerticalAlignment.Bottom;
            exitScreen.Margin = new Thickness(12);
            exitScreen.Visibility = Visibility.Collapsed;
            BuildInspector();
            notice.TextWrapping = TextWrapping.Wrap;
            notice.TextAlignment = TextAlignment.Center;
            message.Child = notice;
            Place(stage, message);
        }

        void UpdateCapture(PhotoData data)
        {
            string date = data == null ? null : data.Date;
            DateTime time;
            var invariant = System.Globalization.CultureInfo.InvariantCulture;
            bool parsed = DateTime.TryParseExact(date, "yyyy:MM:dd HH:mm:ss", invariant,
                System.Globalization.DateTimeStyles.None, out time);
            if (parsed) date = time.ToString("yyyy-MM-dd HH:mm:ss", invariant);
            string exposure = data == null ? null : data.Exposure;
            string full = string.Join("    ·    ", new[] { exposure, date }.Where(t => !string.IsNullOrWhiteSpace(t)));
            capture.ToolTip = full.Length > 0 ? full : null;
            capture.Text = parsed && !string.IsNullOrEmpty(exposure) && root.ActualWidth < 1380
                ? time.ToString("HH:mm:ss", invariant) + "   ·   " + exposure : full;
        }

        void BuildFooter()
        {
            var left = Place(footer, photoStatus);
            left.Margin = new Thickness(7, 0, 0, 0);
            stripButton = ActionButton(left, "gallery-horizontal", "显示或隐藏胶片带  T", ToggleStrip, 31, null, 15);
            play = ActionButton(left, "play", "播放或暂停照片  F5", SlideShow, 30, null, 14);
            left.Children.Add(Divider());
            left.Children.Add(position);
            position.Margin = new Thickness(8, 0, 13, 0);
            left.Children.Add(summary);
            left.Children.Add(folderAddress);
            folderAddress.SizeChanged += delegate { FitFolderAddress(); };
            var rating = Place(footer, Line(HorizontalAlignment.Center));
            for (int i = 0; i < 5; i++)
            {
                int n = i + 1;
                stars[i] = ActionButton(rating, "star", n + " 星    0 清除评分", delegate { Rate(n); }, 24);
            }

            var right = Place(footer, captureStatus);
            zoomTools = Line(HorizontalAlignment.Right);
            DockPanel.SetDock(zoomTools, Dock.Right);
            right.Children.Add(zoomTools);
            right.Children.Add(capture);
            capture.TextAlignment = TextAlignment.Right;
            capture.Margin = new Thickness(0, 0, 12, 0);
            zoomTools.Margin = new Thickness(0, 0, 7, 0);
            fitButton = ActionButton(zoomTools, "scan", "适应窗口  Ctrl + 0", Fit, 32, null, 15);
            zoomText = ActionButton(zoomTools, null, "原始大小 / 适应窗口  空格键", delegate { ToggleZoom(null); }, 62, "100%");
            zoomText.Content = zoomLabel;
            zoomText.Height = 24;
            zoomText.Background = Brushes.Transparent;
            ActionButton(zoomTools, "zoom-out", "缩小  −", delegate { Zoom(ZoomFactor() / 1.25, null); }, 30, null, 15);
            zoomTools.Children.Add(scale);
            scale.Template = (ControlTemplate)Resources["ZoomTemplate"];
            AutomationProperties.SetName(scale, "缩放比例");
            scale.ValueChanged += delegate
            {
                if (!syncZoom)
                    Zoom(Math.Pow(2, scale.Value), null);
            };
            ActionButton(zoomTools, "zoom-in", "放大  +", delegate { Zoom(ZoomFactor() * 1.25, null); }, 30, null, 15);
        }

        void FitFolderAddress()
        {
            string path = folderAddress.ToolTip as string;
            double width = folderAddress.ActualWidth;
            if (width < 60 || string.IsNullOrEmpty(path)) { folderAddress.Text = ""; return; }
            string prefix = summary.IsVisible && summary.Text.Length > 0 ? "    ·    " : "";
            string drive = Path.GetPathRoot(path);
            string text = path;
            // Keep complete trailing folder names whenever the middle needs eliding.
            for (int start = drive.Length; ;)
            {
                var run = new FormattedText(prefix + text, System.Globalization.CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight, new Typeface(folderAddress.FontFamily, FontStyles.Normal,
                    FontWeights.Normal, FontStretches.Normal), folderAddress.FontSize, Dim, Dpi);
                if (run.Width + 2 <= width) break;
                int next = path.IndexOf('\\', start);
                if (next < 0) { text = "…\\" + PhotoLibrary.FolderName(path); break; }
                text = drive + "…" + path.Substring(next);
                start = next + 1;
            }
            folderAddress.Text = prefix + text;
        }

        string readout = "", memory = "";
        void UpdateMeter()
        {
            bool narrow = root.ActualWidth < 765;
            meter.FontSize = narrow ? 10.5 : 11.5;
            meter.MaxWidth = narrow ? 128 : root.ActualWidth < 900 ? 212 : 244;
            meter.Text = "读取  " + readout + (narrow ? "\n" : "     ") + "内存  " + memory;
        }

        static void ShowTool(UIElement control, bool visible)
        {
            control.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }

        void AdaptLayout()
        {
            double w = root.ActualWidth, h = root.ActualHeight;
            if (w <= 0 || h <= 0) return;
            UpdateMeter();
            message.MaxWidth = Math.Max(120, w - 36);
            bool any = photos.Count > 0;
            ShowTool(openPhoto, any && w >= 805);
            ShowTool(deleteButton, any && w >= 950);
            ShowTool(reviewButton, any && w >= 865);
            ShowTool(infoButton, any && w >= 675);
            ShowTool(rotateButton, any && w >= 625);
            ShowTool(favorite, any && w >= 570);
            ShowTool(screenButton, any && w >= 540);
            foreach (var line in tools.Children.OfType<Border>())
                ShowTool(line, any && w >= 570);
            foreach (var button in windowButtons)
                button.Width = w < 660 ? 34 : 46;
            filename.MaxWidth = Math.Max(0, w - 950);
            ShowTool(filename, w >= 1030);
            ShowTool(summary, w >= 995);
            photoStatus.Width = Math.Max(0, w / 2 - 84);
            summary.MaxWidth = Math.Max(0, w / 2 - 282);
            position.MaxWidth = Math.Min(140, Math.Max(50, w / 2 - 177));
            ShowTool(scale, w >= 790);
            ShowTool(fitButton, w >= 575);
            captureStatus.Width = Math.Max(0, w / 2 - 76);
            ShowTool(capture, w >= 995);
            UpdateCapture(Current == null ? null : Current.Data);
            ResizeStrip(w, h);
            PlacePanel();
        }

        void Welcome()
        {
            var series = new Grid();
            emptyView.Children.Add(series);
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("cover"))
            {
                var cover = System.Windows.Media.Imaging.BitmapFrame.Create(stream, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                Place(series, new Image { Source = cover, Stretch = Stretch.Uniform });
            }

            var seams = Place(series, new Grid());
            for (int i = 0; i < 3; i++)
                seams.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 1; i < 3; i++)
                Grid.SetColumn(Place(seams, new Border { Width = 6, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-3, 0, 0, 0), Background = Background }), i);
            var caption = new Grid
            {
                Margin = new Thickness(0, 17, 0, 0)
            };
            emptyView.Children.Add(caption);
            var name = Place(caption, new StackPanel { HorizontalAlignment = HorizontalAlignment.Left });
            emptyTitle.FontWeight = FontWeights.SemiBold;
            name.Children.Add(emptyTitle);
            var entry = Place(caption, Line(HorizontalAlignment.Right));
            var hint = Label("可同时拖入多个文件夹或照片", 13, Dim);
            hint.Margin = new Thickness(1, 4, 0, 0);
            name.Children.Add(hint);
            var single = ActionButton(entry, null, "打开照片  Ctrl + O", OpenFile, 90, "打开照片");
            single.Height = 37;
            single.Background = Ink("#2B2B2E");
            var choose = ActionButton(entry, null, "打开文件夹  Ctrl + Shift + O", OpenFolder, 119, "打开文件夹");
            choose.Height = 37;
            choose.Margin = new Thickness(9, 0, 0, 0);
            choose.Background = White;
            var row = Line(HorizontalAlignment.Center);
            row.Children.Add(Icon("folder-open", 17, Background));
            var text = Label("打开文件夹", 13, Background);
            text.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(text);
            choose.Content = row;
            emptyView.Margin = new Thickness(0, 0, 0, 35);
            photoArea.SizeChanged += delegate
            {
                double available = photoArea.ActualWidth;
                double target = Math.Min(available * .71, (photoArea.ActualHeight - 145) * 3);
                emptyView.Width = Math.Min(Math.Max(1, available - 36), Math.Max(365, Math.Min(780, target)));
            };
            emptyView.SizeChanged += delegate
            {
                hint.Visibility = emptyView.ActualWidth < 510 ? Visibility.Collapsed : Visibility.Visible;
            };
        }

        void Arrow(bool next)
        {
            var arrow = ActionButton(photoArea, next ? "chevron-right" : "chevron-left", next ? "下一张" : "上一张", delegate { Move(next ? 1 : -1); }, 38, null, 24);
            arrow.HorizontalAlignment = next ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            arrow.Height = 55;
            arrow.Margin = new Thickness(14, 0, 14, 0);
            arrow.Background = Ink("#9510100F");
            arrow.Opacity = 0;
            arrow.MouseEnter += delegate
            {
                if (Current != null && !fullScreen)
                    arrow.Opacity = 1;
            };
            arrow.MouseLeave += delegate { arrow.Opacity = 0; };
        }

        bool PrepareMenu(Button anchor, StackPanel items, double maxHeight)
        {
            if (menu != null && menu.IsOpen)
            {
                menu.IsOpen = false;
                return false;
            }
            TextBlock.SetFontFamily(items, FontFamily);
            menu = new Popup
            {
                PlacementTarget = anchor,
                Placement = PlacementMode.Bottom,
                StaysOpen = false,
                AllowsTransparency = true,
                Child = new Border
                {
                    Background = Ink("#29292C"),
                    BorderBrush = Ink("#444447"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(5),
                    Child = new ScrollViewer
                    {
                        Content = items,
                        MaxHeight = Math.Min(maxHeight, Math.Max(150, Math.Min(root.ActualHeight - 68, SystemParameters.WorkArea.Height - 80))),
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
                    }
                }
            };
            items.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Escape) return;
                e.Handled = true;
                menu.IsOpen = false;
            };
            menu.Closed += delegate { FocusViewer(); };
            return true;
        }

        void MenuItem(StackPanel items, string symbol, string title, string key, Action action)
        {
            var button = ActionButton(items, null, title, delegate
            {
                menu.IsOpen = false;
                action();
            }, 246);
            var row = new Grid { Width = 220 };
            Place(row, Icon(symbol, 16)).HorizontalAlignment = HorizontalAlignment.Left;
            Place(row, Label(title)).Margin = new Thickness(28, 0, 94, 0);
            var right = Place(row, Label(key, 11.5, Dim));
            right.HorizontalAlignment = HorizontalAlignment.Right;
            right.MaxWidth = 92;
            button.Content = row;
        }

        void PhotoMenuItems(StackPanel items)
        {
            MenuItem(items, "image", "打开照片…", KeyHint("file"), OpenFile);
            MenuItem(items, "images", "添加照片…", KeyHint("addFile"), AddFiles);
        }

        void ShowPhotos()
        {
            var items = new StackPanel();
            if (!PrepareMenu(openPhoto, items, 272)) return;
            PhotoMenuItems(items);
            menu.IsOpen = true;
            ((Button)items.Children[0]).Focus();
        }

        void ShowMenu()
        {
            var items = new StackPanel();
            if (!PrepareMenu(more, items, double.PositiveInfinity)) return;
            Action<string, string, string, Action> add = (symbol, title, key, action) =>
                MenuItem(items, symbol, title, key, action);
            if (Current != null)
            {
                if (!openPhoto.IsVisible) PhotoMenuItems(items);
                if (Current.Partner != null)
                    add("file-image", PairCommand, KeyHint("pair"), SwapPair);
                if (RawPreview.Supports(Current.FileName))
                    add("file-image", RawCommand, KeyHint("raw"), InspectRaw);
                if (!Current.IsCamera && !favorite.IsVisible)
                    add("heart", "收藏", KeyHint("favorite"), ToggleFavorite);
                if (!rotateButton.IsVisible)
                    add("rotate-ccw", "向左旋转预览", KeyHint("rotate"), Rotate);
                if (!infoButton.IsVisible)
                    add("info", "照片信息", KeyHint("info"), Info);
                if (!screenButton.IsVisible)
                    add("expand", "全屏", KeyHint("screen"), Fullscreen);
                if (!fitButton.IsVisible)
                    add("scan", "适应窗口", KeyHint("fit"), Fit);
                if (!Current.IsCamera && reviewButton.Visibility != Visibility.Visible)
                    add("image", "AI 审片", KeyHint("review"), Review);
                add("images", Comparing ? "退出对比" : "与下一张对比", KeyHint("compare"), CompareNext);
                add("panels-top-left", showGraph ? "隐藏直方图" : "显示直方图", KeyHint("graph"), ToggleGraph);
                add("scan", hdr ? "关闭 HDR 预览" : "开启 HDR 预览", KeyHint("hdr"), ToggleHdr);
                add("layers", "切换直方图通道", KeyHint("channel"), CycleGraph);
                if (!Current.IsCamera)
                {
                    add("image", "压缩导出…", KeyHint("save"), Compress);
                    add("copy", "复制照片", KeyHint("copy"), Copy);
                    add("share-2", "分享", "", Share);
                    add("printer", "打印", KeyHint("print"), Print);
                    add("external-link", "打开方式", "", OpenWith);
                    add("folder", "在文件夹中显示", KeyHint("reveal"), Reveal);
                    add("trash-2", "移到回收站", KeyHint("delete"), Recycle);
                    add("star", "清除评分", KeyHint("star0"), delegate { Rate(0); });
                }
            }

            add("settings-2", "设置", KeyHint("settings"), Settings);
            add("heart", "查看本机收藏", "", OpenFavorites);
            add("keyboard", "键盘与鼠标", KeyHint("keys"), ShowShortcuts);
            add("info", "关于 Luce", "", Help);
            menu.IsOpen = true;
            ((Button)items.Children[0]).Focus();
        }
    }
}
