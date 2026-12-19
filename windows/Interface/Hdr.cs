using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luce
{
    partial class Viewer
    {
        bool hdr;
        Button hdrButton;
        readonly Dictionary<Photo, GainMap> hdrPhotos = new Dictionary<Photo, GainMap>();
        bool NeedsHdr(Photo photo)
        {
            return hdr && Rating.IsJpeg(photo.FileName) && !hdrPhotos.ContainsKey(photo);
        }

        void TrimHdr()
        {
            if (hdrPhotos.Count == 0) return;
            foreach (var item in hdrPhotos.Keys.Where(p => !hdr || (p != Current && p != Pending && !panes.Any(q => photos[q.Index] == p))).ToArray())
                hdrPhotos.Remove(item);
        }

        GainMap HdrFor(Photo p)
        {
            GainMap map;
            return hdr && p != null && hdrPhotos.TryGetValue(p, out map) ? map : null;
        }

        sealed class PhotoImage : Image
        {
            public readonly ImageMotion MotionState = new ImageMotion();
            public bool CanPan;
            public PhotoImage()
            {
                UseLayoutRounding = false;
                Stretch = Stretch.Fill;
                IsHitTestVisible = false;
                RenderTransform = MotionState.Transform;
                SetInteractive(false);
            }

            public void SetInteractive(bool moving)
            {
                var mode = moving ? BitmapScalingMode.LowQuality : BitmapScalingMode.HighQuality;
                if (RenderOptions.GetBitmapScalingMode(this) != mode)
                    RenderOptions.SetBitmapScalingMode(this, mode);
            }

            public void Settle()
            {
                if (MotionState.Moving) MotionState.Finish();
                SetInteractive(false);
            }

            public Photo Item;
            public bool HasGain;
            public Image Fading;
            public void StopFade()
            {
                if (Fading == null) return;
                ((Canvas)Parent).Children.Remove(Fading);
                Fading.BeginAnimation(OpacityProperty, null);
                Fading.Source = null;
                Fading = null;
            }
        }

        void SetPhoto(PhotoImage view, Photo item, BitmapSource normal)
        {
            var gain = HdrFor(item);
            var next = gain == null ? normal : gain.Preview;
            bool transition = view.Item == item && view.Source != null && next != null && view.HasGain != (gain != null);
            if (view.Item != item)
            {
                view.MotionState.Reset();
                view.SetInteractive(false);
            }
            view.Item = item;
            view.HasGain = gain != null;
            if (view.Source == next) return;
            view.StopFade();
            if (transition && Motion.Enabled)
            {
                var overlay = new Image
                {
                    Source = view.Source,
                    UseLayoutRounding = false,
                    Width = view.Width,
                    Height = view.Height,
                    Stretch = Stretch.Fill,
                    IsHitTestVisible = false,
                    RenderTransformOrigin = view.RenderTransformOrigin,
                    RenderTransform = view.RenderTransform
                };
                ((Canvas)view.Parent).Children.Add(overlay);
                view.Fading = overlay;
                var dissolve = Motion.Tween(1, 0, Motion.Fade);
                dissolve.Completed += delegate
                {
                    if (view.Fading == overlay)
                        view.StopFade();
                };
                overlay.BeginAnimation(OpacityProperty, dissolve);
            }

            view.Source = next;
        }

        void ToggleHdr()
        {
            if (Current == null) return;
            CancelScan();
            hdr = !hdr;
            if (hdr)
                showGraph = true;
            hdrButton.Background = hdr ? Subtle : Brushes.Transparent;
            hdrButton.Content = Label("HDR", 11, hdr ? White : Dim);
            if (!hdr && Pending != null && Pending.Original != null)
                Present(pendingIndex, pendingPane);
            else
            {
                Plan();
                RefreshImage();
            }
            UpdatePreviewControls();
        }

        sealed class GraphFrame : Border
        {
            public readonly Image Plot;
            public readonly Grid Guide = new Grid { IsHitTestVisible = false };
            public readonly TextBlock Headroom = Label("HDR", 9, Dim);
            public int Channel = -1;
            public bool Extended;
            public GraphFrame(Image plot, bool tile)
            {
                Plot = plot;
                plot.Stretch = Stretch.Fill;
                plot.Width = 168;
                var content = new Grid { Height = 40, ClipToBounds = true };
                Child = content;
                Place(content, plot);
                Place(content, Guide);
                Guide.Visibility = Visibility.Collapsed;
                var rules = Place(Guide, new Grid { Margin = new Thickness(0, 0, 0, 12) });
                for (int i = 0; i < 8; i++)
                    rules.ColumnDefinitions.Add(new ColumnDefinition());
                for (int i = 4; i < 8; i++)
                {
                    var rule = new System.Windows.Shapes.Line
                    {
                        X1 = 0,
                        X2 = 0,
                        Y1 = 0,
                        Y2 = 1,
                        Stretch = Stretch.Fill,
                        Stroke = Ink(i == 4 ? "#B2FFFFFF" : "#72FFFFFF"),
                        StrokeThickness = .8,
                        HorizontalAlignment = HorizontalAlignment.Left
                    };
                    if (i != 4)
                        rule.StrokeDashArray = new DoubleCollection
                        {
                            2,
                            2
                        };
                    Grid.SetColumn(Place(rules, rule), i);
                }

                var names = Place(Guide, new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Height = 12, VerticalAlignment = VerticalAlignment.Bottom });
                var left = Label("SDR", 9, White);
                left.HorizontalAlignment = Headroom.HorizontalAlignment = HorizontalAlignment.Center;
                names.Children.Add(left);
                names.Children.Add(Headroom);
                HorizontalAlignment = HorizontalAlignment.Right;
                VerticalAlignment = VerticalAlignment.Top;
                Margin = new Thickness(tile ? 6 : 11);
                Padding = new Thickness(6, 5, 6, 4);
                CornerRadius = new CornerRadius(5);
                Background = Ink("#C50D0D0F");
                Cursor = Cursors.Hand;
                Visibility = Visibility.Collapsed;
                ClipToBounds = true;
            }

            public void Resize(Size viewport, bool tile)
            {
                double target = tile ? Math.Min(184, Math.Max(88, viewport.Width * .27)) :
                    Math.Min(260, Math.Max(152, viewport.Width * .18));
                double limit = Math.Min(viewport.Width - Margin.Left * 2 - 12, viewport.Height * .68);
                double width = Math.Round(Math.Max(tile ? 54 : 88, Math.Min(target, limit)));
                Padding = width < 100 ? new Thickness(4, 3, 4, 3) : new Thickness(6, 5, 6, 4);
                Plot.Width = width;
                ((Grid)Child).Height = Math.Max(tile ? 20 : 27, Math.Round(width * .24));
            }

            public void Update(int[] bins, int channel, bool extended)
            {
                if (Plot.Tag == bins && Channel == channel && Extended == extended) return;
                bool animate = Extended != extended && Plot.Tag != null && bins != null && Motion.Enabled;
                Plot.Tag = bins;
                Channel = channel;
                Extended = extended;
                Plot.Source = Histogram.Draw(bins, channel, extended);
                Plot.Margin = new Thickness(0, 0, 0, extended ? 12 : 0);
                if (extended)
                    Guide.Visibility = Visibility.Visible;
                if (!animate)
                {
                    if (!extended)
                        Guide.Visibility = Visibility.Collapsed;
                    return;
                }

                var scale = new ScaleTransform();
                Plot.RenderTransform = scale;
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.Tween(extended ? 2 : .5, 1, Motion.Histogram));
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, Motion.Tween(extended ? 1.31 : .76, 1, Motion.Histogram));
                var fade = Motion.Tween(extended ? 0 : 1, extended ? 1 : 0, Motion.Fade);
                fade.Completed += delegate
                {
                    if (!Extended)
                        Guide.Visibility = Visibility.Collapsed;
                };
                Guide.BeginAnimation(OpacityProperty, fade);
            }
        }

        GraphFrame MakeGraph(Grid viewport, Image image, bool tile)
        {
            var frame = Place(viewport, new GraphFrame(image, tile));
            viewport.SizeChanged += (sender, e) => frame.Resize(e.NewSize, tile);
            frame.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                CycleGraph();
                e.Handled = true;
            };
            frame.MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                ToggleGraph();
                e.Handled = true;
            };
            frame.MouseMove += delegate (object s, MouseEventArgs e)
            {
                var p = frame.Tag as Photo;
                var bins = image.Tag as int[];
                if (p == null || bins == null || image.ActualWidth <= 0) return;
                int count = hdr ? 512 : 256, stride = bins.Length / 3;
                int level = Math.Max(0, Math.Min(count - 1, (int)(e.GetPosition(image).X * count / image.ActualWidth)));
                string source = stride == 512 ? "增益图 · SDR 色调映射" : p.Data != null && p.Data.Sensor ? "RAW 解码" :
                    p.Data != null && p.Data.Embedded ? "机内 JPEG" : "全分辨率";
                string label = level < 256 ? "色阶 " + level : "+" + ((level - 256) / 64.0).ToString("0.00") + " EV";
                string stats = level < stride ? "R  " + bins[level] + "    G  " + bins[level + stride] + "    B  " + bins[level + stride * 2] : "未读取到 HDR 增益数据";
                frame.ToolTip = source + "    ·    " + label + "\n" + stats + "\n单击切换通道，右键隐藏";
            };
            return frame;
        }

        void SetGraph(GraphFrame frame, Photo photo)
        {
            var gain = HdrFor(photo);
            var bins = photo == null || !showGraph ? null : gain != null ? gain.Bins :
                photo.Inspection != null ? photo.Inspection.Bins : photo.Bins;
            if (frame.Tag != photo)
                frame.ToolTip = null;
            frame.Tag = photo;
            frame.Update(bins, channel, hdr);
            frame.Headroom.Foreground = gain == null ? Dim : White;
            frame.Headroom.Text = gain == null && photo != null && !NeedsHdr(photo) ? "HDR —" : "HDR";
            frame.Visibility = bins != null ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
