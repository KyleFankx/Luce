using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Luce
{
    partial class Viewer
    {
        double aboutScroll;

        void Help()
        {
            bool returning = panelMode == PanelMode.License;
            OpenPreferences(PanelMode.About);
            var version = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
            var name = Label("Luce", 22);
            name.FontWeight = FontWeights.Medium;
            var product = new Grid { Margin = new Thickness(6, 13, 6, 3) };
            Place(product, name);
            Place(product, Label(version + "   /   Windows x64", 12, Dim)).HorizontalAlignment = HorizontalAlignment.Right;
            fields.Children.Add(product);
            Switch("自动检查更新", null, ToggleUpdates).IsChecked = autoUpdate;
            updateStatus = Caption("");
            updateStatus.MouseLeftButtonUp += delegate { OpenRelease(); };
            SetUpdateStatus(updateMessage, newerTag);
            Component("Luce · GPLv3", "© 2026 KyleFankx · 无担保，可按许可修改和分发", "GPL-3.0-only", "gpl",
                "https://github.com/KyleFankx/Luce");
            Caption("JPG 星级写入照片元数据，RAW 使用同名 .xmp，其他格式使用完整文件名加 .xmp。旋转仅影响本次预览。");

            Section("开源组件");
            Component("LibRaw 202611", "相机 RAW 解码", "LGPL 2.1", "raw-license",
                "https://github.com/LibRaw/LibRaw/tree/c0775147f3f6b8f5d92b62daec04f195c227740b");
            Component("libjpeg-turbo 3.2.1", "JPEG 压缩", "IJG / BSD", "credits",
                "https://github.com/libjpeg-turbo/libjpeg-turbo");
            Component("Compact ICC Profiles", "色彩空间转换", "CC0 1.0", "cc0",
                "https://github.com/saucecontrol/Compact-ICC-Profiles");
            Component("Lucide", "界面图标", "ISC / MIT", "license", "https://lucide.dev/");
            Section("界面字体");
            Component("HarmonyOS Sans SC", "中文", "HarmonyOS Sans Fonts License Agreement", "harmony",
                "https://developer.huawei.com/consumer/cn/doc/design-guides/font-0000001828772001/");
            Component("Inter", "西文与数字", "SIL OFL 1.1", "inter", "https://rsms.me/inter/");
            Section("运行组件");
            Caption("Microsoft Visual C++ OpenMP x64  14.51.36231\n© Microsoft Corporation. All rights reserved.");
            if (returning) panelScroll.ScrollToVerticalOffset(aboutScroll);
        }

        void Component(string name, string role, string license, string resource, string url)
        {
            var button = ActionButton(fields, null, name + "  ·  " + license,
                () => ShowLicense(name, license, resource, url), double.NaN);
            button.Height = 54;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var line = new Grid { Margin = new Thickness(6, 0, 6, 0) };
            var text = Place(line, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 21, 0) });
            text.Children.Add(Label(name, 13));
            var description = Label(role + "    ·    " + license, 11.5, Dim);
            description.Margin = new Thickness(0, 3, 0, 0);
            text.Children.Add(description);
            Place(line, Icon("chevron-right", 15, Dim)).HorizontalAlignment = HorizontalAlignment.Right;
            button.Content = line;
        }

        void ShowLicense(string name, string license, string resource, string url)
        {
            aboutScroll = panelScroll.VerticalOffset;
            OpenPanel(PanelMode.License, PreferenceWidth);
            PanelHeading(name, Help);
            Option("项目主页", "arrow-up-right", delegate
            {
                try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
                catch (Exception error) { Error("无法打开项目主页", error); }
            }).ToolTip = url;
            Section(license);
            using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)))
            {
                var text = Caption(reader.ReadToEnd().TrimEnd('\0'));
                text.Foreground = Ink("#C6C6CB");
                text.TextTrimming = TextTrimming.None;
            }
        }
    }
}
