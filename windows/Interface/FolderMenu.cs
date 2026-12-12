using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Luce
{
    partial class Viewer
    {
        // Browsing lists are grouped by folder. Favorites keep their existing order.
        bool MultipleFolders
        {
            get { return !isFavorites && photos.Count > 1 && !PhotoLibrary.Paths.Equals(photos[0].Folder, photos[photos.Count - 1].Folder); }
        }

        string DisplayName(Photo photo)
        {
            return MultipleFolders ? photo.Name + "    ·    " + PhotoLibrary.FolderName(photo.Folder) : photo.Name;
        }

        void ShowFolders()
        {
            var items = new StackPanel();
            if (!PrepareMenu(folderButton, items, 272)) return;
            MenuItem(items, "folder-open", "打开文件夹…", KeyHint("folder"), OpenFolder);
            MenuItem(items, "folder", "添加文件夹…", KeyHint("addFolder"), AddFolders);
            if (MultipleFolders)
            {
                items.Children.Add(new Border { Height = 1, Background = Ink("#444447"), Margin = new Thickness(7, 4, 7, 4) });
                int first = 0;
                var groups = photos.GroupBy(p => p.Folder, PhotoLibrary.Paths).ToList();
                var names = groups.ToLookup(g => PhotoLibrary.FolderName(g.Key), PhotoLibrary.Paths);
                foreach (var group in groups)
                {
                    string label = PhotoLibrary.FolderName(group.Key);
                    if (names[label].Count() > 1) label += "  ·  " + System.IO.Path.GetDirectoryName(group.Key);
                    FolderRow(items, group.Key, label, first, group.Count());
                    first += group.Count();
                }
            }
            menu.IsOpen = true;
            ((Button)items.Children[0]).Focus();
        }

        void FolderRow(StackPanel items, string path, string label, int first, int count)
        {
            var row = new Grid { Width = 246 };
            items.Children.Add(row);
            var jump = ActionButton(row, null, path, delegate
            {
                menu.IsOpen = false;
                Select(first);
            }, 214);
            jump.Height = 31;
            jump.HorizontalAlignment = HorizontalAlignment.Left;
            var content = new Grid { Width = 194 };
            if (PhotoLibrary.Paths.Equals(path, Current.Folder))
                Place(content, Icon("check", 15, Yellow)).HorizontalAlignment = HorizontalAlignment.Left;
            Place(content, Label(label, 12.5)).Margin = new Thickness(23, 0, 50, 0);
            Place(content, Label(count.ToString(), 11.5, Dim)).HorizontalAlignment = HorizontalAlignment.Right;
            jump.Content = content;
            var remove = ActionButton(row, "x", "从列表移除，不删除文件", delegate
            {
                menu.IsOpen = false;
                RemoveFolder(first, count);
            }, 30, null, 14);
            remove.Height = 30;
            remove.HorizontalAlignment = HorizontalAlignment.Right;
        }

        void RemoveFolder(int first, int count)
        {
            if (busy || exiting) return;
            CancelOpen();
            var kept = new List<Photo>(photos);
            kept.RemoveRange(first, count);
            int next = kept.IndexOf(Current);
            Reset(kept, next < 0 ? Math.Min(first, kept.Count - 1) : next, false);
            Notify("已从列表移除，原文件未改动");
        }
    }
}
