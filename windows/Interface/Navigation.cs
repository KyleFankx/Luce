using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Luce
{
    partial class Viewer
    {
        // A tap survives key-up. Repeated steps only belong to the held key.
        int pendingIndex = -1;
        bool pendingPane, pendingStep, awaitingPaint, repeating;
        Key pendingKey;
        Photo pendingPair;
        Photo Pending { get { return pendingPair ?? (pendingIndex < 0 ? null : photos[pendingIndex]); } }
        bool Navigating { get { return pendingIndex >= 0; } }
        bool FrameReady { get { return !awaitingPaint && Current != null && Current.LoadFinished; } }
        int? paintedAt;

        // WPF may still have a key-up waiting in the input queue after a costly frame.
        [DllImport("user32.dll")]
        static extern short GetAsyncKeyState(int virtualKey);

        bool Held(Key key)
        {
            return IsActive && key != Key.None && GetAsyncKeyState(KeyInterop.VirtualKeyFromKey(key)) < 0;
        }

        void Move(int step, Key key = Key.None, bool repeat = false, int? timestamp = null)
        {
            if (busy || exiting || ReplacingLibrary || step == 0) return;
            if (Navigating)
            {
                if (repeat && key == pendingKey) repeating = true;
                return;
            }
            if (!FrameReady) return;
            // Compare when the key was pressed, not when the dispatcher caught up.
            if (paintedAt.HasValue && timestamp.HasValue)
            {
                int now = Environment.TickCount;
                uint frameAge = unchecked((uint)(now - paintedAt.Value));
                uint inputAge = unchecked((uint)(now - timestamp.Value));
                if (inputAge > frameAge || (repeat && frameAge - inputAge < 180)) return;
            }
            if (repeat && !Held(key)) return;
            Stop();
            int n = Neighbor(step);
            if (n < 0 || n >= photos.Count) return;
            pendingStep = true;
            pendingKey = key;
            repeating = repeat;
            Present(n, Comparing);
        }

        int Neighbor(int step)
        {
            int n = index;
            do { n += step; } while (panes.Any(p => p.Index == n));
            return n;
        }

        void ReleaseStep(Key key)
        {
            if (key != pendingKey) return;
            if (repeating) StopNavigation();
            pendingKey = Key.None;
        }

        void ReindexSelection(List<Photo> merged)
        {
            var waiting = Pending;
            int step = Math.Sign(pendingIndex - index);
            foreach (var pane in panes) pane.Index = merged.IndexOf(photos[pane.Index]);
            index = merged.IndexOf(Current);
            photos = merged;
            if (waiting == null) return;
            pendingIndex = merged.IndexOf(waiting);
            // A click follows its photo. An arrow still means the nearest unpinned frame.
            if (!pendingStep) return;
            int neighbor = Neighbor(step);
            if (pendingIndex != neighbor)
            {
                if (scanning == waiting) CancelScan();
                pendingIndex = neighbor;
                HideLoadingBar();
                Present(pendingIndex, pendingPane);
            }
        }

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
            paintedAt = Environment.TickCount;
            // A slow read must not consume the next slide's viewing time.
            if (slide.IsEnabled)
            {
                slide.Stop();
                slide.Start();
            }
        }

        void CancelNavigation()
        {
            ClearPending();
            if (awaitingPaint) CompositionTarget.Rendering -= Painted;
            awaitingPaint = false;
            paintedAt = null;
        }

        void ClearPending()
        {
            if (scanning != null && scanning == Pending) CancelScan();
            pendingPair = null;
            pendingIndex = -1;
            pendingKey = Key.None;
            pendingStep = repeating = false;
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
            if (Navigating && repeating && !Held(pendingKey)) { StopNavigation(); return; }
            var target = pendingPair ?? photos[n];
            bool onScreen = n == index || panes.Any(p => p.Index == n);

            // A cache hit goes straight to the normal selection path. A miss keeps
            // the last complete frame and its metadata until this exact target is ready.
            if ((pendingPair != null || (!onScreen && Current != null && Current.Original != null)) && !target.Broken &&
                (target.Original == null || NeedsHdr(target)))
            {
                pendingIndex = n;
                pendingPane = keepPanes;
                if (pendingStep && !loadDelay.IsEnabled && !loadTrack.IsVisible) loadDelay.Start();
                UpdatePosition();
                Plan();
                if (NeedsHdr(target)) ScanNext();
                return;
            }

            if (pendingPair != null) CommitPair(target);
            ClearPending();
            if (keepPanes && !onScreen)
            {
                var active = ActivePane;
                active.Index = n;
                active.Ratio = 1;
                active.Offset = new Vector();
            }
            if (!keepPanes) StopZoom();
            if (!keepPanes && panes.Count > 0)
                ClearPanes(n);
            if (scanning != null && scanning != target && !panes.Any(p => photos[p.Index] == scanning))
                CancelScan();
            if (index >= 0 && n != index)
                direction = n > index ? 1 : -1;
            int previous = index;
            index = n;
            RestoreJpeg(previous);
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
