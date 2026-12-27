using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;

namespace Luce
{
    partial class Viewer
    {
        Button reviewButton;
        CancellationTokenSource reviewing;
        readonly List<Candidate> reviewed = new List<Candidate>();
        Candidate[] remaining = new Candidate[0];
        string reviewStatus, preference = "", reviewModel;
        Provider reviewProvider;
        bool picksOnly;
        int resultPage, scope = 1;
        TextBlock progressText;
        const int PageSize = 10;

        void ResetReview()
        {
            if (reviewing != null)
                reviewing.Cancel();
            reviewing = null;
            reviewed.Clear();
            remaining = new Candidate[0];
            resultPage = 0;
            reviewStatus = null;
            picksOnly = false;
            reviewButton.Content = Label("AI 审片");
            progressText = null;
            reviewProvider = null;
        }

        void Review()
        {
            if (panelMode == PanelMode.Review && details.IsVisible)
            {
                ClosePanel();
                return;
            }

            if (Current == null || RequireLocalPhoto()) ShowReview();
        }

        void UpdateReviewSelection()
        {
            if (reviewing != null) return;
            if (reviewStatus == null)
            {
                ShowReview();
                return;
            }

            foreach (var child in fields.Children.OfType<Button>())
            {
                var entry = child.Tag as Photo;
                if (entry != null)
                    child.Background = Current != null && entry.Jpeg == Current.Jpeg ? Subtle : Brushes.Transparent;
            }
        }

        void ShowReview()
        {
            if (Current == null)
            {
                ConfigureAI();
                return;
            }

            GetConnections();
            OpenPanel(PanelMode.Review, 366);
            PanelHeading("AI 审片");
            var provider = connections.List[connections.Active];
            if (reviewing != null)
            {
                progressText = Caption(reviewStatus);
                Option("停止审片", "x", delegate
                {
                    if (reviewing != null)
                        reviewing.Cancel();
                });
                Caption("可以收起面板继续看图。");
                return;
            }

            if (reviewStatus != null)
            {
                Caption(reviewStatus);
                var picks = reviewed.Where(x => x.Result.Pick).ToArray();
                if (reviewed.Count > 0)
                {
                    Choices(new[] { "全部  " + reviewed.Count, "入选  " + picks.Length }, picksOnly ? 1 : 0, i =>
                    {
                        picksOnly = i == 1;
                        resultPage = 0;
                        ShowReview();
                    });
                    var set = picksOnly ? picks : reviewed.ToArray();
                    foreach (var entry in set.Skip(resultPage * PageSize).Take(PageSize))
                    {
                        var photo = entry.Item;
                        var v = entry.Result;
                        var link = ActionButton(fields, null, photo.Name, delegate { Select(photos.FindIndex(p => p.Jpeg == photo.Jpeg)); }, double.NaN);
                        link.Tag = photo;
                        link.Height = 55;
                        var row = new StackPanel { Width = 277 };
                        var title = new Grid();
                        Place(title, Label(DisplayName(photo))).Margin = new Thickness(0, 0, 109, 0);
                        Place(title, Label((v.Pick ? "选   " : "") + new string('★', v.Stars), 12, Yellow)).HorizontalAlignment = HorizontalAlignment.Right;
                        row.Children.Add(title);
                        var reason = Label(v.Reason, 12, Dim);
                        reason.Margin = new Thickness(0, 4, 0, 0);
                        row.Children.Add(reason);
                        link.ToolTip = MultipleFolders ? photo.FileName + "\n" + v.Reason : v.Reason;
                        link.Content = row;
                        if (Current != null && photo.Jpeg == Current.Jpeg)
                            link.Background = Subtle;
                    }

                    if (set.Length > PageSize)
                    {
                        var pager = Line(HorizontalAlignment.Center);
                        fields.Children.Add(pager);
                        ActionButton(pager, "chevron-left", "上一页", delegate
                        {
                            resultPage--;
                            ShowReview();
                        }).IsEnabled = resultPage > 0;
                        pager.Children.Add(Label((resultPage + 1) + " / " + ((set.Length + PageSize - 1) / PageSize), 12, Dim));
                        ActionButton(pager, "chevron-right", "下一页", delegate
                        {
                            resultPage++;
                            ShowReview();
                        }).IsEnabled = (resultPage + 1) * PageSize < set.Length;
                    }

                    var eligible = set.Where(x => x.CanApply).ToArray();
                    Primary((picksOnly ? "写入入选星级" : "写入建议星级") + "  ·  " + eligible.Length + " 张", delegate { ApplyReviews(eligible); }).IsEnabled = eligible.Length > 0 && !busy;
                    Caption("点击照片名查看。批量写入会跳过已有评分和手动改过的照片。");
                }

                if (remaining.Length > 0)
                {
                    if (reviewProvider == provider)
                        Option("继续未完成的 " + remaining.Length + " 张", "play", delegate { StartReview(remaining); });
                    else
                        Caption("已切换接口，请重新选择范围并确认发送。");
                }

                Option("重新选择范围", "chevron-right", delegate
                {
                    ResetReview();
                    ShowReview();
                });
                return;
            }

            if (Current.IsCamera)
            {
                Caption("相机直连仅供查看，请换用读卡器审片。");
                return;
            }
            Option(Provider.Names[connections.Active] + "    " + provider.Model, "settings-2", ConfigureAI).Background = Subtle;
            try
            {
                provider.Endpoint();
            }
            catch (Exception)
            {
                Caption("先配置视觉模型和 API 密钥。");
                Primary("配置接口", ConfigureAI);
                return;
            }

            Caption("审片范围");
            Choices(new[] { "当前照片", "连续照片", isFavorites ? "全部收藏" : MultipleFolders ? "全部文件夹" : "整个文件夹" }, scope, i =>
            {
                scope = i;
                ShowReview();
            });
            int first = scope == 2 ? 0 : index;
            var snapshot = photos;
            TextBox count = null;
            if (scope == 1)
            {
                Caption("从「" + Current.Name + "」起的张数");
                count = Entry(Math.Min(photos.Count - index, 6).ToString());
            }

            Caption("选片偏好（选填）");
            var prompt = Entry(preference);
            prompt.TextWrapping = TextWrapping.Wrap;
            prompt.MinHeight = 52;
            prompt.MaxLength = 500;
            prompt.TextChanged += delegate { preference = prompt.Text; };
            var hint = Caption("");
            int n = scope == 2 ? photos.Count : 1;
            var start = Primary("开始审片", delegate
            {
                if (snapshot != photos) return;
                StartReview(snapshot.Skip(first).Take(n).Select(p => new Candidate(p.Jpeg)).ToArray());
            });
            Action refresh = delegate
            {
                bool valid = count == null || (int.TryParse(count.Text, out n) && n > 0 && n <= photos.Count - first);
                start.IsEnabled = valid;
                hint.Text = valid ? "将 " + n + " 张压缩 JPEG 发送到 " + provider.Endpoint().Host + "，每组最多 6 张。长边最多 1536 像素，移除拍摄信息。RAW 仅读取内嵌预览。服务商可能计费。" : "请输入 1 至 " + (photos.Count - first) + " 之间的张数。";
            };
            if (count != null)
                count.TextChanged += delegate { refresh(); };
            refresh();
        }

