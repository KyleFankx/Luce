using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Luce
{
    partial class Viewer
    {
        sealed class Shortcut
        {
            public string Id, Title, Default, Gesture;
            public Action Run;
            public int Step;
            public bool Global, Repeat;
        }

        readonly List<Shortcut> shortcuts = new List<Shortcut>();
        ModifierKeys compareModifier = ModifierKeys.Control, linkModifier = ModifierKeys.Control;
        Shortcut recording;
        TextBlock recordingText;
        string ShortcutFile { get { return Path.Combine(directory, "shortcuts.txt"); } }

        static readonly ModifierKeys[] mouseOptions =
        {
            ModifierKeys.Control,
            ModifierKeys.Shift,
            ModifierKeys.Alt
        };
        static string ModifierName(ModifierKeys modifier)
        {
            return modifier == ModifierKeys.Control ? "Ctrl" : modifier.ToString();
        }

        void BindStep(string id, string title, string key, int step)
        {
            shortcuts.Add(new Shortcut { Id = id, Title = title, Default = key, Gesture = key, Step = step, Global = true });
        }

        void Bind(string id, string title, string gesture, Action run, bool global = false, bool repeat = false)
        {
            shortcuts.Add(new Shortcut { Id = id, Title = title, Default = gesture, Gesture = gesture, Run = run, Global = global, Repeat = repeat });
        }

        void SetupShortcuts()
        {
            BindStep("previous", "上一张", "Left", -1);
            BindStep("next", "下一张", "Right", 1);
            Bind("compare", "对比 / 退出对比", "C", CompareNext);
            Bind("graph", "显示或隐藏直方图", "G", ToggleGraph);
            Bind("channel", "切换 RGB 通道", "Shift+G", CycleGraph);
            Bind("hdr", "HDR 预览", "Ctrl+H", ToggleHdr);
            Bind("fit", "适应窗口", "Ctrl+D0", Fit);
            Bind("actual", "原始大小", "Ctrl+D1", () => Zoom(1, null));
            Bind("zoom", "切换缩放", "Space", () => ToggleZoom(null));
            Bind("plus", "放大", "OemPlus", () => Zoom(ZoomFactor() * 1.25, null), false, true);
            Bind("minus", "缩小", "OemMinus", () => Zoom(ZoomFactor() / 1.25, null), false, true);
            Bind("strip", "显示或隐藏胶片带", "T", ToggleStrip);
            Bind("screen", "全屏", "F11", Fullscreen);
            Bind("info", "照片信息", "I", Info);
            Bind("rotate", "向左旋转预览", "R", Rotate);
            Bind("favorite", "收藏", "H", ToggleFavorite);
            for (int i = 0; i <= 5; i++)
            {
                int rating = i;
                Bind("star" + i, i == 0 ? "清除评分" : i + " 星", "D" + i, () => Rate(rating));
            }

            Bind("review", "AI 审片", "A", Review);
            Bind("save", "压缩导出", "Ctrl+S", Compress);
            Bind("copy", "复制照片", "Ctrl+C", Copy);
            Bind("print", "打印", "Ctrl+P", Print);
            Bind("reveal", "在文件夹中显示", "Ctrl+E", Reveal);
            Bind("delete", "移到回收站", "Delete", Recycle);
            Bind("slide", "播放或暂停照片", "F5", SlideShow);
            Bind("first", "第一张", "Home", delegate
            {
                Stop();
                Select(0);
            });
            Bind("last", "最后一张", "End", delegate
            {
                Stop();
                Select(photos.Count - 1);
            });
            BindStep("previousPage", "上一张（备用）", "PageUp", -1);
            BindStep("nextPage", "下一张（备用）", "PageDown", 1);
            Bind("file", "打开照片", "Ctrl+O", OpenFile, true);
            Bind("folder", "打开文件夹", "Ctrl+Shift+O", OpenFolder, true);
            Bind("settings", "设置", "Ctrl+OemComma", Settings, true);
            Bind("keys", "键盘与鼠标", "F1", ShowShortcuts, true);
            Bind("addFolder", "添加文件夹", "Ctrl+Shift+A", AddFolders, true);
            Bind("addFile", "添加照片", "Ctrl+A", AddFiles);
            Bind("stacks", "按星级分组", "Ctrl+Shift+G", ToggleStacks);
            Bind("pair", "切换同组 JPG / RAW", "Ctrl+J", SwapPair);
            Bind("raw", "原始 RAW / 机内预览", "Ctrl+R", InspectRaw);
            try
            {
                if (File.Exists(ShortcutFile))
                    LoadKeys(File.ReadAllLines(ShortcutFile));
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        void LoadKeys(string[] lines)
        {
            var map = new Dictionary<string, string>();
            foreach (var line in lines)
            {
                var pair = line.Split('=');
                if (pair.Length != 2) continue;
                if (pair[0] == "click" || pair[0] == "wheel")
                {
                    ModifierKeys mod;
                    if (Enum.TryParse(pair[1], out mod) && mouseOptions.Contains(mod))
                    {
                        if (pair[0] == "click")
                            compareModifier = mod;
                        else
                            linkModifier = mod;
                    }
                }
                else
                    map[pair[0]] = pair[1];
            }

            var used = new HashSet<string>();
            foreach (var item in shortcuts)
            {
                string value;
                if (!map.TryGetValue(item.Id, out value))
                    value = item.Default;
                Key key;
                if (value != "" && (!Enum.TryParse(value.Split('+').Last(), out key) || !used.Add(value)))
                    value = "";
                item.Gesture = value;
            }
        }

        IEnumerable<string> KeyLines()
        {
            yield return "click=" + compareModifier;
            yield return "wheel=" + linkModifier;
            foreach (var item in shortcuts)
                yield return item.Id + "=" + item.Gesture;
        }

        void SaveKeys()
        {
            try
            {
                Directory.CreateDirectory(directory);
                File.WriteAllLines(ShortcutFile, KeyLines());
            }
            catch (Exception)
            {
                Notify("无法保存快捷键，当前设置在本次运行中有效");
            }

            PaintStrip();
        }

        static string Gesture(Key key, ModifierKeys mod)
        {
            if (key >= Key.NumPad0 && key <= Key.NumPad9)
                key = Key.D0 + (key - Key.NumPad0);
            if (key == Key.Add)
                key = Key.OemPlus;
            if (key == Key.Subtract)
                key = Key.OemMinus;
            string name = key == Key.PageUp ? "PageUp" : key == Key.PageDown ? "PageDown" : key.ToString();
            return (mod.HasFlag(ModifierKeys.Control) ? "Ctrl+" : "") + (mod.HasFlag(ModifierKeys.Alt) ? "Alt+" : "") + (mod.HasFlag(ModifierKeys.Shift) ? "Shift+" : "") + name;
        }

        static string FormatKey(string value)
        {
            if (value == "") return "—";
            var keys = value.Split('+');
            string name = keys.Last();
            if (name.Length == 2 && name[0] == 'D' && char.IsDigit(name[1]))
                name = name.Substring(1);
            keys[keys.Length - 1] = name.Replace("OemComma", ",").Replace("OemPlus", "+").Replace("OemMinus", "−").Replace("Left", "←").Replace("Right", "→").Replace("Space", "空格");
            return string.Join(" + ", keys);
        }

        string KeyHint(string id)
        {
            return FormatKey(shortcuts.First(x => x.Id == id).Gesture);
        }

        void ShowShortcuts()
        {
            if (panelMode == PanelMode.Keys)
            {
                ClosePanel();
                return;
            }

            RenderShortcuts();
        }

        void RenderShortcuts()
        {
            OpenPreferences(PanelMode.Keys);
            Section("鼠标");
            Caption("拖出原文件  ·  拖动适屏照片或底部缩略图");
            Caption("加入或移出对比  ·  修饰键 + 单击缩略图");
            AddMouseChoice(true);
            Caption("联动缩放与平移  ·  修饰键 + 滚轮或拖动");
            AddMouseChoice(false);
            Section("键盘");
            Caption("选择命令后按下新按键，退格清除，Esc 取消。");
            foreach (var item in shortcuts)
            {
                var text = Label(FormatKey(item.Gesture), 11.5, White);
                Action record = delegate
                {
                    EndRecording();
                    recording = item;
                    recordingText = text;
                    text.Foreground = Yellow;
                    text.Text = "请按键…";
                };
                var keycap = new Border
                {
                    Background = Ink("#303033"),
                    BorderBrush = Ink("#414145"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(7, 2, 7, 2),
                    MinWidth = 24,
                    MaxWidth = 140,
                    Child = text
                };
                text.HorizontalAlignment = HorizontalAlignment.Center;
                RowButton(item.Title, keycap, record);
            }

            Option("恢复默认快捷键", "rotate-ccw", delegate
            {
                foreach (var item in shortcuts)
                    item.Gesture = item.Default;
                compareModifier = linkModifier = ModifierKeys.Control;
                SaveKeys();
                RenderShortcuts();
            });
        }

        void AddMouseChoice(bool click)
        {
            Choices(mouseOptions.Select(ModifierName).ToArray(), Array.IndexOf(mouseOptions, click ? compareModifier : linkModifier), delegate (int i)
            {
                if (click)
                    compareModifier = mouseOptions[i];
                else
                    linkModifier = mouseOptions[i];
                SaveKeys();
                RenderShortcuts();
            });
        }

        void EndRecording()
        {
            if (recording == null) return;
            recordingText.Text = FormatKey(recording.Gesture);
            recordingText.Foreground = White;
            recordingText = null;
            recording = null;
        }

        bool AssignGesture(Shortcut item, string value)
        {
            var used = shortcuts.FirstOrDefault(x => x != item && value != "" && x.Gesture == value);
            if (used != null)
            {
                Notify("已用于「" + used.Title + "」，请换一个组合键");
                return false;
            }

            item.Gesture = value;
            return true;
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            Key k = e.Key == Key.System ? e.SystemKey : e.Key;
            var mod = Keyboard.Modifiers;
            if (mod.HasFlag(ModifierKeys.Windows) || (k == Key.F4 && mod.HasFlag(ModifierKeys.Alt))) return;
            if (Navigating && k == Key.Escape && recording == null && (menu == null || !menu.IsOpen))
            {
                e.Handled = true;
                if (slide.IsEnabled) Stop();
                else StopNavigation();
                if (fullScreen) Fullscreen();
                return;
            }
            if (fullScreen && k == Key.Escape)
            {
                e.Handled = true;
                if (!e.IsRepeat) Fullscreen();
                return;
            }
            if (recording != null)
            {
                e.Handled = true;
                if (k == Key.Escape)
                {
                    EndRecording();
                    return;
                }

                if (e.IsRepeat || k == Key.ImeProcessed || k == Key.None ||
                    k == Key.LeftCtrl || k == Key.RightCtrl || k == Key.LeftAlt || k == Key.RightAlt ||
                    k == Key.LeftShift || k == Key.RightShift) return;
                if (AssignGesture(recording, k == Key.Back ? "" : Gesture(k, mod)))
                {
                    EndRecording();
                    SaveKeys();
                }

                return;
            }

            if (menu != null && menu.IsOpen)
            {
                if (k == Key.Escape)
                    menu.IsOpen = false;
                return;
            }

            if (panelMode != PanelMode.None && k == Key.Escape)
            {
                BackOrClose();
                e.Handled = true;
                return;
            }

            if (panelMode != PanelMode.None && k == Key.Space && Keyboard.FocusedElement is System.Windows.Controls.Primitives.ButtonBase) return;
            if (Keyboard.FocusedElement is TextBox || Keyboard.FocusedElement is PasswordBox || exiting) return;
            if (panelMode == PanelMode.Compress && Keyboard.FocusedElement is Slider && (k == Key.Left || k == Key.Right)) return;
            if (k == Key.Escape)
            {
                e.Handled = true;
                if (slide.IsEnabled)
                    Stop();
                else if (Comparing)
                    Select(index);
                else if (Current != null)
                    Fit();
                return;
            }

            string gesture = Gesture(k, mod);
            var command = shortcuts.FirstOrDefault(x => x.Gesture == gesture);
            if (command == null || (!command.Global && Current == null) || (busy && command.Id != "screen")) return;
            e.Handled = true;
            if (command.Step != 0) Move(command.Step, k, e.IsRepeat, e.Timestamp);
            else if (!e.IsRepeat || command.Repeat) command.Run();
        }
    }
}
