using System;
using System.Windows;
using System.Windows.Controls;

namespace Luce
{
    partial class Viewer
    {
        Connections connections;
        Provider[] drafts;
        int selectedProvider;
        bool returnToReview;
        Func<Provider> readConnectionForm;

        // Drafts live only while Settings is open. Reviews always use the saved provider.
        void LeaveConnectionForm(PanelMode destination)
        {
            if (!IsPreference(destination))
            {
                drafts = null;
                returnToReview = false;
            }
            else if (readConnectionForm != null)
                drafts[selectedProvider] = readConnectionForm();
            if (readConnectionForm != null)
            {
                foreach (var child in fields.Children)
                {
                    var key = child as PasswordBox;
                    if (key != null) key.Clear();
                }
                readConnectionForm = null;
            }
        }

        void GetConnections()
        {
            if (connections != null) return;
            try
            {
                connections = Connections.Read(directory);
            }
            catch (Exception)
            {
                Notify("无法读取已加密的接口设置，请重新配置");
                connections = new Connections();
            }
        }

        void ConfigureAI()
        {
            GetConnections();
            if (drafts == null)
            {
                returnToReview = panelMode == PanelMode.Review;
                drafts = (Provider[])connections.List.Clone();
                selectedProvider = connections.Active;
            }
            ShowConnection(selectedProvider);
        }

        void ShowConnection(int id)
        {
            OpenPreferences(PanelMode.Connection);
            Section("服务商");
            selectedProvider = id;
            Choices(Provider.Names, id, next =>
            {
                if (next != id) ShowConnection(next);
            });
            var provider = drafts[id];
            Caption("视觉模型");
            var model = Entry(provider.Model);
            Caption("接口地址 · Chat Completions");
            var url = Entry(provider.Url);
            url.IsReadOnly = id != 3;
            url.TextWrapping = TextWrapping.Wrap;
            url.Foreground = id == 3 ? White : Dim;
            Caption("API 密钥");
            var key = new PasswordBox
            {
                Background = url.Background,
                BorderThickness = url.BorderThickness,
                BorderBrush = url.BorderBrush,
                Foreground = White,
                CaretBrush = White,
                Padding = url.Padding,
                Password = provider.Key ?? ""
            };
            fields.Children.Add(key);
            if (id == 3)
                url.TextChanged += delegate { key.Clear(); };
            Caption("密钥由当前 Windows 账户加密保存在本机。选择“自定义”可填写兼容接口地址。");
            readConnectionForm = () => new Provider { Model = model.Text, Url = url.Text, Key = key.Password };
            Primary("保存并使用", delegate
            {
                var next = new Provider
                {
                    Model = model.Text.Trim(),
                    Url = url.Text.Trim(),
                    Key = key.Password.Trim()
                };
                try
                {
                    if (!string.IsNullOrWhiteSpace(next.Key) || id == 3)
                        next.Endpoint();
                    var updated = new Connections
                    {
                        Active = id,
                        List = (Provider[])connections.List.Clone()
                    };
                    updated.List[id] = next;
                    updated.Save(directory);
                    connections = updated;
                    if (returnToReview && Current != null) ShowReview();
                    Notify("已保存 " + Provider.Names[id] + " 接口");
                }
                catch (Exception ex)
                {
                    Error("保存失败", ex);
                }
            });
            if (returnToReview) Option("返回审片", "chevron-left", ShowReview);
        }
    }
}
