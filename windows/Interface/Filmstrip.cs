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
        int pitch = 75;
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
            public FilmTile(Photo photo, double width, double height)
            {
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                Item = photo;
                Width = width;
                Height = height;
                BorderThickness = new Thickness(1.5);
                CornerRadius = new CornerRadius(1);
                Cursor = Cursors.Hand;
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
                ToolTip = Item.FileName + "   ·   " + ModifierName(modifier) + " + 单击对比" +
                    (Item.IsCamera ? "" : "   ·   拖出原文件");
                image.Source = Item.Inspection == null ? Item.Thumb : Item.Inspection.Thumbnail;
                if (turns != Item.Turns)
                {
                    turns = Item.Turns;
                    image.LayoutTransform = turns == 0 ? Transform.Identity : new RotateTransform(90 * turns);
                }

                score.Text = Item.Broken ? "无法预览" : (liked ? "♥ " : "") + new string('★', Item.Stars);
                score.Visibility = score.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        void BuildFilmstrip()
        {
            film.Template = (ControlTemplate)Resources["FilmTemplate"];
            film.Resources[typeof(ScrollBar)] = (Style)Resources["FilmScrollStyle"];
            film.Content = track;
            film.ScrollChanged += delegate
            {
                stripOffset = film.HorizontalOffset;
                PaintStrip();
                Plan();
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

        void ResizeStrip(double width, double height)
        {
            int next = Math.Min(width < 660 ? 60 : 75, Math.Max(54, (int)Math.Round(height * .105)));
            if (next == pitch) return;
            pitch = next;
            track.Height = Math.Round((pitch - 2) * 2.0 / 3) + 4;
            ResetStrip();
            PaintStrip();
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
            var tile = new FilmTile(photos[target], pitch - 2, track.Height - 4);
            Canvas.SetLeft(tile, pitch * target + 1);
            Canvas.SetTop(tile, 3);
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
