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
        bool exiting;
        readonly HashSet<string> favorites = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string FavoritesFile { get { return Path.Combine(directory, "favorites.txt"); } }
        void Rate(int rating)
        {
            Stop();
            var item = Current;
            if (item == null || busy || exiting || item.Broken) return;
            if (item.Preview == null && item.Thumb == null)
            {
                Notify("照片还在读取，请稍后再打分");
                return;
            }

            if (item.Stars == rating && item.Data != null) return;
            ratings.Set(item, rating);
            RefreshRating();
            if (panelMode == PanelMode.Stacks) RefreshStacks();
            if (fullScreen)
                Notify(rating == 0 ? "已清除评分" : new string('★', rating));
        }

        void RatingFailed(Photo item, Exception error)
        {
            if (item == Current)
                RefreshRating();
            PaintStrip();
            Error(item.Name + " 评分未保存", error);
        }

        async void OnClosing(object sender, CancelEventArgs e)
        {
            if (exporting != null)
            {
                e.Cancel = true;
                exporting.Cancel();
                closeAfterExport = true;
                Notify("正在结束导出…");
                return;
            }

            if (busy || ratings.IsSaving || exiting)
            {
                e.Cancel = true;
                if (busy || exiting) return;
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
            if (Current != null)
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
            if (Current == null) return;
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
            if (Current == null) return;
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
            if (Current == null) return;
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
            if (Current == null) return;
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
            Stop();
            if (Current == null || busy || exiting) return;
            var item = Current;
            if (MessageBox.Show(this, "将「" + (MultipleFolders ? item.FileName : item.Name) + "」移到回收站？", "Luce", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            if (item != Current) return;
            busy = true;
            CancelOpen();
            try
            {
                await ratings.DrainAsync();
                IO.FileSystem.DeleteFile(item.FileName, IO.UIOption.OnlyErrorDialogs, IO.RecycleOption.SendToRecycleBin, IO.UICancelOption.ThrowException);
                var list = new List<Photo>(photos);
                list.Remove(item);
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
            }
        }

        async void Print()
        {
            Stop();
            var item = Current;
            if (item == null) return;
            try
            {
                var dialog = new PrintDialog();
                if (dialog.ShowDialog() != true) return;
                var data = await Task.Run(() => Decoder.Load(item.FileName, 0));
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
            if (Current == null) return;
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
            if (d != null)
            {
                field(d.Sensor ? "RAW 解码" : d.Embedded ? "内嵌预览" : "尺寸", d.W + " × " + d.H + "    " + d.Size);
                field("源色彩空间", d.ColorName);
                if (RawPreview.Supports(Current.FileName) && (d.Embedded || Current.Inspection != null))
                    Option(RawCommand, "file-image", InspectRaw);
                field("拍摄时间", d.Date);
                field("相机", d.Camera);
                field("镜头", d.Lens);
                field("拍摄参数", d.Exposure);
            }

            field("评分位置", Rating.IsJpeg(Current.FileName) ? "照片内的 XMP 星级" : Path.GetFileName(Rating.Sidecar(Current.FileName)));
            field("所在文件夹", Path.GetDirectoryName(Current.FileName));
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
