using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Luce
{
    partial class Viewer
    {
        // Only an arrow waiting on its next frame starts the delay. No import or preload indicator.
        readonly DispatcherTimer loadDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        readonly Border loadTrack = new Border
        {
            Width = 128, Height = 2, CornerRadius = new CornerRadius(1),
            Background = Ink("#72535356"), IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 10), Visibility = Visibility.Collapsed
        };
        readonly TranslateTransform loadShift = new TranslateTransform();

        void BuildLoadingBar()
        {
            Place(photoArea, loadTrack);
            loadTrack.Child = new Border
            {
                Width = 40, Background = Yellow, HorizontalAlignment = HorizontalAlignment.Center,
                CornerRadius = loadTrack.CornerRadius, RenderTransform = loadShift
            };
            loadDelay.Tick += delegate
            {
                loadDelay.Stop();
                if (exiting || !pendingStep || Pending == null || Pending.Broken ||
                    (Pending.Original != null && !NeedsHdr(Pending))) return;
                loadTrack.Visibility = Visibility.Visible;
                if (!Motion.Enabled) return;
                var sweep = Motion.Tween(-44, 44, 780);
                sweep.AutoReverse = true;
                sweep.RepeatBehavior = RepeatBehavior.Forever;
                loadShift.BeginAnimation(TranslateTransform.XProperty, sweep);
            };
        }

        void HideLoadingBar()
        {
            loadDelay.Stop();
            if (loadTrack.Visibility == Visibility.Collapsed) return;
            loadShift.BeginAnimation(TranslateTransform.XProperty, null);
            loadTrack.Visibility = Visibility.Collapsed;
        }
    }
}
