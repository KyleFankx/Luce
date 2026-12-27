using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Luce
{
    partial class Viewer
    {
        readonly ScrollViewer film = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false
        };
        readonly Canvas track = new Canvas { Height = 53, Background = Brushes.Transparent };
        readonly Dictionary<int, FilmTile> cells = new Dictionary<int, FilmTile>();
        const int MaxPitch = 272;
        readonly Border stripGrip = new Border
        {
            Height = 8, Margin = new Thickness(0, -5, 0, 0), VerticalAlignment = VerticalAlignment.Top,
            Background = Brushes.Transparent, Cursor = Cursors.SizeNS, ToolTip = "上下拖动调整胶片带，双击恢复默认",
            Child = new Border { Height = 1, Background = Dim, Opacity = 0 }
        };
        int pitch = 75, preferredPitch;
        bool resizingStrip;
        double dragStart, stripAnchor, anchorX;
        double stripOffset;
        bool showStrip = true, centerAfterResize;
        int FirstVisible { get { return film.IsVisible ? Math.Max(0, (int)(film.HorizontalOffset / pitch) - 1) : 0; } }

        int LastVisible
        {
            get
            {
                return film.IsVisible ? Math.Min(photos.Count, FirstVisible + (int)(film.ActualWidth / pitch) + 4) : 0;
            }
        }

        sealed class FilmTile : Border
        {
            static readonly Brush Active = Ink("#343438"), Inactive = Ink("#1B1B1D");
            readonly Image image = new Image { Stretch = Stretch.Uniform };
            readonly TextBlock score = Label("", 9, Yellow);
            public readonly Photo Item;
            int turns;
            public FilmTile(Photo photo)
            {
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                Item = photo;
                BorderThickness = new Thickness(1.5);
                CornerRadius = new CornerRadius(1);
                Cursor = Cursors.Hand;
                score.IsHitTestVisible = false;
                score.HorizontalAlignment = HorizontalAlignment.Left;
                score.VerticalAlignment = VerticalAlignment.Bottom;
                score.Background = Ink("#DA151513");
                score.Padding = new Thickness(3, 0, 3, 1);
                Child = new Grid
                {
                    ClipToBounds = true,
                    Children =
                    {
                        image,
                        score
                    }
                };
            }

            public void Update(bool selected, bool compared, bool liked, ModifierKeys modifier)
            {
                BorderBrush = selected ? White : compared ? Yellow : Brushes.Transparent;
                Background = selected ? Active : Inactive;
                ToolTip = Item.FileName + (Item.Partner == null ? "" : "\n" + Item.Partner.Name) + "   ·   " + ModifierName(modifier) + " + 单击对比" +
                    (Item.IsCamera ? "" : Item.Partner == null ? "   ·   拖出原文件" : "   ·   拖出格式见星级分组");
                image.Source = Item.Inspection == null ? Item.Thumb : Item.Inspection.Thumbnail;
                if (turns != Item.Turns)
                {
                    turns = Item.Turns;
                    image.LayoutTransform = turns == 0 ? Transform.Identity : new RotateTransform(90 * turns);
                }

                score.Text = Item.Broken ? "无法预览" : (Item.Partner == null ? "" : "J+R ") + (liked ? "♥ " : "") + new string('★', Item.Jpeg.Stars);
                score.Visibility = score.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        void BuildFilmstrip()
        {
            film.Template = (ControlTemplate)Resources["FilmTemplate"];
            film.Resources[typeof(ScrollBar)] = (Style)Resources["FilmScrollStyle"];
            film.Content = track;
            stripGrip.SetBinding(VisibilityProperty, new System.Windows.Data.Binding("Visibility") { Source = film });
            stripGrip.MouseEnter += delegate { stripGrip.Child.Opacity = .65; };
            stripGrip.MouseLeave += delegate { stripGrip.Child.Opacity = 0; };
            stripGrip.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                e.Handled = true;
                // Keep the centre of the visible strip stable even after a manual scroll.
                anchorX = Math.Min(film.ActualWidth, track.Width) / 2;
                stripAnchor = (stripOffset + anchorX) / pitch;
                if (e.ClickCount == 2)
                {
                    preferredPitch = 0;
                    ResizeStrip(root.ActualWidth, root.ActualHeight);
                    ScrollStripTo(stripAnchor * pitch - anchorX);
                    SavePreferences();
                    return;
                }
                dragStart = e.GetPosition(root).Y + pitch / 1.5;
                resizingStrip = stripGrip.CaptureMouse();
            };
            stripGrip.MouseMove += delegate(object sender, MouseEventArgs e)
            {
                if (!resizingStrip) return;
                SetStripSize((int)Math.Round((dragStart - e.GetPosition(root).Y) * 1.5));
            };
            stripGrip.MouseLeftButtonUp += delegate { stripGrip.ReleaseMouseCapture(); };
            stripGrip.LostMouseCapture += delegate
            {
                if (!resizingStrip) return;
                resizingStrip = false;
                centerAfterResize = false;
                SavePreferences();
                Plan();
            };
            film.ScrollChanged += delegate
            {
                stripOffset = film.HorizontalOffset;
                PaintStrip();
                if (!resizingStrip) Plan();
            };
            film.PreviewMouseWheel += delegate (object s, MouseWheelEventArgs e)
            {
                centerAfterResize = false;
                ScrollStripTo(stripOffset - e.Delta * 1.7);
                e.Handled = true;
            };
        }

        void ResetStrip()
        {
            cells.Clear();
            track.Children.Clear();
            track.Width = photos.Count * pitch;
        }

        void SetStripSize(int size)
        {
            int max = Math.Min(MaxPitch, (int)(root.ActualHeight * .48));
            preferredPitch = Math.Max(48, Math.Min(max, size));
            ResizeStrip(root.ActualWidth, root.ActualHeight);
        }

        void ResizeStrip(double width, double height)
        {
            int next = preferredPitch == 0
                ? Math.Min(width < 660 ? 60 : 75, Math.Max(54, (int)Math.Round(height * .105)))
                : Math.Max(48, Math.Min(preferredPitch, (int)(height * .48)));
            if (next == pitch) return;
            pitch = next;
            track.Height = Math.Round((pitch - 2) * 2.0 / 3) + 4;
            track.Width = photos.Count * pitch;
            foreach (var cell in cells) SizeTile(cell.Value, cell.Key);
            if (resizingStrip) ScrollStripTo(stripAnchor * pitch - anchorX);
            PaintStrip();
        }

        void SizeTile(FilmTile tile, int target)
        {
            tile.Width = pitch - 2;
            tile.Height = track.Height - 4;
            Canvas.SetLeft(tile, pitch * target + 1);
            Canvas.SetTop(tile, 3);
        }

        void ScrollStripTo(double offset)
        {
            // WPF commits HorizontalOffset after layout. Accumulate wheel input between frames.
            stripOffset = Math.Max(0, Math.Min(offset, track.Width - film.ActualWidth));
            film.ScrollToHorizontalOffset(stripOffset);
        }

        void CenterStrip()
        {
            if (index >= 0 && film.IsVisible && film.ActualWidth > 0)
                ScrollStripTo(pitch * (index + 0.5) - film.ActualWidth / 2);
        }

        FilmTile CreateTile(int target)
        {
            var tile = new FilmTile(photos[target]);
            SizeTile(tile, target);
            tile.MouseLeftButtonDown += delegate (object sender, MouseButtonEventArgs e)
            {
                Stop();
                if (Keyboard.Modifiers == compareModifier)
                    TogglePane(target);
                else
                {
                    if (target != index || Navigating)
                        Select(target, panes.Any(p => p.Index == target));
                    if (Keyboard.Modifiers == ModifierKeys.None)
                        BeginPhotoDrag(tile, e, tile.Item);
                }
                e.Handled = true;
            };
            track.Children.Add(tile);
            cells.Add(target, tile);
            return tile;
        }

        void UpdateCell(int i, FilmTile tile)
        {
            tile.Update(i == index, panes.Any(q => q.Index == i), favorites.Contains(tile.Item.FileName), compareModifier);
        }

        void RefreshThumbnail(Photo photo)
        {
            foreach (var pair in cells)
                if (pair.Value.Item == photo)
                    UpdateCell(pair.Key, pair.Value);
        }

        void PaintStrip()
        {
            if (!film.IsVisible || index < 0) return;
            int first = FirstVisible, stop = LastVisible;
            foreach (var old in cells.Keys.Where(i => i < first || i >= stop).ToArray())
            {
                track.Children.Remove(cells[old]);
                cells.Remove(old);
            }

            for (int i = first; i < stop; i++)
            {
                FilmTile tile;
                if (!cells.TryGetValue(i, out tile))
                    tile = CreateTile(i);
                UpdateCell(i, tile);
            }
        }

        void ToggleStrip()
        {
            showStrip = !showStrip;
            film.Visibility = showStrip && !fullScreen && Current != null ? Visibility.Visible : Visibility.Collapsed;
            stripButton.Background = showStrip ? Brushes.Transparent : Subtle;
            ScheduleResize();
        }
    }
}
