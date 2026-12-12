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
        string PreloadText { get { return "前 " + cache.Before + " 张    后 " + cache.After + " 张"; } }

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
            var row = Line(HorizontalAlignment.Right);
            var ahead = PreloadCount(row, "前", cache.Policy.BeforeCount);
            var behind = PreloadCount(row, "后", cache.Policy.AfterCount);
            fields.Children.Add(SettingRow("预加载", row));
            Action apply = delegate
            {
                var old = cache.Policy;
                int a, b;
                if (!int.TryParse(ahead.Text, out a)) a = old.BeforeCount;
                if (!int.TryParse(behind.Text, out b)) b = old.AfterCount;
                var next = new PreloadPolicy(a, b, old.Automatic);
                ahead.Text = next.BeforeCount.ToString();
                behind.Text = next.AfterCount.ToString();
                if (next.BeforeCount != old.BeforeCount || next.AfterCount != old.AfterCount) ApplyPreload(next);
            };
            ahead.LostKeyboardFocus += delegate { apply(); };
            behind.LostKeyboardFocus += delegate { apply(); };
            Switch("慢速存储时自动扩展", null, delegate
            {
                var old = cache.Policy;
                ApplyPreload(new PreloadPolicy(old.BeforeCount, old.AfterCount, !old.Automatic));
            }).IsChecked = cache.Policy.Automatic;
            cacheStatus = Caption("");
            UpdatePreloadStatus();
        }

        TextBox PreloadCount(StackPanel row, string side, int count)
        {
            var name = Label(side, 12, Dim);
            name.Margin = new Thickness(9, 0, 6, 0);
            row.Children.Add(name);
            var box = new TextBox
            {
                Text = count.ToString(), Width = 44, Height = 26, MaxLength = 3,
                Background = Ink("#141416"), Foreground = White, CaretBrush = White,
                BorderBrush = Ink("#3B3B40"), VerticalContentAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center, ToolTip = "0–" + PreloadPolicy.MaxCount + " 张，回车确认"
            };
            AutomationProperties.SetName(box, "预加载" + side + "方张数");
            box.PreviewTextInput += (s, e) => e.Handled = !System.Text.RegularExpressions.Regex.IsMatch(e.Text, "^[0-9]+$");
            box.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; FocusViewer(); } };
            row.Children.Add(box);
            row.Children.Add(Label(" 张", 12, Dim));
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
            ShowTool(cacheStatus, cache.Policy.Automatic);
            cacheStatus.Text = "当前预加载    " + PreloadText;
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
