using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using IO = Microsoft.VisualBasic.FileIO;

namespace Luce
{
    partial class Viewer
    {
        readonly RatingQueue ratings;
        bool exiting, closeRequested;
        readonly HashSet<string> favorites = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string FavoritesFile { get { return Path.Combine(directory, "favorites.txt"); } }

        // A replacement can leave the previous image on screen while the new list loads.
        bool SelectionReady()
        {
            if (ReplacingLibrary) { Notify("正在打开新列表，请稍后再操作"); return false; }
            if (Navigating) { Notify("正在切图，按 Esc 停在当前照片"); return false; }
            return Current != null;
        }

        bool RequireLocalPhoto()
        {
            if (!SelectionReady()) return false;
            if (!Current.IsCamera) return true;
            Notify("相机直连仅供查看，请换用读卡器操作");
            return false;
        }

        void Rate(int rating)
        {
            var item = Current;
            if (!RequireLocalPhoto() || busy || exiting || item.Broken) return;
            Stop();
            if (item.Original == null)
            {
                Notify("照片还在读取，请稍后再打分");
                return;
            }

            if (item.Partner == null && item.Stars == rating && (rating != 0 || !item.Rejected)) return;
            ratings.Set(item, rating);
            RefreshRating();
            if (panelMode == PanelMode.Stacks) RefreshStacks();
            if (fullScreen)
                Notify(rating == 0 ? "已清除评分" : new string('★', rating));
        }

        void RatingFailed(Photo item, Exception error)
        {
            if (Current != null && (item == Current || item.Partner == Current))
                RefreshRating();
            PaintStrip();
            Error(item.Name + " 评分未保存", error);
        }

        // A close during an export or batch write is deferred until both have finished.
        bool ResumeClose()
        {
            if (!closeRequested) return false;
            if (!busy && exporting == null)
            {
                closeRequested = false;
                Close();
            }
            return true;
        }

        async void OnClosing(object sender, CancelEventArgs e)
        {
            if (exiting || busy || exporting != null)
            {
                e.Cancel = true;
                if (exiting || closeRequested) return;
                closeRequested = true;
                if (exporting != null) exporting.Cancel();
                Notify(busy ? "正在完成当前操作，完成后关闭…" : "正在结束导出…");
                return;
            }

            if (ratings.IsSaving)
            {
                e.Cancel = true;
                exiting = true;
                CancelOpen();
                Stop();
                Notify("正在保存评分…");
                await ratings.DrainAsync();
                exiting = false;
                Close();
            }
        }

        void OpenFile() { ChoosePhotos("打开照片", Open); }
        void AddFiles() { ChoosePhotos("添加照片（可多选）", AddPaths); }

        void ChoosePhotos(string title, Action<string[]> accept)
        {
            Stop();
            var dialog = new OpenFileDialog
            {
                Title = title,
                Multiselect = true,
                Filter = "照片|" + string.Join(";", Photo.Types.Split(' ').Select(s => "*" + s))
            };
            if (Current != null && !Current.IsCamera)
                dialog.InitialDirectory = Path.GetDirectoryName(Current.FileName);
            if (dialog.ShowDialog(this) == true)
                accept(dialog.FileNames);
        }

        void ReadFavorites()
        {
            try
            {
                // Read the earlier location until the user next saves a change.
                var file = File.Exists(FavoritesFile) ? FavoritesFile :
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SwiftFrame", "favorites.txt");
                if (File.Exists(file)) favorites.UnionWith(File.ReadAllLines(file));
            }
            catch (Exception)
            {
                Notify("无法读取本机收藏");
            }
        }

        void ToggleFavorite()
        {
            if (!RequireLocalPhoto()) return;
            string path = Current.FileName;
            bool add = !favorites.Remove(path);
            if (add)
                favorites.Add(path);
            try
            {
                Directory.CreateDirectory(directory);
                File.WriteAllLines(FavoritesFile, favorites);
                RefreshRating();
                Notify(add ? "已加入本机收藏" : "已取消收藏");
            }
            catch (Exception e)
            {
                if (add)
                    favorites.Remove(path);
                else
                    favorites.Add(path);
                Error("收藏未保存", e);
            }
        }

        void Copy()
        {
            if (!RequireLocalPhoto()) return;
            try
            {
                System.Windows.Clipboard.SetFileDropList(new StringCollection { Current.FileName });
                Notify("已复制照片文件");
            }
            catch (Exception e)
            {
                Error("复制失败", e);
            }
        }

        void Reveal()
        {
            if (!RequireLocalPhoto()) return;
            try
            {
                Process.Start("explorer.exe", "/select,\"" + Current.FileName + "\"");
            }
            catch (Exception e)
            {
                Error("无法在文件夹中显示", e);
            }
        }

        void OpenWith()
        {
            if (!RequireLocalPhoto()) return;
            Stop();
            try
            {
                Process.Start("rundll32.exe", "shell32.dll,OpenAs_RunDLL \"" + Current.FileName + "\"");
            }
            catch (Exception e)
            {
                Error("无法打开文件", e);
            }
        }

