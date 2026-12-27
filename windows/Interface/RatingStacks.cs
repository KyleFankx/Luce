using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Luce
{
    partial class Viewer
    {
        CancellationTokenSource grouping;
        RatingStack.Format dragFormat;

        void FormatChoices()
        {
            Choices(new[] { "合并拖出", "仅 JPG", "仅 RAW" }, (int)dragFormat, i =>
            {
                dragFormat = (RatingStack.Format)i;
                RefreshStacks();
            });
        }

        void CancelStacks()
        {
            if (grouping != null) grouping.Cancel();
        }

        void ToggleStacks()
        {
            if (Current == null || busy || exiting) return;
            if (panelMode == PanelMode.Stacks) { ClosePanel(); return; }
            OpenPanel(PanelMode.Stacks, 330);
            PanelHeading("按星级分组");
            RefreshStacks();
        }

        async void RefreshStacks()
        {
            CancelStacks();
            var source = grouping = new CancellationTokenSource();
            var token = source.Token;
            fields.Children.Clear();
            if (mergePairs) FormatChoices();
            var format = mergePairs ? dragFormat : RatingStack.Format.Both;
            var note = Caption(ratings.IsSaving ? "正在保存评分…" : "正在读取本次列表的星级…");
            try
            {
                await ratings.DrainAsync();
                token.ThrowIfCancellationRequested();
                var items = photos.Where(p => !p.IsCamera).Select(p => new RatingStack.Entry(p, format))
                    .Where(e => e.Files.Length > 0).ToArray();
                var groups = await Task.Run(() => RatingStack.Collect(items, token), token);
                token.ThrowIfCancellationRequested();
                note.Text = "符合条件  ·  " + items.Length + " 张" + (photos.Any(p => p.IsCamera) ? "（已跳过直连相机）" : "");
                if (items.Any(e => e.Item.Partner != null)) Caption("每对按 JPG 星级归组。上方选项也适用于单组拖出。");
                var covers = new Dictionary<Photo, Image>();
                for (int n = 5; n >= 0; n--)
                    if (groups[n].Count > 0) covers.Add(groups[n].Cover, StackRow(n, groups[n]));
                int skipped = items.Length - groups.Sum(g => g.Count);
                if (skipped > 0)
                {
                    Caption("有 " + skipped + " 张无法读取，已跳过。请检查文件或存储设备。");
                    Option("重新读取", "rotate-ccw", RefreshStacks);
                }
                if (covers.Count == 0) return;
                Caption("将整叠拖到文件夹即可复制，原片留在原处。已有的 XMP 文件会一起复制。");
                if (groups.Any(g => g.Paths.GroupBy(Path.GetFileName, PhotoLibrary.Paths).Any(set => set.Count() > 1)))
                    Caption("这批照片有重名文件。Windows 询问时请选择保留两者。");
                var colors = cache.Colors;
                foreach (var pair in covers)
                {
                    if (pair.Value.Source != null) continue;
                    try
                    {
                        var thumb = await Task.Run(() => Decoder.Load(pair.Key.FileName, 256, colors, thumbnail: true).Thumbnail, token);
                        token.ThrowIfCancellationRequested();
                        pair.Value.Source = thumb;
                    }
                    catch (Exception) { token.ThrowIfCancellationRequested(); } // A missing cover never removes a file.
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                if (!token.IsCancellationRequested)
                {
                    note.Text = "分组未完成。" + error.Message;
                    Option("重新读取", "rotate-ccw", RefreshStacks);
                }
            }
            finally
            {
                if (source == grouping) grouping = null;
                source.Dispose();
            }
        }

        Image StackRow(int stars, RatingStack group)
        {
            var row = new Grid { Height = 66, Tag = group, Background = Brushes.Transparent, Cursor = Cursors.Hand };
            fields.Children.Add(row);
            var image = new Image { Source = group.Cover.Thumb, Stretch = Stretch.UniformToFill };
            for (int i = Math.Min(2, group.Count - 1); i >= 0; i--)
            {
                Place(row, new Border
                {
                    Width = 57, Height = 39, ClipToBounds = true, Margin = new Thickness(6 + i * 4, 6 - i * 6, 0, 0),
                    BorderThickness = new Thickness(1), BorderBrush = Dim, Background = Subtle,
                    HorizontalAlignment = HorizontalAlignment.Left, Child = i == 0 ? image : null, Opacity = 1 - .24 * i
                });
            }
            var line = Place(row, Line(HorizontalAlignment.Left));
            line.Margin = new Thickness(89, 0, 0, 0);
            if (stars == 0) line.Children.Add(Label("未评分", 12.5, Dim));
            for (int i = 0; i < stars; i++) line.Children.Add(Icon("star", 15, Yellow, true));
            var count = Place(row, Label(group.Count + " 张", 12));
            count.HorizontalAlignment = HorizontalAlignment.Right;
            count.Margin = new Thickness(0, 0, 38, 0);
            var copy = ActionButton(row, "copy", "复制这一组文件", delegate
            {
                try { Clipboard.SetDataObject(FileDrop(group.Paths.ToArray()), true); Notify("已复制 " + group.Count + " 张，可在文件夹中粘贴"); }
                catch (Exception e) { Error("无法复制", e); }
            }, 32, null, 15);
            copy.HorizontalAlignment = HorizontalAlignment.Right;
            row.MouseLeftButtonDown += (s, e) =>
                BeginFileDrag(row, e, () => panelMode == PanelMode.Stacks ? group.Paths.ToArray() : null);
            return image;
        }
    }
}
