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
        bool ReplacingLibrary { get { return opening != null && !opening.IsCancellationRequested && !addingFolders; } }
        readonly List<LibrarySource> pendingAdditions = new List<LibrarySource>();

        internal void Open(params string[] paths)
        {
            LoadLibrary(LibrarySource.Local(paths), LibraryAction.Open);
        }

        void OpenFavorites()
        {
            LoadLibrary(LibrarySource.Local(favorites), LibraryAction.Favorites);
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
            AddSources(LibrarySource.Local(paths));
        }

        void AddSources(LibrarySource[] paths)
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
            pendingAdditions.Clear();
        }

        async void LoadLibrary(LibrarySource[] paths, LibraryAction action)
        {
            if (busy || exiting) return;
            Stop();
            CancelOpen();
            FocusViewer();
            bool fromFavorites = action == LibraryAction.Favorites;
            addingFolders = action == LibraryAction.Add;
            if (!addingFolders && Navigating) StopNavigation();
            var source = opening = new CancellationTokenSource();
            var token = source.Token;
            try
            {
                var existing = addingFolders ? PhotoPairs.Expand(photos).ToArray() : new Photo[0];
                var batch = await Task.Run(() => fromFavorites ? PhotoLibrary.ReadFavorites(paths, token) :
                    PhotoLibrary.Read(paths, existing, token), token);
                token.ThrowIfCancellationRequested();
                // Added folders keep the original objects and their pending rating writes.
                if (action != LibraryAction.Add || mergePairs) await ratings.DrainAsync();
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

                if (mergePairs && !fromFavorites)
                {
                    if (addingFolders)
                    {
                        if (pendingPair != null) StopNavigation();
                        var grouped = PhotoPairs.Group(batch.Photos, acrossFolders);
                        // Preserve active RAW views and in-flight selections when adding unrelated files.
                        var visible = new HashSet<Photo>(panes.Select(p => photos[p.Index])) { Current, Pending };
                        for (int i = 0; i < grouped.Count; i++)
                            if (grouped[i].Partner != null && visible.Contains(grouped[i].Partner))
                                grouped[i] = grouped[i].Partner;
                        var prior = Current;
                        MergeLibrary(grouped);
                        if (!Comparing && !Navigating && prior != prior.Jpeg && !existing.Contains(prior.Jpeg))
                            RequestPair();
                    }
                    else ShowPairs(batch.Photos, batch.Photos[batch.First]);
                }
                else if (addingFolders)
                    MergeLibrary(batch.Photos);
                else
                    Reset(batch.Photos, batch.First, fromFavorites);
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
                    if (pendingAdditions.Count > 0)
                    {
                        var next = pendingAdditions.ToArray();
                        pendingAdditions.Clear();
                        AddSources(next);
                    }
                }
            }
        }

        // An addition can insert whole folders before the active image. Re-index the
        // live views by identity without tearing down zoom, HDR or the decoder queue.
        void MergeLibrary(List<Photo> merged)
        {
            cache.Reindex(merged);
            ReindexSelection(merged);
            isFavorites = false;
            if (menu != null) menu.IsOpen = false;
            ResetStrip();
            UpdateLocation();
            CenterStrip();
            Plan();
            PaintStrip();
            if (panelMode == PanelMode.Info) ShowInfo();
            if (Comparing) ArrangePanes(false);
            if (panelMode == PanelMode.Stacks) RefreshStacks();
            if (panelMode == PanelMode.Review && reviewing == null) ShowReview();
            if (panelMode == PanelMode.Compress && exporting == null) ClosePanel();
        }

        void UpdatePosition()
        {
            position.Text = (isFavorites ? "收藏  " : "") + (index + 1) + " / " + photos.Count +
                (pendingPair != null ? (Photo.IsRaw(pendingPair.Name) ? "    → RAW…" : "    → JPG…") :
                 Navigating ? "    → " + (pendingIndex + 1) + "…" : "");
        }

        void UpdateLocation()
        {
            string name = DisplayName(Current) + (Current.Partner == null ? "" : "    ·    JPG + RAW") + (Current.IsCamera ? "    ·    相机只读" : "");
            Title = name + "  ·  Luce";
            filename.Text = name;
            filename.ToolTip = Current.FileName;
            UpdatePosition();
            position.ToolTip = Current.Folder;
            if (!Equals(folderAddress.ToolTip, Current.Folder))
            {
                folderAddress.ToolTip = Current.Folder;
                FitFolderAddress();
            }
        }
    }
}
