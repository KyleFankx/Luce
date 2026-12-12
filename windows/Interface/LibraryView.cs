using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Luce
{
    partial class Viewer
    {
        enum LibraryAction { Open, Add, Favorites }

        CancellationTokenSource opening;
        bool addingFolders;
        readonly List<int> pendingSteps = new List<int>();
        readonly List<string> pendingAdditions = new List<string>();

        internal void Open(params string[] paths)
        {
            LoadLibrary(paths, LibraryAction.Open);
        }

        void OpenFavorites()
        {
            LoadLibrary(favorites.ToArray(), LibraryAction.Favorites);
        }

        void OpenDropped(string[] paths, bool control)
        {
            // A dropped photo still opens its siblings. Dropped folders join the
            // current session. Avoid probing a removable drive on the UI thread.
            if (control || paths.Any(p => !PhotoLibrary.IsPhoto(p)))
                AddPaths(paths);
            else
                Open(paths);
        }

        void AddPaths(string[] paths)
        {
            if (busy || exiting) return;
            if (opening != null && !opening.IsCancellationRequested)
            {
                pendingAdditions.AddRange(paths);
                return;
            }
            LoadLibrary(paths, Current == null ? LibraryAction.Open : LibraryAction.Add);
        }

        void CancelOpen()
        {
            if (opening != null) opening.Cancel();
            pendingSteps.Clear();
            pendingAdditions.Clear();
        }

        async void LoadLibrary(string[] paths, LibraryAction action)
        {
            if (busy || exiting) return;
            Stop();
            CancelOpen();
            FocusViewer();
            bool fromFavorites = action == LibraryAction.Favorites;
            addingFolders = action == LibraryAction.Add;
            var source = opening = new CancellationTokenSource();
            var token = source.Token;
            try
            {
                var existing = addingFolders ? photos.ToArray() : new Photo[0];
                Notify(fromFavorites ? "正在打开收藏…" : addingFolders ? "正在添加照片…" : "正在打开照片…");
                var batch = await Task.Run(() => fromFavorites ? PhotoLibrary.ReadFavorites(paths, token) :
                    PhotoLibrary.Read(paths, existing, token), token);
                token.ThrowIfCancellationRequested();
                // Added folders keep the original objects and their pending rating writes.
                if (action != LibraryAction.Add) await ratings.DrainAsync();
                token.ThrowIfCancellationRequested();
                HideNotice();

                int added = batch.Photos.Count - existing.Length;
                if (added == 0)
                {
                    if (fromFavorites) Notify("暂无收藏，按 " + KeyHint("favorite") + " 收藏照片");
                    else if (batch.Skipped > 0) Notify("无法读取所选项目");
                    else Notify(addingFolders ? "没有可添加的新照片" : "没有可预览的照片");
                    return;
                }

                if (addingFolders)
                    MergeLibrary(batch.Photos);
                else
                {
                    int start = batch.First;
                    foreach (int step in pendingSteps)
                        start = Math.Max(0, Math.Min(batch.Photos.Count - 1, start + step));
                    Reset(batch.Photos, start, fromFavorites);
                }
                if (batch.Skipped > 0) Notify("已跳过 " + batch.Skipped + " 个无法读取的项目");
                else if (addingFolders) Notify("已添加 " + added + " 张    ·    共 " + photos.Count + " 张");
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                if (!token.IsCancellationRequested) Error("无法打开照片", e);
            }
            finally
            {
                source.Dispose();
                if (opening == source)
                {
                    opening = null;
                    addingFolders = false;
                    pendingSteps.Clear();
                    if (pendingAdditions.Count > 0)
                    {
                        var next = pendingAdditions.ToArray();
                        pendingAdditions.Clear();
                        AddPaths(next);
                    }
                }
            }
        }

        // An addition can insert whole folders before the active image. Re-index the
        // live views by identity without tearing down zoom, HDR or the decoder queue.
        void MergeLibrary(List<Photo> merged)
        {
            var current = Current;
            foreach (var pane in panes) pane.Index = merged.IndexOf(photos[pane.Index]);
            index = merged.IndexOf(current);
            photos = merged;
            isFavorites = false;
            cache.Reindex(merged);
            if (menu != null) menu.IsOpen = false;
            ResetStrip();
            UpdateLocation();
            CenterStrip();
            Plan();
            PaintStrip();
            if (Comparing) ArrangePanes(false);
            if (panelMode == PanelMode.Stacks) RefreshStacks();
            if (panelMode == PanelMode.Review && reviewing == null) ShowReview();
            if (panelMode == PanelMode.Compress && exporting == null) ClosePanel();
        }

        void UpdateLocation()
        {
            string name = DisplayName(Current);
            Title = name + "  ·  Luce";
            filename.Text = name;
            filename.ToolTip = Current.FileName;
            position.Text = (isFavorites ? "收藏  " : "") + (index + 1) + " / " + photos.Count;
            position.ToolTip = Current.Folder;
            if (!Equals(folderAddress.ToolTip, Current.Folder))
            {
                folderAddress.ToolTip = Current.Folder;
                FitFolderAddress();
            }
        }
    }
}
