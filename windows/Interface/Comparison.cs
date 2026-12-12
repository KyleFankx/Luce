using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Luce
{
    partial class Viewer
    {
        const int MaxPanes = ComparisonLayout.MaxPhotos;
        const double CaptionHeight = ComparisonLayout.CaptionHeight;
        readonly Canvas board = new Canvas
        {
            ClipToBounds = true,
            Visibility = Visibility.Collapsed,
            Background = Ink("#09090A")
        };
        readonly List<Pane> panes = new List<Pane>();
        bool Comparing { get { return panes.Count > 1; } }

        Pane ActivePane { get { return panes.FirstOrDefault(p => p.Index == index); } }

        sealed class Pane
        {
            public int Index;
            public readonly Grid Frame = new Grid { Background = Ink("#111113"), ClipToBounds = true };
            public readonly Canvas Body = new Canvas { Background = Brushes.Transparent, ClipToBounds = true };
            public readonly PhotoImage PhotoView = new PhotoImage();
            public readonly TextBlock File = Label("", 11.5), Percent = Label("", 11, Dim), Status = Label("", 12, Dim);
            public GraphFrame Graph;
            public Border Mark;
            public Button Remove;
            public Rect Bounds, Display;
            public Vector Offset;
            public Point? Drag;
            public double Ratio = 1, Fit = 1;
        }

        void CompareNext()
        {
            if (Comparing)
            {
                Select(index);
                return;
            }

            if (photos.Count < 2)
            {
                Notify("请打开包含多张照片的文件夹");
                return;
            }

            TogglePane(index + 1 < photos.Count ? index + 1 : index - 1);
        }

        void ClearPanes()
        {
            foreach (var item in panes)
                ReleasePane(item);
            panes.Clear();
            PlacePanel();
            board.Visibility = Visibility.Collapsed;
            canvas.Visibility = Visibility.Visible;
            loading.Visibility = Visibility.Visible;
        }

        void ReleasePane(Pane pane)
        {
            pane.Body.ReleaseMouseCapture();
            SetPhoto(pane.PhotoView, null, null);
            SetGraph(pane.Graph, null);
            board.Children.Remove(pane.Frame);
        }

        void TogglePane(int target)
        {
            if (busy || Current == null || target < 0 || target >= photos.Count) return;
            Stop();
            var existing = panes.FirstOrDefault(p => p.Index == target);
            if (existing != null)
            {
                ReleasePane(existing);
                panes.Remove(existing);
                if (panes.Count == 1)
                {
                    Select(panes[0].Index);
                    return;
                }
            }
            else
            {
                if (panes.Count >= MaxPanes)
                {
                    Notify("最多同时对比 " + MaxPanes + " 张，先移出一张再添加");
                    return;
                }

                if (!Comparing)
                {
                    if (target == index) return;
                    board.Visibility = Visibility.Visible;
                    canvas.Visibility = loading.Visibility = Visibility.Hidden;
                    SetPhoto(picture, null, null);
                    AddPane(index);
                    panes[0].Bounds = new Rect(0, 0, canvas.ActualWidth, canvas.ActualHeight);
                }

                AddPane(target);
            }

            ResetZoomSession();
            foreach (var pane in panes)
            {
                pane.Ratio = 1;
                pane.Offset = new Vector();
            }

            PlacePanel();
            ArrangePanes(true);
            Select(ActivePane == null ? panes[0].Index : index, true);
        }

        void AddPane(int target)
        {
            var pane = new Pane { Index = target };
            panes.Add(pane);
            board.Children.Add(pane.Frame);
            var frame = pane.Frame;
            frame.RowDefinitions.Add(new RowDefinition { Height = new GridLength(CaptionHeight) });
            frame.RowDefinitions.Add(new RowDefinition());
            var viewport = Place(frame, new Grid { ClipToBounds = true }, 1);
            Place(viewport, pane.Body);
            pane.Body.Children.Add(pane.PhotoView);
            Place(viewport, pane.Status).HorizontalAlignment = HorizontalAlignment.Center;
            pane.Status.IsHitTestVisible = false;
            pane.Graph = MakeGraph(viewport, new Image(), true);
            var caption = Place(frame, new Grid { Background = Ink("#1D1D1F"), ClipToBounds = true });
            pane.Mark = Place(caption, new Border { Width = 2, Height = 12, Margin = new Thickness(8, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left });
            Place(caption, pane.File).Margin = new Thickness(16, 0, 83, 0);
            Place(caption, pane.Percent).HorizontalAlignment = HorizontalAlignment.Right;
            pane.Percent.Margin = new Thickness(0, 0, 36, 0);
            pane.Remove = ActionButton(caption, "x", "移出对比", delegate { TogglePane(pane.Index); }, 32, null, 15);
            pane.Remove.Height = CaptionHeight;
            pane.Remove.HorizontalAlignment = HorizontalAlignment.Right;
            caption.MouseLeftButtonDown += delegate { Activate(pane); };
            pane.Body.MouseLeftButtonDown += delegate (object s, MouseButtonEventArgs e)
            {
                Activate(pane);
                var point = e.GetPosition(pane.Body);
                if (e.ClickCount == 2)
                    ToggleZoom(point);
                else
                {
                    pane.Drag = point;
                    pane.Body.CaptureMouse();
                }
            };
            pane.Body.MouseMove += delegate (object s, MouseEventArgs e)
            {
                if (!pane.Drag.HasValue || !pane.Body.IsMouseCaptured || pane.Display.Width <= 0) return;
                Point point = e.GetPosition(pane.Body);
                Vector delta = point - pane.Drag.Value;
                pane.Drag = point;
                bool linked = Keyboard.Modifiers == linkModifier;
                foreach (var other in panes)
                {
                    if (other != pane && !linked) continue;
                    other.Offset += new Vector(delta.X * other.Display.Width / pane.Display.Width, delta.Y * other.Display.Height / pane.Display.Height);
                    PositionPane(other, false);
                }
            };
            pane.Body.MouseLeftButtonUp += delegate { pane.Body.ReleaseMouseCapture(); };
            pane.Body.LostMouseCapture += delegate { pane.Drag = null; };
            viewport.MouseWheel += delegate (object s, MouseWheelEventArgs e)
            {
                Activate(pane);
                ZoomPanes(pane, pane.Ratio * WheelStep(e.Delta), e.GetPosition(pane.Body), Keyboard.Modifiers == linkModifier);
                e.Handled = true;
            };
        }

        void Activate(Pane pane)
        {
            if (pane.Index != index)
                Select(pane.Index, true);
        }

        void MovePane(int step)
        {
            int next = index + step;
            while (panes.Any(p => p.Index == next))
                next += step;
            if (next < 0 || next >= photos.Count || busy) return;
            var active = ActivePane;
            active.Index = next;
            active.Ratio = 1;
            active.Offset = new Vector();
            Select(next, true);
        }

        // Only the image moves, inside its own clipped viewport. Controls never slide over a neighbour.
        static void AnimateEntry(Pane pane, Rect old)
        {
            var box = pane.Bounds;
            double dx = old.Width == 0 ? box.Width : old.X - box.X + (old.Width - box.Width) / 2;
            double dy = old.Width == 0 ? 0 : old.Y - box.Y + (old.Height - box.Height) / 2;
            double x = Math.Min(34, box.Width * .04), y = Math.Min(24, (box.Height - CaptionHeight) * .04);
            var shift = new TranslateTransform();
            var scale = new ScaleTransform();
            pane.Body.RenderTransformOrigin = new Point(.5, .5);
            pane.Body.RenderTransform = new TransformGroup
            {
                Children =
                {
                    scale,
                    shift
                }
            };
            shift.BeginAnimation(TranslateTransform.XProperty, Motion.Tween(Math.Max(-x, Math.Min(x, dx)), 0, Motion.Compare));
            shift.BeginAnimation(TranslateTransform.YProperty, Motion.Tween(Math.Max(-y, Math.Min(y, dy)), 0, Motion.Compare));
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.Tween(.92, 1, Motion.Compare));
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, Motion.Tween(.92, 1, Motion.Compare));
        }

        void ArrangePanes(bool animate)
        {
            if (!Comparing) return;
            double w = board.ActualWidth > 0 ? board.ActualWidth : canvas.ActualWidth;
            double h = board.ActualHeight > 0 ? board.ActualHeight : canvas.ActualHeight;
            if (w <= 0 || h <= 0) return;
            var sizes = panes.Select(p => photos[p.Index].DisplaySize).ToArray();
            var layout = ComparisonLayout.Arrange(w, h, sizes);
            for (int i = 0; i < panes.Count; i++)
            {
                Pane pane = panes[i];
                var old = pane.Bounds;
                var bounds = layout[i];
                pane.Bounds = bounds;
                pane.Frame.Width = bounds.Width;
                pane.Frame.Height = bounds.Height;
                Canvas.SetLeft(pane.Frame, bounds.X);
                Canvas.SetTop(pane.Frame, bounds.Y);
                if (animate && Motion.Enabled)
                    AnimateEntry(pane, old);
                RenderPane(pane);
            }
        }

        void RenderPane(Pane pane)
        {
            var item = photos[pane.Index];
            bool active = pane.Index == index;
            string stem = System.IO.Path.GetFileNameWithoutExtension(item.Name);
            pane.File.Text = pane.Bounds.Width < 194 && stem.Length > 6 ? "…" + stem.Substring(stem.Length - 6) : DisplayName(item);
            pane.File.ToolTip = item.FileName;
            pane.Mark.Background = active ? Yellow : Brushes.Transparent;
            pane.File.Foreground = active ? White : Dim;
            BindPhoto(pane.PhotoView, item);
            pane.Status.Text = pane.PhotoView.Source != null ? "" : item.Broken ? "无法预览" : "正在读取…";
            PositionPane(pane, false);
        }

        void PositionPane(Pane pane, bool animate)
        {
            var item = photos[pane.Index];
            double w = pane.Bounds.Width, h = pane.Bounds.Height - CaptionHeight;
            if (item.Data == null || w <= 0 || h <= 0)
            {
                pane.Display = new Rect();
                pane.Percent.Text = "";
                return;
            }

            var size = item.DisplaySize;
            pane.Fit = Viewport.Fit(size, w, h, Dpi);
            double z = pane.Fit * pane.Ratio;
            pane.Display = PlaceImage(pane.PhotoView, pane.Body, item, w, h, z, ref pane.Offset, animate);
            pane.Percent.Text = Math.Round(z * 100) + "%";
            if (pane.Index == index) UpdateZoom(z);
        }

        void ZoomPanes(Pane source, double ratio, Point? pointer, bool linked)
        {
            var image = source.Display;
            if (image.Width <= 0 || image.Height <= 0) return;
            double w = source.Bounds.Width, h = source.Bounds.Height - CaptionHeight;
            var at = pointer ?? new Point(w / 2, h / 2);
            // Match the subject in image coordinates, even if the panes had different zooms.
            double u = Math.Max(0, Math.Min(1, (at.X - image.X) / image.Width));
            double v = Math.Max(0, Math.Min(1, (at.Y - image.Y) / image.Height));
            foreach (var pane in panes)
            {
                if (pane != source && !linked) continue;
                if (pane.Display.Width <= 0) continue;
                double target = Math.Min(8 / pane.Fit, Math.Max(.125, ratio));
                double factor = target / pane.Ratio;
                pane.Offset = new Vector(
                    (at.X / w - .5) * pane.Bounds.Width - (u - .5) * pane.Display.Width * factor,
                    (at.Y / h - .5) * (pane.Bounds.Height - CaptionHeight) - (v - .5) * pane.Display.Height * factor);
                pane.Ratio = target;
                PositionPane(pane, true);
            }

            QueueZoom();
        }
    }
}
