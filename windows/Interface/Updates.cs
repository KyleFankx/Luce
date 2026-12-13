using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Luce
{
    partial class Viewer
    {
        const string UpdatesOff = "开启后从 GitHub 下载新版本，正常退出时更新。";
        bool autoUpdate;
        CancellationTokenSource updateCheck;
        Update pendingUpdate;
        TextBlock updateStatus;
        string updateMessage = UpdatesOff;

        void SetUpdateStatus(string text)
        {
            updateMessage = text;
            if (updateStatus != null) updateStatus.Text = text;
        }

        void ToggleUpdates()
        {
            autoUpdate = !autoUpdate;
            bool saved = SavePreferences();
            if (autoUpdate && saved) StartUpdateCheck();
            else
            {
                CancelUpdate();
                SetUpdateStatus(saved ? UpdatesOff : "设置保存失败，本次不更新。");
            }
        }

        void CancelUpdate()
        {
            if (updateCheck != null) updateCheck.Cancel();
            updateCheck = null;
            pendingUpdate = null;
        }

        async void StartUpdateCheck()
        {
            if (!autoUpdate || updateCheck != null || pendingUpdate != null) return;
            var source = updateCheck = new CancellationTokenSource();
            var token = source.Token;
            SetUpdateStatus("正在检查更新…");
            try
            {
                var next = await Task.Run(() => Update.Check(token), token);
                if (token.IsCancellationRequested) return;
                pendingUpdate = next;
                SetUpdateStatus(next == null ? "已是最新版本" : next.Tag + " 已就绪，正常退出时更新。");
            }
            catch (Exception error)
            {
                if (!token.IsCancellationRequested)
                    SetUpdateStatus(error is InvalidDataException || error is System.Security.Cryptography.CryptographicException
                        ? "更新校验失败，已保留当前版本。" : "暂时无法更新，下次启动时重试。");
            }
            finally
            {
                if (source == updateCheck) updateCheck = null;
                source.Dispose();
            }
        }

        void FinishUpdate()
        {
            var next = pendingUpdate;
            CancelUpdate();
            if (next == null || !autoUpdate) return;
            try { next.Apply(directory); }
            catch (Exception)
            {
                MessageBox.Show("更新未完成。请检查文件夹写入权限，或手动下载新版。", "Luce");
            }
        }
    }
}
