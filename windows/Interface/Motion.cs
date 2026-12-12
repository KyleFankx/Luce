using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;

namespace Luce
{
    // Timings in milliseconds. WPF composes short UI transitions on its own animation clock.
    static class Motion
    {
        public const int Panel = 290, Page = 245, Mark = 260, Close = 205;
        public const int Compare = 190, Histogram = 220, Fade = 185;
        public static bool Enabled { get { return SystemParameters.ClientAreaAnimation; } }

        public static DoubleAnimation Tween(double from, double to, int duration)
        {
            return new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(duration))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
                FillBehavior = FillBehavior.Stop
            };
        }

        public static void Slide(FrameworkElement surface, double distance, int duration, bool leaving, Action done = null,
            FrameworkElement beside = null)
        {
            if (!Enabled || distance == 0)
            {
                surface.BeginAnimation(UIElement.OpacityProperty, null);
                surface.RenderTransform = Transform.Identity;
                if (done != null) done();
                return;
            }
            double start = surface.RenderTransform.Value.OffsetX;
            bool interrupted = surface.HasAnimatedProperties && surface.Opacity < 1;
            var shift = new TranslateTransform();
            surface.RenderTransform = shift;
            var slide = Tween(leaving || interrupted ? start : distance, leaving ? distance : 0, duration);
            // The visible part of the inspector is exactly the space reserved beside it.
            if (beside != null)
            {
                var inset = new ThicknessAnimation(new Thickness(0, 0, distance - slide.From.Value, 0),
                    new Thickness(0, 0, distance - slide.To.Value, 0), slide.Duration)
                {
                    EasingFunction = slide.EasingFunction, FillBehavior = slide.FillBehavior
                };
                beside.BeginAnimation(FrameworkElement.MarginProperty, inset);
            }
            if (done != null) slide.Completed += delegate { if (surface.RenderTransform == shift) done(); };
            shift.BeginAnimation(TranslateTransform.XProperty, slide);
            surface.BeginAnimation(UIElement.OpacityProperty,
                Tween(leaving || interrupted ? surface.Opacity : 0, leaving ? 0 : 1, duration));
        }
    }

    // X/Y are the viewport centre of the photo, Z is its scale. Retargeting changes
    // just three numbers, so high-resolution wheels can send many events per frame.
    sealed class ImageMotion
    {
        public readonly MatrixTransform Transform = new MatrixTransform();
        Vector3D shown, target, velocity;
        double halfWidth, halfHeight;
        int turns;
        public bool Moving { get; private set; }

        public void Reset()
        {
            shown = target = velocity = new Vector3D();
            Moving = false;
        }

        public void Place(double width, double height, int rotation, Rect bounds, double scale, bool animate)
        {
            var next = new Vector3D(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2, scale);
            bool sameGeometry = turns == rotation && halfWidth == width / 2 && halfHeight == height / 2;
            if (sameGeometry && target == next) return;
            target = next;
            turns = rotation;
            halfWidth = width / 2;
            halfHeight = height / 2;
            Moving = animate && sameGeometry && shown.Z > 0 && Motion.Enabled;
            if (!Moving) Finish();
        }

        public void Finish()
        {
            Moving = false;
            shown = target;
            velocity = new Vector3D();
            Apply();
        }

        // Exact critically damped step. Preserving velocity between wheel ticks avoids
        // restarting an ease curve at every detent. Time is in seconds, independent of Hz.
        public void Step(double seconds)
        {
            const double speed = 40;
            double decay = Math.Exp(-speed * seconds);
            var difference = shown - target;
            var slope = velocity + speed * difference;
            var next = (difference + seconds * slope) * decay;
            velocity = (velocity - (speed * seconds) * slope) * decay;
            if (next.Z * difference.Z < 0 || target.Z + next.Z <= 0 ||
                Math.Abs(next.X) + Math.Abs(next.Y) + Math.Abs(next.Z) * (halfWidth + halfHeight) < .04)
            {
                Finish();
                return;
            }
            shown = target + next;
            Apply();
        }

        void Apply()
        {
            double scale = shown.Z;
            double a = turns == 0 ? scale : turns == 2 ? -scale : 0;
            double b = turns == 1 ? scale : turns == 3 ? -scale : 0;
            Transform.Matrix = new Matrix(a, b, -b, a,
                shown.X - a * halfWidth + b * halfHeight,
                shown.Y - b * halfWidth - a * halfHeight);
        }
    }
}
