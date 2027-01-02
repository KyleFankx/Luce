using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Luce
{
    partial class Viewer
    {
        string PairCommand { get { return Current == Current.Jpeg ? "查看同组 RAW" : "返回同组 JPG"; } }

        void ShowPairs(List<Photo> files, Photo selected)
        {
            var list = PhotoPairs.Group(files, acrossFolders);
            Reset(list, list.IndexOf(selected.Jpeg), false);
        }

        void TogglePairs() { SetPairMode(!mergePairs, false); }

        void SetPairMode(bool merge, bool across)
        {
            if (busy || opening != null || reviewing != null || exporting != null || ratings.IsSaving)
            {
                ShowSettings();
                Notify("请等当前任务完成后再切换");
                return;
            }
            mergePairs = merge;
            acrossFolders = across;
            dragFormat = RatingStack.Format.Both;
            SavePreferences();
            if (Current == null || isFavorites) { ShowSettings(); return; }
            var all = PhotoLibrary.Sorted(PhotoPairs.Expand(photos), CancellationToken.None);
            if (mergePairs) ShowPairs(all, Current);
            else
            {
                foreach (var item in all) item.Partner = null;
                Reset(all, all.IndexOf(Current), false);
            }
            ShowSettings();
        }

        void SwapPair()
        {
            if (pendingPair != null) { StopNavigation(); return; }
            if (busy || exiting || !SelectionReady()) return;
            if (Current.Partner == null) { Notify("当前照片没有合并的 JPG / RAW"); return; }
            if (opening != null || inspecting != null || exporting != null) { Notify("请等当前任务完成"); return; }
            RequestPair();
        }

        void RequestPair()
        {
            Stop();
            CancelNavigation();
            pendingPair = Current.Partner;
            pendingIndex = index;
            pendingPane = Comparing;
            Present(index, Comparing);
        }

        void CommitPair(Photo target)
        {
            Current.Inspection = null;
            photos[index] = target;
            if (Comparing)
            {
                ActivePane.Ratio = 1;
                ActivePane.Offset = new System.Windows.Vector();
            }
            ResetStrip();
        }

        // A RAW inspection belongs to its visible pane. Resume JPG preloading when it leaves.
        void RestoreJpeg(int previous)
        {
            if (!mergePairs || previous < 0 || previous == index || panes.Any(p => p.Index == previous)) return;
            var old = photos[previous];
            if (old.Partner == null || old == old.Jpeg) return;
            old.Inspection = null;
            photos[previous] = old.Jpeg;
            ResetStrip();
        }
    }
}