        async void Recycle()
        {
            if (!RequireLocalPhoto() || busy || exiting) return;
            Stop();
            var item = Current;
            string question = "将「" + (MultipleFolders ? item.FileName : item.Name) + "」移到回收站？";
            if (item.Partner != null) question += "\n同组的「" + item.Partner.Name + "」将保留。";
            if (MessageBox.Show(this, question, "Luce", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            if (item != Current || !SelectionReady()) return;
            busy = true;
            CancelOpen();
            try
            {
                await ratings.DrainAsync();
                IO.FileSystem.DeleteFile(item.FileName, IO.UIOption.OnlyErrorDialogs, IO.RecycleOption.SendToRecycleBin, IO.UICancelOption.ThrowException);
                var list = new List<Photo>(photos);
                if (item.Partner == null) list.Remove(item);
                else
                {
                    list[index] = item.Partner;
                    item.Partner.Partner = null;
                    item.Partner = null;
                }
                busy = false;
                Reset(list, Math.Min(index, list.Count - 1), isFavorites);
                Notify("已移到回收站");
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                Error("无法移到回收站", e);
            }
            finally
            {
                busy = false;
                ResumeClose();
            }
        }

        async void Print()
        {
            var item = Current;
            if (!RequireLocalPhoto()) return;
            Stop();
            try
            {
                var dialog = new PrintDialog();
                if (dialog.ShowDialog() != true) return;
                // Print in source space, with the same RAW corrections as the viewer.
                var colors = new ColorPipeline(lensCorrection: lensCorrection);
                var data = await Task.Run(() => Decoder.Load(item.FileName, 0, colors));
                var image = new Image
                {
                    Source = data.Image,
                    Stretch = Stretch.Uniform,
                    LayoutTransform = new RotateTransform(90 * item.Turns)
                };
                var size = new Size(dialog.PrintableAreaWidth, dialog.PrintableAreaHeight);
                image.Measure(size);
                image.Arrange(new Rect(size));
                image.UpdateLayout();
                dialog.PrintVisual(image, item.Name);
            }
            catch (Exception e)
            {
                Error("无法打印", e);
            }
        }

        DataTransferManager sharing;
        StorageFile toShare;
        async void Share()
        {
            if (!RequireLocalPhoto()) return;
            Stop();
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                var interop = (IShare)WindowsRuntimeMarshal.GetActivationFactory(typeof(DataTransferManager));
                if (sharing == null)
                {
                    var id = new Guid("A5CAEE9B-8708-49D1-8D36-67D25A8DA00C");
                    sharing = interop.GetForWindow(hwnd, ref id);
                    sharing.DataRequested += delegate (DataTransferManager manager, DataRequestedEventArgs args)
                    {
                        args.Request.Data.Properties.Title = toShare.Name;
                        args.Request.Data.SetStorageItems(new IStorageItem[] { toShare });
                    };
                }

                string path = Current.FileName;
                await ratings.DrainAsync();
                var result = new TaskCompletionSource<StorageFile>();
                StorageFile.GetFileFromPathAsync(path).Completed = (operation, status) =>
                {
                    try
                    {
                        result.SetResult(operation.GetResults());
                    }
                    catch (Exception ex)
                    {
                        result.SetException(ex);
                    }
                };
                toShare = await result.Task;
                interop.ShowShareUIForWindow(hwnd);
            }
            catch (Exception e)
            {
                Error("无法打开系统分享", e);
            }
        }

        void Info()
        {
            if (Current == null) return;
            if (panelMode == PanelMode.Info && details.IsVisible)
            {
                ClosePanel();
                return;
            }

            OpenPanel(PanelMode.Info, 300);
            PanelHeading("照片信息");
            ShowInfo();
        }

        void ShowInfo()
        {
            fields.Children.Clear();
            Action<string, string> field = (name, value) =>
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                var caption = Label(name, 12, Dim);
                caption.Margin = new Thickness(0, 13, 0, 3);
                fields.Children.Add(caption);
                var text = Label(value, 13);
                text.TextWrapping = TextWrapping.Wrap;
                fields.Children.Add(text);
            };
            var d = Current.Data;
            field("文件名", Current.Name);
            if (Current.Partner != null)
            {
                Option(PairCommand, "file-image", SwapPair);
                field("同组文件", Current.Partner.Name);
            }
            if (d != null)
            {
                field(d.Sensor ? "RAW 解码" : d.Embedded ? "内嵌预览" : "尺寸", d.W + " × " + d.H + "    " + d.Size);
                field("源色彩空间", d.ColorName);
                if (RawPreview.Supports(Current.FileName) && (d.Embedded || d.Sensor))
                    Option(RawCommand, "file-image", InspectRaw);
                field("拍摄时间", d.Date);
                field("相机", d.Camera);
                field("镜头", d.Lens);
                if (d.Sensor || d.Embedded)
                {
                    string status = d.Embedded ? "机内预览不重复校正" : d.LensCorrection;
                    if (Current.Original == null) status = "正在解码…";
                    field("镜头配置文件校正", lensCorrection ? status : "已关闭");
                }
                field("拍摄参数", d.Exposure);
            }

            field("评分位置", Current.Partner != null ? "JPG 元数据 + RAW 的 XMP" : Current.IsCamera ? "相机直连只读，请用读卡器评分" :
                Rating.IsJpeg(Current.FileName) ? "照片内的 XMP 星级" : Path.GetFileName(Rating.Sidecar(Current.FileName)));
            field("所在文件夹", Current.Folder);
        }

    }

    [ComImport, Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShare
    {
        [return: MarshalAs(UnmanagedType.Interface)]
        DataTransferManager GetForWindow(IntPtr window, ref Guid guid);
        void ShowShareUIForWindow(IntPtr window);
    }

}
