using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Luce
{
    partial class Viewer
    {
        enum PanelMode { None, Info, Settings, Keys, Connection, Review, Compress, About, License, Stacks }

        readonly Grid photoArea = new Grid { ClipToBounds = true };
        readonly StackPanel panelHeader = new StackPanel();
        StackPanel fields;
        ScrollViewer panelScroll;

        void BuildPanelBody()
        {
            fields = new StackPanel { Margin = new Thickness(15, 4, 15, 16) };
            panelScroll = Place(panelBody, new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Focusable = false,
                Content = fields
            });
        }

        Border details;
        Button settingsButton;
        PanelMode panelMode;
        double panelWidth;
        bool animateDock;

        void BuildInspector()
        {
            BuildPanelBody();
            var shell = new DockPanel { MaxWidth = 480 };
            DockPanel.SetDock(panelHeader, Dock.Top);
            shell.Children.Add(panelHeader);
            shell.Children.Add(panelBody);
            details = Place(stage, new Border
            {
                Background = Ink("#1D1D1F"),
                BorderBrush = Ink("#363639"),
                Child = shell,
                Visibility = Visibility.Collapsed
            });
            details.Resources[typeof(ScrollBar)] = (Style)Resources["PanelScrollStyle"];
        }

        void ClearFields()
        {
            CancelStacks();
            displayStatus = cacheStatus = progressText = updateStatus = null;
            graphSwitch = hdrSwitch = null;
            channelButtons = null;
            fields.Children.Clear();
        }

        void UpdatePanelSelection()
        {
            if (panelMode == PanelMode.Compress || photoArea.Visibility == Visibility.Hidden) ClosePanel();
            else if (panelMode == PanelMode.Review) UpdateReviewSelection();
        }

        // The outgoing page is clipped to the body and cannot receive input. Drop it when
        // the transition ends or a newer click interrupts it. Never retain a password field.
        readonly Grid panelBody = new Grid { ClipToBounds = true };
        ScrollViewer outgoing;

        void ClearOutgoing()
        {
            if (outgoing == null) return;
            panelBody.Children.Remove(outgoing);
            outgoing = null;
        }

        void SwitchPage(PanelMode previous, PanelMode next)
        {
            ClearOutgoing();
            if (!Motion.Enabled || previous == PanelMode.None || previous == next) return;
            int direction = PageDirection(previous, next);
            if (fields.Children.Count != 0)
            {
                var old = panelScroll;
                old.IsHitTestVisible = false;
                KeyboardNavigation.SetTabNavigation(old, KeyboardNavigationMode.None);
                outgoing = old;
                BuildPanelBody();
                Motion.Slide(old, -direction * 34, Motion.Page, true, delegate
                {
                    if (outgoing == old) ClearOutgoing();
                });
            }
            Motion.Slide(panelScroll, direction * 34, Motion.Page, false);
        }

        void OpenPanel(PanelMode mode, int width)
        {
            Stop();
            if (fullScreen) Fullscreen();
            var previous = panelMode;
            panelMode = mode;
            LeaveConnectionForm(mode);
            EndRecording();
            SwitchPage(previous, mode);
            ClearFields();
            panelWidth = width;
            details.Visibility = Visibility.Visible;
            details.IsHitTestVisible = true;
            settingsButton.Background = IsPreference(mode) ? Subtle : Brushes.Transparent;
            PlacePanel(previous != mode);
            if (previous != mode)
            {
                panelScroll.ScrollToTop();
                if (previous == PanelMode.None)
                {
                    Motion.Slide(panelScroll, 0, 0, false);
                    SlidePanel(mode == PanelMode.Info && photoArea.IsVisible, false);
                }
            }
            if (!tabs.IsKeyboardFocusWithin || Mouse.PrimaryDevice == InputManager.Current.MostRecentInputDevice)
                FocusViewer();
        }

        void SlidePanel(bool followEdge, bool leaving)
        {
            if (followEdge) animateDock = false;
            Motion.Slide(details, followEdge ? panelWidth : panelWidth * .24, leaving ? Motion.Close : Motion.Panel,
                leaving, leaving ? (Action)FinishClosing : null, followEdge ? photoArea : null);
        }

        void PlacePanel(bool animate = false)
        {
            bool open = panelMode != PanelMode.None;
            double minimum = Comparing ? 480 : photos.Count == 0 ? 410 : 265;
            bool compact = open && stage.ActualWidth - panelWidth < minimum;
            details.Width = compact ? double.NaN : panelWidth;
            details.HorizontalAlignment = compact ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
            details.BorderThickness = new Thickness(compact ? 0 : 1, 0, 0, 0);
            double margin = open && !compact ? panelWidth : 0;
            if (((Thickness)photoArea.GetAnimationBaseValue(MarginProperty)).Right != margin)
            {
                photoArea.BeginAnimation(MarginProperty, null);
                animateDock = animate && !Comparing && !compact && photoArea.IsVisible && picture.Source != null;
                photoArea.Margin = new Thickness(0, 0, margin, 0);
            }
            photoArea.Visibility = compact ? Visibility.Hidden : Visibility.Visible;
        }

        void ClosePanel()
        {
            ClosePanel(true);
        }

        void ClosePanel(bool animate)
        {
            CancelStacks();
            var old = panelMode;
            bool followEdge = old == PanelMode.Info && photoArea.IsVisible;
            panelMode = PanelMode.None;
            ClearOutgoing();
            EndRecording();
            LeaveConnectionForm(PanelMode.None);
            FocusViewer();
            settingsButton.Background = Brushes.Transparent;
            details.IsHitTestVisible = false;
            PlacePanel(animate);
            if (animate && old != PanelMode.None && Motion.Enabled)
            {
                SlidePanel(followEdge, true);
            }
            else
            {
                photoArea.BeginAnimation(MarginProperty, null);
                Motion.Slide(details, 0, 0, false);
                FinishClosing();
            }
        }

        void FinishClosing()
        {
            if (panelMode != PanelMode.None) return;
            details.Visibility = Visibility.Collapsed;
            ClearFields();
            panelHeader.Children.Clear();
        }

        void BackOrClose()
        {
            if (panelMode == PanelMode.License) Help();
            else if (panelMode == PanelMode.Connection && returnToReview) ShowReview();
            else ClosePanel();
        }

        void PanelHeading(string title, Action back = null)
        {
            panelHeader.Children.Clear();
            var head = new Grid { Height = 48, Margin = new Thickness(12, 0, 10, 0) };
            if (back != null)
                ActionButton(head, "chevron-left", "返回  Esc", back, 28, null, 16).HorizontalAlignment = HorizontalAlignment.Left;
            var heading = Place(head, Label(title, 15));
            heading.Margin = new Thickness(back == null ? 9 : 34, 0, 36, 0);
            heading.FontWeight = FontWeights.Medium;
            ActionButton(head, "x", back == null ? "关闭  Esc" : "关闭", ClosePanel, 30, null, 16).HorizontalAlignment = HorizontalAlignment.Right;
            panelHeader.Children.Add(head);
        }

        void Section(string title)
        {
            if (fields.Children.Count > 0)
                fields.Children.Add(new Border { Height = 1, Margin = new Thickness(6, 15, 6, 0), Background = Ink("#353538") });
            var label = Label(title, 12, Dim);
            label.Margin = new Thickness(6, 15, 6, 6);
            fields.Children.Add(label);
        }

        TextBlock Caption(string value)
        {
            var text = Label(value, 12, Dim);
            text.Margin = new Thickness(5, 10, 5, 6);
            text.TextWrapping = TextWrapping.Wrap;
            text.LineHeight = 18;
            fields.Children.Add(text);
            return text;
        }

        static Grid SettingRow(string title, FrameworkElement value)
        {
            var row = new Grid { Margin = new Thickness(6, 0, 6, 0), MinHeight = 32 };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Place(row, Label(title)).Margin = new Thickness(0, 0, 8, 0);
            if (value != null)
            {
                value.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(Place(row, value), 1);
            }
            return row;
        }

        Button RowButton(string title, FrameworkElement value, Action click)
        {
            var button = ActionButton(fields, null, title, click, double.NaN);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Content = SettingRow(title, value);
            return button;
        }

        Button Option(string title, string icon, Action click)
        {
            return RowButton(title, icon == null ? null : Icon(icon, 16, icon == "check" ? Accent : Dim), click);
        }

        TextBox Entry(string value)
        {
            var box = new TextBox
            {
                Text = value ?? "",
                Background = Ink("#141416"),
                Foreground = White,
                CaretBrush = White,
                BorderThickness = new Thickness(1),
                BorderBrush = Ink("#3B3B40"),
                FontSize = 13,
                Padding = new Thickness(9, 7, 9, 7),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            fields.Children.Add(box);
            return box;
        }

        Button Primary(string name, Action action)
        {
            var button = ActionButton(fields, null, name, action, double.NaN);
            button.Content = Label(name, 13, Background);
            button.Background = White;
            button.Margin = new Thickness(0, 14, 0, 4);
            button.Height = 37;
            return button;
        }

        static readonly Brush SelectedSegment = Ink("#38383C");

        static void SelectChoice(Button[] buttons, int selected)
        {
            for (int i = 0; i < buttons.Length; i++)
            {
                buttons[i].Background = i == selected ? SelectedSegment : Brushes.Transparent;
                buttons[i].Foreground = i == selected ? White : Dim;
            }
        }

        Button[] Choices(string[] names, int selected, Action<int> choose)
        {
            var line = new UniformGrid { Rows = 1 };
            fields.Children.Add(new Border
            {
                Background = Ink("#131315"), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(3), Margin = new Thickness(4, 4, 4, 5), Child = line
            });
            var buttons = new Button[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                int id = i;
                var button = ActionButton(line, null, names[i], () => choose(id), double.NaN);
                button.Content = names[i];
                button.FontSize = 12;
                button.Height = 27;
                buttons[i] = button;
            }
            SelectChoice(buttons, selected);
            return buttons;
        }
    }
}
