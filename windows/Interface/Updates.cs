using System;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Luce
{
    partial class Viewer
    {
        const string UpdatesOff = "开启后仅检查版本，有更新时在设置旁显示红点。";
        bool autoUpdate;
        CancellationTokenSource updateCheck;
        Button updateDot;
        TextBlock updateStatus;
        string updateMessage = UpdatesOff, newerTag;

        void BuildSettingsButton()
        {
            var anchor = new Grid();
            viewTools.Children.Add(anchor);
            settingsButton = ActionButton(anchor, "settings-2", "设置  Ctrl + ,", Settings);
            updateDot = ActionButton(anchor, null, "查看新版", OpenRelease, 18);
            updateDot.Height = 18;
            updateDot.Content = new Border { Width = 7, Height = 7, Background = Ink("#FF615B"), CornerRadius = new CornerRadius(4) };
            updateDot.Visibility = Visibility.Collapsed;
            updateDot.HorizontalAlignment = HorizontalAlignment.Right;
            updateDot.VerticalAlignment = VerticalAlignment.Top;
            updateDot.Margin = new Thickness(0, -2, -2, 0);
        }

        void OpenRelease()
        {
            if (newerTag == null) return;
            try { Process.Start(new ProcessStartInfo(Release.Tags + newerTag) { UseShellExecute = true }); }
            catch (Exception error) { Error("无法打开 GitHub 发布页", error); }
        }

        void SetUpdateStatus(string text, string tag = null)
        {
            newerTag = tag;
            updateMessage = text;
            if (updateStatus != null)
            {
                updateStatus.Text = text;
                updateStatus.Foreground = tag == null ? Dim : White;
                updateStatus.Cursor = tag == null ? Cursors.Arrow : Cursors.Hand;
            }
            ShowTool(updateDot, tag != null);
            updateDot.ToolTip = text;
            AutomationProperties.SetName(updateDot, text);
        }

        void ToggleUpdates()
        {
            autoUpdate = !autoUpdate;
            bool saved = SavePreferences();
            if (autoUpdate && saved) StartUpdateCheck();
            else
            {
                CancelUpdate();
                SetUpdateStatus(saved ? UpdatesOff : "设置保存失败，本次不检查更新。");
            }
        }

        void CancelUpdate()
        {
            if (updateCheck != null) updateCheck.Cancel();
            updateCheck = null;
        }

        async void StartUpdateCheck()
        {
            if (!autoUpdate || updateCheck != null) return;
            var source = updateCheck = new CancellationTokenSource();
            SetUpdateStatus("正在检查更新…");
            try
            {
                string tag = await Release.Check(source.Token);
                if (!source.IsCancellationRequested)
                    SetUpdateStatus(tag == null ? "已是最新版本" : "发现 " + tag + "，点击前往 GitHub 下载", tag);
            }
            catch (Exception)
            {
                if (!source.IsCancellationRequested) SetUpdateStatus("暂时无法检查更新，下次启动时重试。");
            }
            finally
            {
                if (source == updateCheck) updateCheck = null;
                source.Dispose();
            }
        }
    }
}