        async void StartReview(Candidate[] batch)
        {
            if (busy || exiting || reviewing != null || batch.Length == 0 || !SelectionReady()) return;
            if (batch.Any(c => c.Item.IsCamera)) { Notify("所选范围包含直连相机照片，请换用读卡器审片"); return; }
            var source = new CancellationTokenSource();
            reviewing = source;
            var provider = connections.List[connections.Active];
            string prompt = preference;
            reviewProvider = provider;
            reviewModel = provider.Model;
            reviewStatus = "正在准备压缩图…";
            reviewButton.Content = Label("审片中", 13, Accent);
            ShowReview();
            var pending = new List<Candidate>();
            int next = 0;
            string error = null;
            try
            {
                await ratings.DrainAsync();
                while (next < batch.Length)
                {
                    source.Token.ThrowIfCancellationRequested();
                    var group = batch.Skip(next).Take(ReviewClient.BatchSize).ToArray();
                    await Task.Run(() => ReviewClient.Send(provider, group, prompt, source.Token), source.Token);
                    if (reviewing != source) return;
                    foreach (var c in group)
                    {
                        if (c.Result != null)
                            reviewed.Add(c);
                        else
                            pending.Add(c);
                    }

                    next += group.Length;
                    reviewStatus = reviewModel + "    " + next + " / " + batch.Length;
                    if (progressText != null)
                        progressText.Text = reviewStatus;
                }
            }
            catch (OperationCanceledException)
            {
                error = source.IsCancellationRequested ? "已停止" : "连接超时";
            }
            catch (InvalidDataException e)
            {
                error = e.Message;
            }
            catch (InvalidOperationException e)
            {
                error = e.Message;
            }
            catch (Exception)
            {
                error = "连接失败，请检查接口和网络。";
            }
            finally
            {
                source.Dispose();
                if (reviewing == source)
                {
                    reviewing = null;
                    remaining = pending.Concat(batch.Skip(next)).ToArray();
                    reviewStatus = (error ?? reviewModel) + "    已审 " + reviewed.Count + " 张" + (remaining.Length == 0 ? "" : "，待处理 " + remaining.Length + " 张");
                    reviewButton.Content = Label("审片结果", 12, Accent);
                    if (panelMode == PanelMode.Review && details.IsVisible)
                        ShowReview();
                    else
                        Notify(reviewStatus);
                }
            }
        }

        async void ApplyReviews(Candidate[] candidates)
        {
            if (busy || exiting || candidates.Length == 0 || !SelectionReady()) return;
            string question = "将为 " + candidates.Length + " 张未评分照片写入建议星级。JPG 写入文件，RAW 写入 XMP。合并组同步写入两份。继续吗？";
            if (MessageBox.Show(this, question, "Luce", MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            if (!SelectionReady()) return;
            busy = true;
            CancelOpen();
            int saved = 0;
            var activePhotos = new HashSet<Photo>(PhotoPairs.Expand(photos));
            try
            {
                await ratings.DrainAsync();
                foreach (var c in candidates)
                {
                    if (!activePhotos.Contains(c.Item) || !c.CanApply) continue;
                    if (!await ratings.ApplySuggestionAsync(c.Item, c.Result.Stars, c.Revision, c.Unchanged)) continue;
                    saved++;
                }
            }
            finally
            {
                busy = false;
                ResumeClose();
            }

            if (exiting || closeRequested) return;
            RefreshRating();
            PaintStrip();
            if (panelMode == PanelMode.Review)
                ShowReview();
            Notify("已写入 " + saved + " 张，跳过或失败 " + (candidates.Length - saved) + " 张");
        }
    }
}
