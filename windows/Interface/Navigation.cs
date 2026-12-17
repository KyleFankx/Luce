using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Luce
{
    partial class Viewer
    {
        // A direct click names a photo. Arrows count steps from that photo (or the
        // current one), so inserting files cannot silently lengthen a key sequence.
        int pendingIndex = -1, queuedSteps;
        bool pendingPane, pendingStep, awaitingPaint;
        Photo Pending { get { return pendingIndex < 0 ? null : photos[pendingIndex]; } }
        bool Navigating { get { return queuedSteps != 0 || pendingIndex >= 0; } }
        bool FrameReady { get { return !awaitingPaint && Current != null && Current.LoadFinished; } }
        int TargetIndex { get { return OffsetBy(queuedSteps); } }
        readonly DispatcherTimer nextStep = new DispatcherTimer(DispatcherPriority.Background);
        readonly Stopwatch displayed = new Stopwatch();

        void Move(int amount)
        {
            Stop();
            if (ReplacingLibrary) openingSteps.Add(amount);
            else QueueStep(amount);
        }

        int OffsetBy(int steps)
        {
            bool direct = pendingIndex >= 0 && !pendingStep;
            int n = direct ? pendingIndex : index;
            if (!(direct ? pendingPane : Comparing)) return n + steps;

            // Other comparison panes are pinned and do not consume a key press.
            int sign = Math.Sign(steps);
            for (int i = 0; i < Math.Abs(steps); i++)
            {
                do { n += sign; } while (n != index && panes.Any(p => p.Index == n));
            }
            return n;
        }

        void ReindexSelection(List<Photo> merged)
        {
            var waiting = Pending;
            foreach (var pane in panes) pane.Index = merged.IndexOf(photos[pane.Index]);
            index = merged.IndexOf(Current);
            photos = merged;
            if (waiting != null) pendingIndex = merged.IndexOf(waiting);
            // Adding to favorites can also change the order of the existing items.
            int target = TargetIndex;
            if (target < 0 || target >= photos.Count) ClearPending();
            else if (waiting != null && pendingStep && pendingIndex != OffsetBy(Math.Sign(queuedSteps)))
            {
                if (scanning == waiting) CancelScan();
                pendingIndex = -1;
                HideLoadingBar();
            }
        }

        void QueueStep(int step)
        {
            if (busy || exiting || Current == null || step == 0) return;
            int n = OffsetBy(queuedSteps + step);
            if (n < 0 || n >= photos.Count) return;
            if (n == index) { StopNavigation(); return; }
            queuedSteps += step;
            Advance();
            if (Navigating) UpdatePosition();
        }

        // Wait for a WPF frame, then give even a backlogged photo time on screen.
        // The timer only runs while catching up. It never drives normal playback.
        void AwaitPaint()
        {
            if (awaitingPaint || exiting) return;
            awaitingPaint = true;
            CompositionTarget.Rendering += Painted;
        }

        void Painted(object sender, EventArgs args)
        {
            CompositionTarget.Rendering -= Painted;
            awaitingPaint = false;
            displayed.Restart();
            // A slow read must not consume the next slide's viewing time.
            if (slide.IsEnabled)
            {
                slide.Stop();
                slide.Start();
            }
            Advance();
        }

        void Advance()
        {
            if (queuedSteps == 0 || pendingIndex >= 0 || busy || exiting || !FrameReady) return;
            const int minVisibleMs = 200;
            long remaining = minVisibleMs - displayed.ElapsedMilliseconds;
            if (displayed.IsRunning && remaining > 0)
            {
                nextStep.Interval = TimeSpan.FromMilliseconds(remaining);
                nextStep.Start();
                return;
            }
            Present(OffsetBy(Math.Sign(queuedSteps)), Comparing);
        }

        void CancelNavigation()
        {
            ClearPending();
            if (awaitingPaint) CompositionTarget.Rendering -= Painted;
            awaitingPaint = false;
            displayed.Reset();
        }

        // Reversing an arrow cancels the destination, not the active frame's paint.
        void ClearPending()
        {
            nextStep.Stop();
            if (scanning != null && scanning == Pending) CancelScan();
            queuedSteps = 0;
            pendingIndex = -1;
            HideLoadingBar();
        }

        void StopNavigation()
        {
            if (!Navigating) return;
            ClearPending();
            UpdatePosition();
            Plan();
        }

        // A direct selection (filmstrip, Home/End, comparison controls) supersedes arrows.
        void Select(int n, bool keepPanes = false)
        {
            if (n < 0 || n >= photos.Count || busy || exiting) return;
            CancelNavigation();
            Present(n, keepPanes);
        }

        void Present(int n, bool keepPanes)
        {
            if (n < 0 || n >= photos.Count || busy || exiting) return;
            bool arrow = pendingIndex < 0 ? queuedSteps != 0 : pendingStep;
            var target = photos[n];
            bool onScreen = n == index || panes.Any(p => p.Index == n);

            // A cache hit goes straight to the normal selection path. A miss keeps
            // the last complete frame and its metadata until this exact target is ready.
            if (!onScreen && Current != null && Current.Original != null && !target.Broken &&
                (target.Original == null || NeedsHdr(target)))
            {
                pendingStep = arrow;
                pendingIndex = n;
                pendingPane = keepPanes;
                if (pendingStep && !loadDelay.IsEnabled && !loadTrack.IsVisible) loadDelay.Start();
                if (!pendingStep) UpdatePosition();
                Plan();
                if (NeedsHdr(target)) ScanNext();
                return;
            }

            pendingIndex = -1;
            HideLoadingBar();
            if (arrow) queuedSteps -= Math.Sign(queuedSteps);
            if (keepPanes && !onScreen)
            {
                var active = ActivePane;
                active.Index = n;
                active.Ratio = 1;
                active.Offset = new Vector();
            }
            if (!keepPanes) StopZoom();
            if (!keepPanes && panes.Count > 0)
                ClearPanes();
            if (scanning != null && scanning != target && !panes.Any(p => photos[p.Index] == scanning))
                CancelScan();
            if (index >= 0 && n != index)
                direction = n > index ? 1 : -1;
            index = n;
            zoom = 0;
            pan = new Vector();
            UpdateLocation();
            UpdatePanelSelection();
            Plan();
            RefreshImage();
            RefreshRating();
            CenterStrip();
            PaintStrip();
            if (target.LoadFinished) AwaitPaint();
        }
    }
}
