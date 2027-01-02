using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Luce
{
    partial class Viewer
    {
        const int PreferenceWidth = 364;
        static readonly PanelMode[] Pages = { PanelMode.Settings, PanelMode.Keys, PanelMode.Connection, PanelMode.About };
        readonly Grid tabs = new Grid { Height = 38, Margin = new Thickness(10, 0, 10, 0) };
        readonly Button[] tabButtons = new Button[Pages.Length];
        readonly Border tabMark = new Border
        {
            Width = 30, Height = 2, Background = Yellow, CornerRadius = new CornerRadius(1),
            VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false
        };
        ToggleButton graphSwitch, hdrSwitch;
        Button[] channelButtons;
        string PreloadText
        {
            get
            {
                int embedded = cache.EmbeddedCount, failed = cache.FailedCount;
                if (cache.RenderTarget == 0) return "未打开照片";
                return "已加载 " + cache.LoadedCount + " / " + cache.LoadTarget + "    ·    画面就绪 " + cache.Ready + " / " + cache.RenderTarget +
                    "\n缓存 " + (cache.Used / 1073741824.0).ToString("0.00") + " / " +
                    (cache.Capacity / 1073741824.0).ToString("0.00") + " GiB    ·    含当前画面" +
                    (embedded > 0 ? "\n其中 " + embedded + " 张 RAW 使用机内预览" : "") +
                    (failed > 0 ? "\n有 " + failed + " 张读取或解码失败" : "") +
                    (cache.Policy.Automatic ? "\n当前预加载    前 " + cache.Before + "    后 " + cache.After : "") +
                    (cache.RenderLimited || cache.ReadLimited ? "\n" + cache.LimitReason +
                        (cache.RenderLimited ? "，已缩小预渲染范围" : "，已缩小文件预读范围") : "");
            }
        }

        static bool IsPreference(PanelMode mode)
        {
            return mode == PanelMode.License || Array.IndexOf(Pages, mode) >= 0;
        }

        static int PageDirection(PanelMode previous, PanelMode next)
        {
            if (previous == PanelMode.License) return -1;
            if (next == PanelMode.License) return 1;
            return Array.IndexOf(Pages, next) < Array.IndexOf(Pages, previous) ? -1 : 1;
        }

        void Settings()
        {
            if (IsPreference(panelMode)) ClosePanel();
            else ShowSettings();
        }

        void BuildTabs()
        {
            string[] labels = { "预览", "快捷键", "AI 接口", "关于" };
            Action[] show = { ShowSettings, RenderShortcuts, ConfigureAI, Help };
            for (int i = 0; i < Pages.Length; i++)
            {
                int id = i;
                tabs.ColumnDefinitions.Add(new ColumnDefinition());
                var button = ActionButton(tabs, null, labels[i], delegate
                {
                    if (panelMode != Pages[id]) show[id]();
                }, double.NaN);
                button.Height = 30;
                button.Margin = new Thickness(2, 0, 2, 6);
                button.Content = labels[i];
                button.FontSize = 13;
                Grid.SetColumn(button, i);
                tabButtons[i] = button;
            }
            tabs.Children.Add(tabMark);
        }

        void OpenPreferences(PanelMode page)
        {
            int previous = Array.IndexOf(Pages, panelMode);
            int active = Array.IndexOf(Pages, page);
            OpenPanel(page, PreferenceWidth);
            if (tabs.Parent == null)
            {
                PanelHeading("设置");
                if (tabs.Children.Count == 0) BuildTabs();
                panelHeader.Children.Add(tabs);
                panelHeader.Children.Add(new Border { Background = Ink("#353538"), Height = 1 });
            }
            for (int i = 0; i < tabButtons.Length; i++)
            {
                var tab = tabButtons[i];
                tab.Foreground = active == i ? White : Dim;
                tab.FontWeight = active == i ? FontWeights.Medium : FontWeights.Normal;
                AutomationProperties.SetItemStatus(tab, active == i ? "当前页" : "");
            }
            if (previous == active) return;
            // Interrupt an in-flight transition at its rendered position, even on rapid clicks.
            double offset = tabMark.RenderTransform.Value.OffsetX;
            Grid.SetColumn(tabMark, active);
            var shift = new TranslateTransform();
            tabMark.RenderTransform = shift;
            if (previous >= 0 && Motion.Enabled)
            {
                double delta = (previous - active) * tabs.ActualWidth / Pages.Length;
                shift.BeginAnimation(TranslateTransform.XProperty, Motion.Tween(delta + offset, 0, Motion.Mark));
            }
        }

        ToggleButton Switch(string title, string command, Action toggle)
        {
            var button = new ToggleButton
            {
                Content = SettingRow(title, command == null ? null : Label(KeyHint(command), 11.5, Dim)),
                Template = (ControlTemplate)Resources["SwitchTemplate"],
                Height = 36, Cursor = Cursors.Hand, Foreground = White
            };
            AutomationProperties.SetName(button, title);
            button.Click += delegate { toggle(); };
            fields.Children.Add(button);
            return button;
        }

        void UpdatePreviewControls()
        {
            if (panelMode != PanelMode.Settings || graphSwitch == null) return;
            graphSwitch.IsChecked = showGraph;
            hdrSwitch.IsChecked = hdr;
            foreach (var button in channelButtons) button.IsEnabled = showGraph;
            SelectChoice(channelButtons, channel);
        }

        TextBlock StatusRow(string title, string value)
        {
            var text = Label(value, 12.5, Dim);
            text.MaxWidth = 205;
            text.TextWrapping = TextWrapping.Wrap;
            text.TextAlignment = TextAlignment.Right;
            fields.Children.Add(SettingRow(title, text));
            return text;
        }

        void ShowSettings()
        {
            OpenPreferences(PanelMode.Settings);
            Section("画面");
            graphSwitch = Switch("直方图", "graph", ToggleGraph);
            channelButtons = Choices(channels, channel, delegate (int selected)
            {
                channel = selected;
                UpdateGraph();
                SavePreferences();
                UpdatePreviewControls();
            });
            hdrSwitch = Switch("HDR 色调映射预览", "hdr", ToggleHdr);
            hdrSwitch.IsEnabled = Current != null;
            var pairs = Switch("合并同名 JPG 和 RAW", null, TogglePairs);
            pairs.IsChecked = mergePairs;
            pairs.ToolTip = "一对一合并，优先 JPG。打星同步写入 JPG 与 RAW 的 XMP。";
            if (mergePairs)
            {
                var across = Switch("允许跨文件夹配对", null, () => SetPairMode(true, !acrossFolders));
                across.IsChecked = acrossFolders;
                across.ToolTip = "同目录优先。仅在列表中同名 JPG 和 RAW 各有一份时跨目录合并，评分同步写入。";
            }
            var lens = Switch("RAW 镜头配置文件校正", null, delegate
            {
                lensCorrection = !lensCorrection;
                SavePreferences();
                CheckDisplay();
            });
            lens.IsChecked = lensCorrection;
            lens.ToolTip = "只使用 RAW 自带的畸变和暗角数据，缺少的项目保持原样。原文件不变。";
            UpdatePreviewControls();

            Section("照片源色彩空间");
            var options = new Button[ColorPipeline.Names.Length];
            var checks = new FrameworkElement[options.Length];
            for (int i = 0; i < options.Length; i++)
            {
                int space = i;
                string title = space == 0 ? "自动识别 ICC / EXIF" : ColorPipeline.Names[space];
                checks[i] = Icon("check", 16, Yellow);
                options[i] = RowButton(title, checks[i], delegate
                {
                    if (sourceSpace == space) return;
                    sourceSpace = space;
                    SavePreferences();
                    CheckDisplay();
                    MarkSource(options, checks);
                });
            }
            MarkSource(options, checks);
            Section("当前环境");
            displayStatus = StatusRow("显示器配置", cache.Colors.DisplayName);
            PreloadControls();
        }

        void PreloadControls()
        {
            var policy = cache.Policy;
            var load = Line(HorizontalAlignment.Right);
            var render = Line(HorizontalAlignment.Right);
            var before = PreloadCount(load, "前", policy.BeforeCount, "预加载");
            var after = PreloadCount(load, "后", policy.AfterCount, "预加载");
            var left = PreloadCount(render, "前", policy.RenderBefore, "原图预渲染");
            var right = PreloadCount(render, "后", policy.RenderAfter, "原图预渲染");
            fields.Children.Add(SettingRow("预加载", load));
            fields.Children.Add(SettingRow("原图预渲染", render));
            render.ToolTip = "提前解码为原始分辨率。预渲染范围不超过预加载范围，设为 0 时仍解码当前照片和对比照片。";
            load.ToolTip = "提前读取照片文件。尚未预渲染的照片只保留文件数据。";
            KeyboardFocusChangedEventHandler apply = delegate(object sender, KeyboardFocusChangedEventArgs e)
            {
                var old = cache.Policy;
                var next = sender == left || sender == right
                    ? old.WithCounts(true, CountValue(left, old.RenderBefore), CountValue(right, old.RenderAfter))
                    : old.WithCounts(false, CountValue(before, old.BeforeCount), CountValue(after, old.AfterCount));
                before.Text = next.BeforeCount.ToString();
                after.Text = next.AfterCount.ToString();
                left.Text = next.RenderBefore.ToString();
                right.Text = next.RenderAfter.ToString();
                if (next.BeforeCount != old.BeforeCount || next.AfterCount != old.AfterCount ||
                    next.RenderBefore != old.RenderBefore || next.RenderAfter != old.RenderAfter) ApplyPreload(next);
            };
            foreach (var box in new[] { before, after, left, right }) box.LostKeyboardFocus += apply;
            var memoryRow = Line(HorizontalAlignment.Right);
            var limit = NumberBox(cache.MemoryGiB, "缓存内存上限（GiB）");
            limit.ToolTip = "0 为自动，最多使用系统物理内存的 2/3。手动可设 1–" + OriginalMemory.MaxGiB +
                " GiB。\n优先保留当前和对比照片。右上角为进程总工作集，包含界面及解码临时内存。";
            limit.LostKeyboardFocus += delegate
            {
                int value = CountValue(limit, cache.MemoryGiB);
                if (value >= 0 && value <= OriginalMemory.MaxGiB && value != cache.MemoryGiB)
                {
                    cache.MemoryGiB = value;
                    ApplyPreload(cache.Policy);
                }
                limit.Text = cache.MemoryGiB.ToString();
            };
            memoryRow.Children.Add(Label("0 自动    ", 12, Dim));
            memoryRow.Children.Add(limit);
            memoryRow.Children.Add(Label(" GiB", 12, Dim));
            fields.Children.Add(SettingRow("缓存内存上限", memoryRow));
            Switch("慢速存储时自动扩展预加载", null, delegate
            {
                ApplyPreload(cache.Policy.Reset(!cache.Policy.Automatic));
            }).IsChecked = policy.Automatic;
            cacheStatus = Caption("");
            UpdatePreloadStatus();
        }

        static int CountValue(TextBox box, int fallback)
        {
            int n;
            return int.TryParse(box.Text, out n) ? n : fallback;
        }

        TextBox PreloadCount(StackPanel row, string side, int count, string label)
        {
            var name = Label(side, 12, Dim);
            name.Margin = new Thickness(9, 0, 6, 0);
            row.Children.Add(name);
            var box = NumberBox(count, label + side + "方张数");
            box.ToolTip = "0–" + PreloadPolicy.MaxCount + " 张，回车确认";
            row.Children.Add(box);
            row.Children.Add(Label(" 张", 12, Dim));
            return box;
        }

        TextBox NumberBox(int count, string label)
        {
            var box = new TextBox
            {
                Text = count.ToString(), Width = 44, Height = 26, MaxLength = 3,
                Background = Ink("#141416"), Foreground = White, CaretBrush = White,
                BorderBrush = Ink("#3B3B40"), VerticalContentAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center
            };
            AutomationProperties.SetName(box, label);
            box.PreviewTextInput += (s, e) => e.Handled = !System.Text.RegularExpressions.Regex.IsMatch(e.Text, "^[0-9]+$");
            box.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; FocusViewer(); } };
            return box;
        }

        void ApplyPreload(PreloadPolicy next)
        {
            cache.Policy = next;
            SavePreferences();
            Plan();
            UpdatePreloadStatus();
        }

        void UpdatePreloadStatus()
        {
            if (cacheStatus == null) return;
            cacheStatus.Text = PreloadText;
        }

        void MarkSource(Button[] options, FrameworkElement[] checks)
        {
            for (int i = 0; i < options.Length; i++)
            {
                bool active = i == sourceSpace;
                options[i].Background = active ? Subtle : Brushes.Transparent;
                AutomationProperties.SetItemStatus(options[i], active ? "已选择" : "");
                checks[i].Visibility = active ? Visibility.Visible : Visibility.Hidden;
            }
        }
    }
}
