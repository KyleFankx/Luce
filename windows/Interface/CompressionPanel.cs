using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Luce
{
    partial class Viewer
    {
        bool compressing, closeAfterExport;
        System.Threading.CancellationTokenSource exporting;
        static string BytesText(long length)
        {
            return length < 1000000 ? (length / 1000.0).ToString("0.#") + " KB" : (length / 1000000.0).ToString("0.00") + " MB";
        }

        static Compressed EncodeJpeg(Photo item, int quality, long limit, bool precise)
        {
            if (!Rating.IsJpeg(item.FileName))
                throw new InvalidOperationException("仅支持 JPG 照片。");
            var source = Decoder.Load(item.FileName, 0);
            if (source.Data.ColorName.Contains("失败"))
                throw new InvalidDataException("无法转换原图色彩配置。");
            return Compressed.Create(source.Image, quality, limit, precise);
        }

        void Compress()
        {
            if (Current == null || busy) return;
            if (exporting != null)
            {
                OpenPanel(PanelMode.Compress, 348);
                PanelHeading("正在导出 JPG");
                Option("停止批量导出", "x", delegate
                {
                    if (exporting != null)
                        exporting.Cancel();
                });
                return;
            }

            if (compressing)
            {
                Notify("正在试算…");
                return;
            }

            OpenPanel(PanelMode.Compress, 348);
            PanelHeading("压缩导出");
            var item = Current;
            var jpgs = photos.Where(p => Rating.IsJpeg(p.FileName)).ToArray();
            bool single = Rating.IsJpeg(item.FileName);
            if (jpgs.Length == 0)
            {
                Caption("此功能仅处理 JPG 照片。当前列表没有 JPG。");
                return;
            }

            if (!single)
                Caption("当前照片将跳过，仅处理列表中的 JPG。");
            var label = Caption("");
            var slider = new Slider
            {
                Minimum = 1,
                Maximum = 100,
                Value = 87,
                IsSnapToTickEnabled = true,
                TickFrequency = 1,
                Margin = new Thickness(0, 4, 0, 8)
            };
            slider.Template = (ControlTemplate)Resources["ZoomTemplate"];
            slider.IsMoveToPointEnabled = true;
            fields.Children.Add(slider);
            Caption("每张大小上限（MB，可留空）");
            var limit = Entry("");
            bool precise = false;
            var mode = ActionButton(fields, null, "切换色度采样", delegate { precise = !precise; }, double.NaN);
            mode.Margin = new Thickness(0, 12, 0, 0);
            var sample = Caption("");
            sample.MinHeight = 28;
            Caption("原分辨率 · sRGB JPEG 副本 · 移除拍摄信息。设置上限后，在所选质量内自动试算。目标过小时跳过。");
            long cap = 0;
            var test = Option("试算当前照片大小", "scan", async delegate
            {
                if (compressing || !single) return;
                compressing = true;
                int q = (int)slider.Value;
                long max = cap;
                bool chroma = precise;
                sample.Text = "正在试算…";
                try
                {
                    var result = await Task.Run(() => EncodeJpeg(item, q, max, chroma));
                    if (q == slider.Value && cap == max && chroma == precise)
                        sample.Text = result.Width + " × " + result.Height + "    " + BytesText(new FileInfo(item.FileName).Length) + " → " + BytesText(result.Bytes.Length) + "\n质量 " + result.Quality + "    " + result.Codec;
                }
                catch (Exception ex)
                {
                    sample.Text = ex.Message;
                }
                finally
                {
                    compressing = false;
                }
            });
            var save = Primary("另存当前照片…", delegate
            {
                if (compressing || !single) return;
                var dlg = new SaveFileDialog
                {
                    Title = "另存压缩副本",
                    Filter = "JPEG|*.jpg",
                    DefaultExt = ".jpg",
                    AddExtension = true,
                    FileName = Path.GetFileNameWithoutExtension(item.Name) + "-Luce.jpg",
                    InitialDirectory = Path.GetDirectoryName(item.FileName),
                    OverwritePrompt = false
                };
                if (dlg.ShowDialog(this) != true) return;
                if (!Rating.IsJpeg(dlg.FileName))
                {
                    Notify("请使用 .jpg 或 .jpeg 扩展名");
                    return;
                }

                ExportJpegs(new[] { item }, dlg.FileName, null, (int)slider.Value, cap, precise, sample);
            });
            var batch = Option("批量导出 " + jpgs.Length + " 张 JPG…", "folder", delegate
            {
                if (exporting != null)
                {
                    exporting.Cancel();
                    return;
                }

                if (compressing) return;
                string folder = ChooseFolder();
                if (folder != null)
                    ExportJpegs(jpgs, null, folder, (int)slider.Value, cap, precise, sample);
            });
            Action update = delegate
            {
                label.Text = "JPEG 质量     " + (int)slider.Value + " / 100";
                mode.Content = Label(precise ? "精细色度    4:4:4     ⇄" : "标准色度    4:2:0     ⇄", 13, White);
                mode.ToolTip = "点击切换色度采样";
                mode.Background = Subtle;
                decimal number = 0;
                bool valid = string.IsNullOrWhiteSpace(limit.Text) || (decimal.TryParse(limit.Text, System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out number) && number >= .001m && number <= 2000);
                cap = valid ? (long)(number * 1000000) : 0;
                sample.Text = valid ? (single && item.Data != null ? item.Data.W + " × " + item.Data.H + "    原图 " + BytesText(item.Data.Bytes) : "") : "请输入 0.001 到 2000 之间的数字。";
                batch.IsEnabled = valid;
                save.IsEnabled = test.IsEnabled = valid && single;
            };
            mode.Click += delegate { update(); };
            slider.ValueChanged += delegate { update(); };
            limit.TextChanged += delegate { update(); };
            update();
        }

        async void ExportJpegs(Photo[] list, string destination, string folder, int quality, long limit, bool precise, TextBlock status)
        {
            if (compressing || busy || exiting) return;
            compressing = true;
            exporting = new System.Threading.CancellationTokenSource();
            if (panelMode == PanelMode.Compress)
            {
                fields.Children.Clear();
                PanelHeading("压缩导出");
                fields.Children.Add(status);
                Option("停止导出", "x", delegate
                {
                    if (exporting != null)
                        exporting.Cancel();
                });
            }

            int saved = 0;
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string error = null;
            try
            {
                await ratings.DrainAsync();
                foreach (var item in list)
                {
                    if (exporting.IsCancellationRequested) break;
                    status.Text = "正在导出  " + item.Name + "    " + saved + " / " + list.Length;
                    string path = destination ?? BatchPath(item, folder, usedNames);
                    try
                    {
                        var length = await Task.Run(delegate
                        {
                            var encoded = EncodeJpeg(item, quality, limit, precise);
                            encoded.WriteNew(path);
                            return encoded.Bytes.Length;
                        });
                        saved++;
                        status.Text = "已另存  " + BytesText(length);
                    }
                    catch (Exception ex)
                    {
                        error = ex.Message;
                    }
                }
            }
            finally
            {
                compressing = false;
                exporting.Dispose();
                exporting = null;
            }

            if (closeAfterExport)
            {
                closeAfterExport = false;
                Close();
                return;
            }

            string summary = "已导出 " + saved + " / " + list.Length + " 张";
            if (error != null || list.Length > 1)
                status.Text = summary + "  " + error;
            if (panelMode == PanelMode.Compress)
            {
                fields.Children.Clear();
                PanelHeading("压缩导出");
                Caption(summary);
                if (error != null)
                    Caption(error);
                else if (list.Length == 1)
                    Caption(status.Text);
                Option("返回压缩设置", "chevron-right", Compress);
            }

            Notify(summary);
        }

        // Number collisions within this batch. WriteNew still protects existing files on disk.
        static string BatchPath(Photo item, string folder, HashSet<string> names)
        {
            string stem = Path.GetFileNameWithoutExtension(item.Name) + "-Luce";
            string name = stem + ".jpg";
            for (int i = 2; !names.Add(name); i++)
                name = stem + "-" + i + ".jpg";
            return Path.Combine(folder, name);
        }
    }
}
