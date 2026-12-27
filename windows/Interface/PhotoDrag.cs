using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Luce
{
    partial class Viewer
    {
        void EnablePhotoGestures(Canvas surface, PhotoImage image, Pane pane = null)
        {
            Point? last = null;
            surface.MouseLeftButtonDown += (s, e) =>
            {
                if (pane != null) Activate(pane);
                if (e.ClickCount == 2)
                    ToggleZoom(e.GetPosition(surface));
                else if (image.CanPan || (pane != null && Keyboard.Modifiers == linkModifier))
                {
                    if (surface.CaptureMouse()) last = e.GetPosition(surface);
                }
                else if (Keyboard.Modifiers == ModifierKeys.None && CanDragImage(image, e.GetPosition(image)))
                    BeginPhotoDrag(surface, e, image.Item);
            };
            surface.MouseMove += (s, e) =>
            {
                if (!last.HasValue || e.LeftButton != MouseButtonState.Pressed) return;
                Point point = e.GetPosition(surface);
                Vector delta = point - last.Value;
                last = point;
                if (pane != null) PanPanes(pane, delta);
                else
                {
                    pan += delta;
                    LayoutImage();
                }
            };
            surface.MouseLeftButtonUp += delegate { if (last.HasValue) surface.ReleaseMouseCapture(); };
            surface.LostMouseCapture += delegate { last = null; };
        }

        static bool CanDragImage(PhotoImage image, Point point)
        {
            return image.Source != null && !image.CanPan && new Rect(image.RenderSize).Contains(point);
        }

        void BeginPhotoDrag(UIElement source, MouseButtonEventArgs e, Photo photo)
        {
            BeginFileDrag(source, e, () => PhotoDragPaths(photo, source is FilmTile));
        }

        string[] PhotoDragPaths(Photo photo, bool thumbnail)
        {
            // A clicked thumbnail may still be loading. Never substitute a later selection.
            if (photo == null) return null;
            if (photo != Current && (!thumbnail || photo != Pending)) return null;
            if (photo.IsCamera) { Notify("相机直连仅供查看，请换用读卡器拖出原片"); return null; }
            if (photo.Partner == null) return new[] { photo.LocalPath };
            return RatingStack.Files(photo, dragFormat).ToArray();
        }

        static DataObject FileDrop(string[] files)
        {
            var data = new DataObject();
            data.SetData(DataFormats.FileDrop, files);
            data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes((int)DragDropEffects.Copy)));
            return data;
        }

        static bool PastDragThreshold(Vector delta)
        {
            return Math.Abs(delta.X) >= SystemParameters.MinimumHorizontalDragDistance ||
                   Math.Abs(delta.Y) >= SystemParameters.MinimumVerticalDragDistance;
        }

        void BeginFileDrag(UIElement source, MouseButtonEventArgs e, Func<string[]> files)
        {
            if (busy || exiting || ReplacingLibrary || source.IsMouseCaptured || !source.CaptureMouse()) return;
            // The filmstrip can recenter under the pointer while a thumbnail is selected.
            Point down = e.GetPosition(this);
            MouseEventHandler move = (sender, mouse) =>
            {
                if (mouse.LeftButton != MouseButtonState.Pressed) { source.ReleaseMouseCapture(); return; }
                if (!PastDragThreshold(mouse.GetPosition(this) - down)) return;
                source.ReleaseMouseCapture();
                if (busy || exiting || ReplacingLibrary) return;
                if (ratings.IsSaving) { Notify("正在保存评分，请稍后再拖出"); return; }
                var paths = files();
                if (paths != null) DragFiles(source, paths);
            };
            MouseButtonEventHandler up = delegate { source.ReleaseMouseCapture(); };
            MouseEventHandler end = null;
            end = delegate
            {
                source.MouseMove -= move;
                source.MouseLeftButtonUp -= up;
                source.LostMouseCapture -= end;
            };
            source.MouseMove += move;
            source.MouseLeftButtonUp += up;
            source.LostMouseCapture += end;
        }

        void DragFiles(UIElement source, string[] paths)
        {
            Stop();
            AllowDrop = false; // Dropping back into Luce must not replace the open filmstrip.
            try { DragDrop.DoDragDrop(source, FileDrop(paths), DragDropEffects.Copy); }
            catch (Exception error) { Error("无法拖出照片", error); }
            finally { AllowDrop = true; }
        }
    }
}
