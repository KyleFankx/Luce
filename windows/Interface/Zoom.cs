using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Luce
{
    partial class Viewer
    {
        readonly TextBlock zoomLabel = Label("100%", 11.5);
        readonly DispatcherTimer releaseDetail = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        bool renderingZoom, keepDetail, detailCheck;
        TimeSpan? lastFrame;
        double averageFrame;

        double ZoomFactor()
        {
            if (Comparing) return ActivePane.Ratio * ActivePane.Fit;
            if (zoom > 0) return zoom;
            if (Current == null || Current.Data == null) return 1;
            return Viewport.Fit(Current.DisplaySize, canvas.ActualWidth, canvas.ActualHeight, Dpi);
        }

        void LayoutImage(bool animate = false)
        {
            if (Comparing)
            {
                ArrangePanes(false);
                return;
            }
            if (Current == null || Current.Data == null || picture.Source == null) return;
            double z = ZoomFactor();
            if (z <= 0) return;
            PlaceImage(picture, canvas, Current, canvas.ActualWidth, canvas.ActualHeight, z, ref pan, animate);
            UpdateZoom(z);
        }

        Rect PlaceImage(PhotoImage image, Canvas surface, Photo photo, double width, double height,
            double magnification, ref Vector offset, bool animate)
        {
            double dpi = Dpi, scaleFactor = magnification / dpi;
            var bounds = Viewport.Place(photo.DisplaySize, width, height, scaleFactor, ref offset);
            // At 1:1 even half a physical pixel of translation blurs fine detail.
            if (Math.Abs(magnification - 1) < 1e-8)
            {
                bounds.X = Math.Round(bounds.X * dpi) / dpi;
                bounds.Y = Math.Round(bounds.Y * dpi) / dpi;
            }
            // The bitmap's layout is independent of zoom. Only its render matrix moves.
            if (image.Width != photo.Data.W || image.Height != photo.Data.H)
            {
                image.Width = photo.Data.W;
                image.Height = photo.Data.H;
            }
            image.MotionState.Place(image.Width, image.Height, photo.Turns, bounds, scaleFactor, animate);
            surface.Cursor = bounds.Width > width || bounds.Height > height ? Cursors.Hand : Cursors.Arrow;
            return bounds;
        }

        void Zoom(double next, Point? anchor)
        {
            if (Current == null || Current.Data == null) return;
            if (Comparing)
            {
                ZoomPanes(ActivePane, next / ActivePane.Fit, anchor, false);
                return;
            }
            var origin = new Point(canvas.ActualWidth / 2, canvas.ActualHeight / 2);
            Vector offset = (anchor ?? origin) - origin;
            double old = ZoomFactor();
            zoom = Math.Max(1.0 / 64, Math.Min(8, next));
            pan = offset - (offset - pan) * (zoom / Math.Max(.0001, old));
            LayoutImage(true);
            QueueZoom();
        }

        void ToggleZoom(Point? point)
        {
            if (Comparing ? Math.Abs(ActivePane.Ratio - 1) < .001 : zoom == 0)
                Zoom(1, point);
            else
                Fit();
        }

        void Fit()
        {
            if (Current == null) return;
            if (Comparing)
            {
                ActivePane.Ratio = 1;
                ActivePane.Offset = new Vector();
                PositionPane(ActivePane, true);
            }
            else
            {
                zoom = 0;
                pan = new Vector();
                LayoutImage(true);
            }
            QueueZoom();
        }

        void Rotate()
        {
            if (Current == null) return;
            Current.Turns = (Current.Turns + 3) % 4;
            if (Comparing) ArrangePanes(false);
            Fit();
            PaintStrip();
        }

        static double WheelStep(int delta)
        {
            return Math.Pow(1.15, delta / 120.0);
        }

        void QueueZoom()
        {
            if (renderingZoom)
            {
                detailCheck = true;
                return;
            }
            renderingZoom = true;
            keepDetail = true;
            averageFrame = 0;
            releaseDetail.Stop();
            CompositionTarget.Rendering += ZoomFrame;
            // Start the first detail request promptly, coalescing the rest of the burst.
            Plan();
        }

        void ZoomFrame(object sender, EventArgs e)
        {
            TimeSpan time = ((RenderingEventArgs)e).RenderingTime;
            if (time == lastFrame) return;
            double seconds = lastFrame.HasValue ? (time - lastFrame.Value).TotalSeconds : 1.0 / 120;
            lastFrame = time;
            seconds = Math.Max(.001, Math.Min(.1, seconds));
            // Back off speculative work on a busy renderer, regardless of GPU vendor.
            averageFrame += (seconds - averageFrame) * .25;
            if (averageFrame > .020) cache.FramePressure = true;
            else if (averageFrame < .016) cache.FramePressure = false;
            bool moving = StepImage(picture, seconds);
            foreach (var pane in panes) moving |= StepImage(pane.PhotoView, seconds);
            if (moving)
            {
                if (detailCheck && NeedsDetail()) Plan();
                detailCheck = false;
                return;
            }
            StopZoom();
            Plan();
            if (Comparing) releaseDetail.Start();
        }

        bool NeedsDetail()
        {
            if (!Comparing) return zoom > 0 && NeedsOriginal(Current);
            foreach (var pane in panes)
                if (pane.Ratio > 1 && NeedsOriginal(photos[pane.Index])) return true;
            return false;
        }

        bool NeedsOriginal(Photo item)
        {
            return item != null && item.Data != null && HdrFor(item) == null &&
                Math.Max(item.Data.W, item.Data.H) > PhotoCache.PreviewEdge && !cache.WantsOriginal(item);
        }

        static bool StepImage(PhotoImage image, double seconds)
        {
            if (!image.MotionState.Moving) return false;
            image.MotionState.Step(seconds);
            image.SetInteractive(image.MotionState.Moving);
            return image.MotionState.Moving;
        }

        void ResetZoomSession()
        {
            StopZoom();
            releaseDetail.Stop();
            keepDetail = false;
        }

        void StopZoom()
        {
            if (!renderingZoom) return;
            CompositionTarget.Rendering -= ZoomFrame;
            lastFrame = null;
            cache.FramePressure = false;
            renderingZoom = detailCheck = false;
            picture.Settle();
            foreach (var pane in panes) pane.PhotoView.Settle();
        }

        void UpdateZoom(double z)
        {
            syncZoom = true;
            scale.Value = Math.Log(z, 2);
            zoomLabel.Text = Math.Round(z * 100) + "%";
            syncZoom = false;
        }
    }
}
