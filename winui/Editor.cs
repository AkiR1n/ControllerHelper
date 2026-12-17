using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace ControllerHelper;

public sealed partial class Dashboard
{
    TextBlock? diag, readings, managedState;
    readonly Dictionary<int, Border> sourceBadges = new();
    int mappingLayerIndex;
    bool onlyModifiedFilter;

    static readonly Profile DefaultProfileRef = new();

    static void Hint(Panel page, string label) => page.Children.Add(new TextBlock
    {
        Text = label, TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Opacity = .72, LineHeight = 19
    });
    static void Header(Panel page, string label) => page.Children.Add(new TextBlock
    {
        Text = label, Tag = "section", FontSize = 15.5, FontWeight = FontWeights.SemiBold, Margin = new(0, 4, 0, 0)
    });
    void ButtonRow(Panel page, string label, Func<Task> action)
    {
        var button = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Stretch };
        button.Click += async (_, _) =>
        {
            try { await action(); }
            catch (Exception e) { await app.ShowMessageAsync(XamlRoot, RequestedTheme, "操作失败", e.Message); }
        };
        page.Children.Add(button);
    }
    void ButtonRow(Panel page, string label, Action action) =>
        ButtonRow(page, label, () => { action(); return Task.CompletedTask; });

    Grid Row(Panel page, string text, int width, FrameworkElement control)
    {
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new() { Width = new(width) });
        row.ColumnDefinitions.Add(new());
        var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        row.Children.Add(label);
        if (control is Control) Microsoft.UI.Xaml.Automation.AutomationProperties.SetLabeledBy(control, label);
        Grid.SetColumn(control, 1);
        row.Children.Add(control);
        page.Children.Add(row);
        return row;
    }

    readonly Dictionary<string, KeyVisual> icons = new();
    KeyVisual Key(string name) => icons.TryGetValue(name, out var icon) ? icon : icons[name] = new(name);
    internal Grid? MappingTiles;

    static void Describe(FrameworkElement view, string text)
    {
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(view, text);
        ToolTipService.SetToolTip(view, text);
    }

    internal void HighlightPressedSources(int bits)
    {
        if (sourceBadges.Count == 0) return;
        bool isDark = ActualTheme == ElementTheme.Dark;
        var normalBg = (Brush)Application.Current.Resources["CardBackgroundFillColorSecondaryBrush"];
        var activeBg = new SolidColorBrush(ProtocolTheme.WithAlpha(ProtocolTheme.InputColor(app.engine?.Current.Model, false, false), isDark ? (byte)110 : (byte)85));
        var activeBorder = new SolidColorBrush(ProtocolTheme.InputHiColor(app.engine?.Current.Model, false, false));
        foreach (var (idx, badge) in sourceBadges)
        {
            bool pressed = (bits & (1 << idx)) != 0;
            badge.Background = pressed ? activeBg : normalBg;
            badge.BorderBrush = pressed ? activeBorder : null;
            badge.BorderThickness = new Thickness(pressed ? 1.5 : 0);
        }
    }

    Button KeyPicker(string label, string[] values, int index, Action<int> update, bool modified = false)
    {
        var button = new Button
        {
            Height = 38, MinWidth = 0, Padding = new(0), CornerRadius = new(8),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        bool xbox = Edited.Xbox && label != "修饰键";
        void Display(int selected, bool isMod)
        {
            index = selected;
            button.Content = Key(values[index]).Icon(xbox);
            Describe(button, label + " → " + values[index] + (isMod ? "（已修改）" : ""));
            button.BorderThickness = new Thickness(isMod ? 1.6 : 1);
            if (isMod) button.BorderBrush = new SolidColorBrush(app.Accent);
            else button.ClearValue(Control.BorderBrushProperty);
        }
        Display(index, modified);
        var panel = new Grid { ColumnSpacing = 6, RowSpacing = 6, Padding = new(10), CornerRadius = new(8) };
        var flyout = new Flyout
        {
            Content = panel,
            FlyoutPresenterStyle = new Style(typeof(FlyoutPresenter))
            {
                Setters = { new Setter(Control.CornerRadiusProperty, new CornerRadius(8)), new Setter(Control.PaddingProperty, new Thickness(0)) }
            }
        };
        button.Flyout = flyout;
        flyout.Opening += (_, _) =>
        {
            panel.RequestedTheme = ActualTheme;
            byte tone = ActualTheme == ElementTheme.Dark ? (byte)36 : (byte)246;
            panel.Background = new SolidColorBrush(Color.FromArgb(255, tone, tone, tone));
            if (panel.Children.Count == 0)
            {
                const int columns = 5;
                for (int i = 0; i < columns; i++) panel.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
                for (int i = 0; i < values.Length; i++)
                {
                    int item = i;
                    if (i % columns == 0) panel.RowDefinitions.Add(new() { Height = GridLength.Auto });
                    var tile = new Button { Width = 40, Height = 40, Padding = new(0), CornerRadius = new(8), Content = Key(values[i]).Icon(xbox) };
                    Describe(tile, values[i]);
                    tile.Click += (_, _) =>
                    {
                        flyout.Hide();
                        if (syncing || item == index) return;
                        update(item);
                        app.Change();
                        BuildEditor();
                    };
                    Grid.SetRow(tile, i / columns); Grid.SetColumn(tile, i % columns);
                    panel.Children.Add(tile);
                }
            }
            for (int i = 0; i < values.Length; i++)
            {
                var tile = (Button)panel.Children[i];
                tile.BorderThickness = new(i == index ? 2 : 1);
                if (i == index) tile.BorderBrush = new SolidColorBrush(app.Accent);
                else tile.ClearValue(Control.BorderBrushProperty);
            }
        };
        return button;
    }

    void MapRow(Panel page, int sourceIndex, string label, Button target)
    {
        var row = new Grid { ColumnSpacing = 3 };
        row.ColumnDefinitions.Add(new() { Width = new(38) });
        row.ColumnDefinitions.Add(new() { Width = new(16) });
        row.ColumnDefinitions.Add(new());
        var source = new Border
        {
            Height = 38, CornerRadius = new(8), Child = Key(label).Icon(),
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorSecondaryBrush"]
        };
        Describe(source, label);
        if (sourceIndex >= 0) sourceBadges[sourceIndex] = source;
        var arrow = new FontIcon { Glyph = "\uE72A", FontSize = 11, Opacity = .58, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(arrow, 1); Grid.SetColumn(target, 2);
        row.Children.Add(source); row.Children.Add(arrow); row.Children.Add(target);
        page.Children.Add(row);
    }

    void Choice(Panel page, string label, string[] values, int index, Action<int> update, int width = 134, int sourceIndex = -1, bool modified = false)
    {
        if (sourceIndex >= 0)
        {
            MapRow(page, sourceIndex, label, KeyPicker(label, values, index, update, modified));
            return;
        }
        if (label == "修饰键")
        {
            var modifier = KeyPicker(label, values, index, update);
            modifier.Width = 96; modifier.HorizontalAlignment = HorizontalAlignment.Left;
            Row(page, label, width, modifier);
            return;
        }
        var box = new PageComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 0, ItemsSource = values };
        box.SelectedIndex = index;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, label);
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0 && !syncing) { update(box.SelectedIndex); app.Change(); } };
        Row(page, label, width, box);
    }

    Grid SwitchRow(Panel page, string text, ToggleSwitch control)
    {
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        row.Children.Add(label);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetLabeledBy(control, label);
        Grid.SetColumn(control, 1);
        row.Children.Add(control);
        page.Children.Add(row);
        return row;
    }

    // Unified right-aligned Settings Card ToggleSwitch across the entire application.
    ToggleSwitch Toggle(Panel page, string label, bool value, Action<bool> update, int width = 220)
    {
        var box = new ToggleSwitch { OffContent = "", OnContent = "", MinWidth = 0, Width = 40, IsOn = value, HorizontalAlignment = HorizontalAlignment.Right };
        Describe(box, label);
        box.Toggled += (_, _) => { if (!syncing) { update(box.IsOn); app.Change(); } };
        SwitchRow(page, label, box);
        return box;
    }

    PageSlider SliderRow(Panel page, string label, int min, int max, int value, Action<int> update)
    {
        string Caption(int n) => n < 0 ? "保持" : n + "%";
        var slider = new PageSlider { Minimum = min, Maximum = max, StepFrequency = 1, Value = value };
        var row = Row(page, label, 130, slider);
        var number = new TextBlock { Text = Caption(value), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        row.ColumnDefinitions.Add(new() { Width = new(54) }); Grid.SetColumn(number, 2); row.Children.Add(number);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(slider, label);
        if (label == "震动强度") motor = slider;
        slider.ValueChanged += (_, e) =>
        {
            int n = (int)e.NewValue; number.Text = Caption(n);
            if (!syncing) { update(n); AxisView?.Refresh(); app.Change(); }
        };
        return slider;
    }

    static void ArrangeTiles(Grid grid, double width, int min = 126)
    {
        int count = Math.Clamp((int)((width + 16) / min), 2, 5);
        if (grid.ColumnDefinitions.Count == count) return;
        grid.ColumnDefinitions.Clear(); grid.RowDefinitions.Clear();
        for (int i = 0; i < count; i++) grid.ColumnDefinitions.Add(new());
        for (int k = 0; k < grid.Children.Count; k++)
        {
            if (k % count == 0) grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
            Grid.SetRow((FrameworkElement)grid.Children[k], k / count); Grid.SetColumn((FrameworkElement)grid.Children[k], k % count);
        }
    }

    // ==================== DIRECT MODE: DUELSENSE NATIVE 4-CHANNEL AUDIO & HAPTICS GUARD ====================
    void DirectGuardPage(Profile p)
    {
        var bannerCard = SupportGroup("原生直连已启用", "\uE703");
        Hint(bannerCard, "ControllerHelper 已完全释放实体手柄 HID 接口，零转换延迟，保留游戏原生自适应扳机、光条与声学触觉。下方音频与麦克风护航不占用 HID，直连期间可持续生效。");

        var refreshBtn = new Button { Content = "刷新", Height = 28, Padding = new(10, 0, 10, 0), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right };
        var audioCard = SupportGroup("DualSense 四声道触觉与音频护航（USB）", "\uE767", refreshBtn);
        var statusLine = new TextBlock { Text = "正在检测 Windows 音频端点…", FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        var detailLine = new TextBlock { Text = "", FontSize = 12, Opacity = .76, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        var hijackBar = new InfoBar { Severity = InfoBarSeverity.Warning, IsClosable = false, IsOpen = false, Visibility = Visibility.Collapsed };
        audioCard.Children.Add(statusLine);
        audioCard.Children.Add(detailLine);
        audioCard.Children.Add(hijackBar);

        var testFeedback = new TextBlock { FontSize = 12, Opacity = .82, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        var testQuadBtn = new Button { Content = "测试 4ch 左右触觉", Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var testChimeBtn = new Button { Content = "试听扬声器双音" };
        var openSoundBtn = new Button { Content = "打开 Windows 扬声器配置" };

        async Task RefreshHealth()
        {
            if (App.Testing)
            {
                statusLine.Text = "4 声道（Quadraphonic）检测就绪";
                return;
            }
            refreshBtn.IsEnabled = false;
            try
            {
                var h = await Task.Run(AudioGuard.Inspect);
                if (!h.Found || !h.HasRender)
                {
                    statusLine.Text = "未检测到 DualSense USB 音频设备";
                    detailLine.Text = "原生高精度触觉需要通过 USB 连接手柄；蓝牙模式下仅支持基础震动。";
                    detailLine.Visibility = Visibility.Visible;
                    hijackBar.IsOpen = false; hijackBar.Visibility = Visibility.Collapsed;
                }
                else
                {
                    statusLine.Text = h.Quadraphonic
                        ? $"✓ 4 声道（Quadraphonic）已就绪 · 当前音量 {h.VolumePercent}%{(h.RenderMuted ? "（已静音！）" : "")}"
                        : $"⚠ 当前为 {h.Channels} 声道立体声 — 游戏原生触觉可能失效！";
                    detailLine.Text = h.Quadraphonic
                        ? $"{h.DeviceName} · 建议将触觉音量保持在 80%–100% 以获得完整音圈马达振幅。"
                        : "请点下方「打开 Windows 扬声器配置」→ 选中 Wireless Controller → 配置 → 选择「四声道」。";
                    detailLine.Visibility = Visibility.Visible;

                    if (h.DefaultRenderHijacked || h.DefaultCaptureHijacked)
                    {
                        hijackBar.Message = h.DefaultRenderHijacked && h.DefaultCaptureHijacked
                            ? "Windows 已将默认播放和录音设备切到了手柄，可能导致电脑主音箱无声或语音软件切麦。"
                            : h.DefaultRenderHijacked
                                ? "Windows 已将默认播放设备切到了手柄，可能导致电脑主音箱无声。"
                                : "Windows 已将默认麦克风切到了手柄自带麦。";
                        hijackBar.IsOpen = true; hijackBar.Visibility = Visibility.Visible;
                    }
                    else
                    {
                        hijackBar.IsOpen = false; hijackBar.Visibility = Visibility.Collapsed;
                    }
                }
            }
            catch (Exception ex) { statusLine.Text = "音频检测失败：" + ex.Message; }
            finally { refreshBtn.IsEnabled = true; }
        }

        testQuadBtn.Click += async (_, _) =>
        {
            if (App.Testing) return;
            testQuadBtn.IsEnabled = false;
            testFeedback.Visibility = Visibility.Visible;
            testFeedback.Text = "正在向 3/4 声道发送左 → 右触觉脉冲…";
            LiveOrb.FireSignalPulse(false);
            try { testFeedback.Text = await Task.Run(AudioGuard.PlayQuadHapticsTest); }
            catch (Exception ex) { testFeedback.Text = "测试失败：" + ex.Message; }
            finally { testQuadBtn.IsEnabled = true; }
        };
        testChimeBtn.Click += async (_, _) =>
        {
            if (App.Testing) return;
            testChimeBtn.IsEnabled = false;
            testFeedback.Visibility = Visibility.Visible;
            testFeedback.Text = "正在播放双音…";
            try { testFeedback.Text = await Task.Run(AudioGuard.PlaySpeakerChime); }
            catch (Exception ex) { testFeedback.Text = "试听失败：" + ex.Message; }
            finally { testChimeBtn.IsEnabled = true; }
        };
        openSoundBtn.Click += async (_, _) =>
        {
            try { AudioGuard.OpenSoundControlPanel(); }
            catch (Exception ex) { await app.ShowMessageAsync(XamlRoot, RequestedTheme, "无法打开声音控制面板", ex.Message); }
        };
        refreshBtn.Click += async (_, _) => await RefreshHealth();

        var actionRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { testQuadBtn, testChimeBtn, openSoundBtn }
        };
        audioCard.Children.Add(actionRow);
        audioCard.Children.Add(testFeedback);

        var volSlider = SliderRow(audioCard, "扬声器 / 触觉音量", -1, 100, p.Speaker, v => p.Speaker = v);
        var boostRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var boost100 = new Button { Content = "一键拉满 100%（保障触觉振幅）", Height = 28, Padding = new(10, 0, 10, 0), FontSize = 12 };
        var keepOrig = new Button { Content = "保持系统原音量", Height = 28, Padding = new(10, 0, 10, 0), FontSize = 12 };
        boost100.Click += (_, _) => { volSlider.Value = 100; };
        keepOrig.Click += (_, _) => { volSlider.Value = -1; };
        boostRow.Children.Add(boost100); boostRow.Children.Add(keepOrig);
        audioCard.Children.Add(boostRow);

        var micCard = SupportGroup("手柄麦克风护航", "\uE720");
        Toggle(micCard, "直连方案生效期间自动静音手柄麦克风", p.MuteMic, v => p.MuteMic = v, 280);
        Hint(micCard, "切出游戏或退出软件时自动恢复原静音状态。");

        _ = RefreshHealth();
    }

    // ==================== KEYBOARD MAPPING WITH DIRECT KEY CAPTURE ====================
    void KeyboardPage(Profile p)
    {
        Header(Page, "键盘映射");
        Hint(Page, "点击右侧键帽，可直接按物理键盘录入或从网格选择。");
        var grid = MappingTiles = new Grid { ColumnSpacing = 14, RowSpacing = 9 };
        Page.Children.Add(grid);
        for (int i = 0; i < Profile.Sources.Length; i++)
        {
            int source = i;
            string label = Profile.Sources[i];
            var button = new Button { Height = 38, Padding = new(0), MinWidth = 0, CornerRadius = new(8), HorizontalAlignment = HorizontalAlignment.Stretch };
            void Display()
            {
                int code = p.KeyboardKeys[source];
                button.Content = new TextBlock { Text = KeyboardOutput.Labels[code], FontSize = 13, Opacity = code == 0 ? .62 : 1 };
                Describe(button, label + " → " + KeyboardOutput.Labels[code]);
                button.BorderThickness = new Thickness(code != 0 ? 1.5 : 1);
                if (code != 0) button.BorderBrush = new SolidColorBrush(app.Accent);
                else button.ClearValue(Control.BorderBrushProperty);
            }
            Display();
            var container = new StackPanel { Spacing = 8, Padding = new(10), CornerRadius = new(8) };
            var choices = new Grid { RowSpacing = 4, ColumnSpacing = 4 };
            var flyout = new Flyout
            {
                Content = container,
                FlyoutPresenterStyle = new Style(typeof(FlyoutPresenter))
                {
                    Setters = { new Setter(Control.CornerRadiusProperty, new CornerRadius(8)), new Setter(Control.PaddingProperty, new Thickness(0)) }
                }
            };
            button.Flyout = flyout;
            flyout.Opening += (_, _) =>
            {
                container.RequestedTheme = ActualTheme;
                byte tone = ActualTheme == ElementTheme.Dark ? (byte)36 : (byte)246;
                container.Background = new SolidColorBrush(Color.FromArgb(255, tone, tone, tone));
                if (container.Children.Count == 0)
                {
                    var captureBtn = HotkeyBox.CreateKeyboardCaptureButton(vk =>
                    {
                        flyout.Hide();
                        if (syncing || p != Edited || p.KeyboardKeys[source] == vk) return;
                        p.KeyboardKeys[source] = vk; Display(); app.Change();
                    });
                    container.Children.Add(captureBtn);
                    const int cols = 8;
                    for (int col = 0; col < cols; col++) choices.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
                    foreach (var entry in KeyboardOutput.Labels)
                    {
                        int key = entry.Key, n = choices.Children.Count;
                        if (n % cols == 0) choices.RowDefinitions.Add(new() { Height = GridLength.Auto });
                        var tile = new Button { Content = entry.Value, Tag = key, Width = 46, Height = 31, Padding = new(0), FontSize = 12, CornerRadius = new(6) };
                        tile.Click += (_, _) =>
                        {
                            flyout.Hide();
                            if (syncing || p != Edited || p.KeyboardKeys[source] == key) return;
                            p.KeyboardKeys[source] = key; Display(); app.Change();
                        };
                        Grid.SetRow(tile, n / cols); Grid.SetColumn(tile, n % cols); choices.Children.Add(tile);
                    }
                    container.Children.Add(choices);
                }
                foreach (Button tile in choices.Children)
                {
                    bool selected = (int)tile.Tag == p.KeyboardKeys[source];
                    tile.BorderThickness = new(selected ? 2 : 1);
                    if (selected) tile.BorderBrush = new SolidColorBrush(app.Accent);
                    else tile.ClearValue(Control.BorderBrushProperty);
                }
            };
            MapRow(grid, source, label, button);
        }
        ArrangeTiles(grid, Page.ActualWidth > 0 ? Page.ActualWidth : 640, 135);
        grid.SizeChanged += (_, args) => ArrangeTiles(grid, args.NewSize.Width, 135);
        Hint(Page, p.Exe == "" ? "全局方案会向前台窗口发送按键。" : "切出应用时自动松键。");
    }

    // ==================== GAMEPAD MAPPING WITH GROUPS, DIFF, EDGE COLLAPSE & TOUCH EXCLUSION ====================
    void MappingPage(Profile p)
    {
        if (p.Xbox)
        {
            GuideMethod[] methods = [GuideMethod.Disabled, GuideMethod.Auto, GuideMethod.Native, GuideMethod.GameBar];
            Choice(Page, "PS / Guide 键", ["不呼出任何功能（默认）", "自动 · 优先原生 Xbox Guide", "原生 Xbox Guide", "兼容方式呼出 Game Bar"],
                Array.IndexOf(methods, p.Guide), v => p.Guide = methods[v]);
        }

        var targets = p.Mode is OutputMode.DSE or OutputMode.DS5 or OutputMode.DS4
            ? new[] { "不输出", "× 叉", "○ 圆圈", "□ 方块", "△ 三角", "↑", "↓", "←", "→", p.Mode == OutputMode.DS4 ? "Share" : "创建", p.Mode == OutputMode.DS4 ? "Options" : "选项", "L1", "R1", "L3", "R3", "L2", "R2", "PS" }
            : Profile.Targets;

        int altCount = p.Alternate.Count(v => v >= 0);
        int holdCount = p.Hold.Count(v => v >= 0);
        int normalModCount = Enumerable.Range(0, Profile.Sources.Length).Count(i => p.Keys[i] != DefaultProfileRef.Keys[i]);
        int activeModCount = mappingLayerIndex == 0 ? normalModCount : mappingLayerIndex == 1 ? altCount : holdCount;

        // Segmented Pill Layer Selector + Modified Filter
        var toolbar = new Grid { ColumnSpacing = 8 };
        toolbar.ColumnDefinitions.Add(new());
        toolbar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

        var pills = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        string[] layerNames =
        [
            normalModCount > 0 ? $"普通映射 ({normalModCount})" : "普通映射",
            altCount > 0 ? $"组合层 ({altCount})" : "组合层",
            holdCount > 0 ? $"长按 ({holdCount})" : "长按"
        ];
        for (int i = 0; i < 3; i++)
        {
            int layer = i;
            var pill = new Button
            {
                Content = layerNames[i],
                Height = 32,
                Padding = new Thickness(12, 0, 12, 0),
                CornerRadius = new CornerRadius(16),
                Style = (Style)Application.Current.Resources[layer == mappingLayerIndex ? "AccentButtonStyle" : "DefaultButtonStyle"]
            };
            pill.Click += (_, _) => { mappingLayerIndex = layer; BuildEditor(); };
            pills.Children.Add(pill);
        }

        var diffToggle = new ToggleButton
        {
            Content = activeModCount > 0 ? $"仅看已改 ({activeModCount})" : "仅看已改",
            IsChecked = onlyModifiedFilter,
            Height = 32,
            Padding = new Thickness(10, 0, 10, 0),
            CornerRadius = new CornerRadius(16)
        };
        diffToggle.Click += (_, _) => { onlyModifiedFilter = diffToggle.IsChecked == true; BuildEditor(); };

        toolbar.Children.Add(pills);
        Grid.SetColumn(diffToggle, 1);
        toolbar.Children.Add(diffToggle);
        Page.Children.Add(toolbar);

        if (mappingLayerIndex == 1)
        {
            Choice(Page, "修饰键", new[] { "关闭组合层" }.Concat(Profile.Sources).ToArray(), p.Shift, v => p.Shift = v);
            Hint(Page, "不想单独触发修饰键，可将它的普通映射设为「不输出」。");
        }
        else if (mappingLayerIndex == 2)
        {
            int[] msOptions = [200, 300, 400, 600, 800, 1000];
            Choice(Page, "长按阈值", ["200 ms", "300 ms", "400 ms", "600 ms", "800 ms", "1000 ms"],
                Math.Max(0, Array.IndexOf(msOptions, p.HoldMs)), v => p.HoldMs = msOptions[v]);
            Hint(Page, "配置长按后，短按改为松开时触发。");
        }
        else
        {
            // Mutually exclusive Touchpad Click Mode switch (eliminates manual disable-whole-pad warning!)
            var touchRow = new Grid { ColumnSpacing = 8 };
            touchRow.ColumnDefinitions.Add(new() { Width = new(130) });
            touchRow.ColumnDefinitions.Add(new());
            touchRow.Children.Add(new TextBlock { Text = "触控板按压", VerticalAlignment = VerticalAlignment.Center, FontSize = 13 });
            var touchModes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            bool split = p.IsTouchSplit;
            var wholeBtn = new Button
            {
                Content = "整板按压", Height = 30, Padding = new(12, 0, 12, 0), CornerRadius = new(8),
                Style = (Style)Application.Current.Resources[!split ? "AccentButtonStyle" : "DefaultButtonStyle"]
            };
            var splitBtn = new Button
            {
                Content = "左右分区", Height = 30, Padding = new(12, 0, 12, 0), CornerRadius = new(8),
                Style = (Style)Application.Current.Resources[split ? "AccentButtonStyle" : "DefaultButtonStyle"]
            };
            wholeBtn.Click += (_, _) => { if (p.IsTouchSplit) { p.SetTouchSplit(false); app.Change(); BuildEditor(); } };
            splitBtn.Click += (_, _) => { if (!p.IsTouchSplit) { p.SetTouchSplit(true); app.Change(); BuildEditor(); } };
            touchModes.Children.Add(wholeBtn); touchModes.Children.Add(splitBtn);
            Grid.SetColumn(touchModes, 1); touchRow.Children.Add(touchModes);
            Page.Children.Add(touchRow);
        }

        bool IsModified(int idx) => mappingLayerIndex switch
        {
            0 => p.Keys[idx] != DefaultProfileRef.Keys[idx],
            1 => p.Alternate[idx] >= 0,
            _ => p.Hold[idx] >= 0
        };

        void AddKeyGroup(Panel host, string? title, int[] indices, bool setPrimaryTiles = false)
        {
            var filtered = onlyModifiedFilter ? indices.Where(IsModified).ToArray() : indices;
            if (filtered.Length == 0) return;
            if (!string.IsNullOrEmpty(title))
                host.Children.Add(new TextBlock { Text = title, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Opacity = .75, Margin = new(0, 4, 0, 0) });
            var grid = new Grid { ColumnSpacing = 14, RowSpacing = 8 };
            if (setPrimaryTiles) MappingTiles = grid;
            host.Children.Add(grid);
            foreach (int i in filtered)
            {
                int key = i;
                bool mod = IsModified(i);
                if (mappingLayerIndex == 0)
                {
                    var list = i == 17 && p.Virtual && !p.Xbox
                        ? targets.Select((t, n) => n == 9 ? "触板按下" : t).ToArray()
                        : targets;
                    Choice(grid, Profile.Sources[i], list, p.Keys[i], v => p.Keys[key] = v, 84, sourceIndex: i, modified: mod);
                }
                else
                {
                    var map = mappingLayerIndex == 1 ? p.Alternate : p.Hold;
                    var list = new[] { mappingLayerIndex == 1 ? "沿用普通" : "无长按" }.Concat(targets).ToArray();
                    Choice(grid, Profile.Sources[i], list, map[i] + 1, v => map[key] = v - 1, 84, sourceIndex: i, modified: mod);
                }
            }
            ArrangeTiles(grid, Page.ActualWidth > 0 ? Page.ActualWidth : 640);
            grid.SizeChanged += (_, args) => ArrangeTiles(grid, args.NewSize.Width);
        }

        // Structured Ergonomic Groups
        AddKeyGroup(Page, "面键与方向键", [0, 1, 2, 3, 4, 5, 6, 7], setPrimaryTiles: true);
        AddKeyGroup(Page, "肩键、扳机与摇杆", [10, 11, 14, 15, 12, 13]);
        int[] sysKeys = mappingLayerIndex == 0
            ? (p.IsTouchSplit ? [8, 9, 16, 18, 23, 24] : [8, 9, 16, 18, 17])
            : [8, 9, 16, 18, 17, 23, 24];
        AddKeyGroup(Page, "系统与触控板", sysKeys);

        // Hardware-Adaptive DualSense Edge Extension Keys (auto-collapsed for regular DualSense!)
        int[] edgeKeys = [19, 20, 21, 22];
        bool edgeConnected = ProtocolTheme.IsEdge(app.engine?.Current.Model);
        bool hasEdgeConfig = edgeKeys.Any(IsModified);
        var edgeHost = new StackPanel { Spacing = 8 };
        AddKeyGroup(edgeHost, null, edgeKeys);
        if (edgeHost.Children.Count > 0)
        {
            var edgeExpander = new Expander
            {
                Header = edgeConnected ? "DualSense Edge 扩展键（已识别 Edge）" : "DualSense Edge 扩展键（Fn 与背键）",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                IsExpanded = edgeConnected || hasEdgeConfig,
                Content = edgeHost
            };
            Page.Children.Add(edgeExpander);
        }

        if (onlyModifiedFilter && sourceBadges.Count == 0)
            Hint(Page, "当前层级没有修改过任何按键。");
        else
            Hint(Page, "按下实体手柄任意按键，上方对应源键图标将实时高亮；已改按键带高亮边框。");
    }

    // ==================== GROUP SETTINGS CARDS ====================
    void GroupSettings()
    {
        var items = Page.Children.ToArray();
        Page.Children.Clear();
        StackPanel? group = null;
        foreach (var item in items)
        {
            if (item is TextBlock { Tag: "section" } heading)
            {
                Page.Children.Add(heading);
                group = null;
                continue;
            }
            if (group == null)
            {
                group = new StackPanel { Spacing = 8 };
                Page.Children.Add(new Border
                {
                    Style = (Style)Resources["Card"],
                    Background = GlassBackdrop.CardFill(ActualTheme == ElementTheme.Dark, app.Look.Glass),
                    BorderBrush = GlassBackdrop.SpecularBorder(ActualTheme == ElementTheme.Dark),
                    Child = group
                });
            }
            group.Children.Add(item);
        }
    }

    internal void BuildEditor()
    {
        if (!editor) return;
        FlushPendingTriggerCommit();
        if (!window.AppWindow.IsVisible)
        {
            EditorPending = true;
            return;
        }
        EditorPending = false;
        HideLight();
        var p = Edited;
        motor = null; componentRows = null; diag = null; readings = null; managedState = null;
        CheckUpdate = null; InstallUpdate = null; updateText = null; AutoUpdate = null; UpdateChannel = null; DebugExport = null;
        LoginToggle = null; SilentToggle = null; AdminToggle = null; HudToggle = null; swatch = null;
        Array.Clear(BindingButtons);
        MappingTiles = null; AxisView = null;
        sourceBadges.Clear();
        AdaptiveSwitch = GlobalOverride = null; TriggerScope = null; EffectMode = new PageComboBox[2];
        Page.Children.Clear();
        Heading();

        ProfileActions.Visibility = preferences ? Visibility.Collapsed : Visibility.Visible;

        // Settings Pages (3 Unified Clean Tabs)
        if (preferences)
        {
            if (Tab == 7) { GeneralPage(); GroupSettings(); }
            else if (Tab == 4) { DiagnosticsPage(p); GroupSettings(); app.RefreshInfo(); }
            else if (Tab == 6) { SupportPage(); }
            Scroll.ChangeView(null, 0, null, true);
            Rise(Page);
            return;
        }

        // Mode-Adaptive Profile Pages:
        // Direct Mode collapses cleanly into the DualSense 4-Channel Audio & Haptics Guard!
        if (p.Mode == OutputMode.Direct)
        {
            DirectGuardPage(p);
            Scroll.ChangeView(null, 0, null, true);
            Rise(Page);
            return;
        }

        // Keyboard Mode
        if (p.Mode == OutputMode.Keyboard)
        {
            if (Tab == 0) KeyboardPage(p);
            else if (Tab == 1)
            {
                Header(Page, "扳机触发阈值");
                SliderRow(Page, "扳机死区", 0, 90, p.Trigger, v => p.Trigger = v);
                AddPreview(p);
                Hint(Page, "预览仅显示扳机状态，不会发送键盘按键。");
            }
            else
            {
                var micCard = SupportGroup("键盘模式音频护航", "\uE720");
                Toggle(micCard, "方案生效期间静音手柄麦克风", p.MuteMic, v => p.MuteMic = v, 240);
                Hint(micCard, "键盘模式下不创建虚拟手柄，震动、体感与触控鼠标不生效。");
            }
            Scroll.ChangeView(null, 0, null, true);
            Rise(Page);
            return;
        }

        // Virtual Controller Modes (Xbox / DS4 / DS5 / DSE) — 3 Focused Tabs
        if (Tab == 0)
        {
            MappingPage(p);
        }
        else if (Tab == 1)
        {
            SliderRow(Page, "左摇杆死区", 0, 50, p.Left, v => p.Left = v);
            SliderRow(Page, "右摇杆死区", 0, 50, p.Right, v => p.Right = v);
            SliderRow(Page, "扳机死区", 0, 90, p.Trigger, v => p.Trigger = v);
            var curveSlider = SliderRow(Page, "响应曲线", 50, 250, p.Curve, v => p.Curve = v);

            // Quick Curve Feel Preset Pills
            var presets = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new(138, -2, 0, 2) };
            foreach (var (name, val) in new[] { ("敏捷响应 75%", 75), ("线性 100%", 100), ("精准微瞄 150%", 150) })
            {
                var pill = new Button { Content = name, Height = 26, Padding = new(10, 0, 10, 0), CornerRadius = new(13), FontSize = 11.5 };
                pill.Click += (_, _) => { curveSlider.Value = val; };
                presets.Children.Add(pill);
            }
            Page.Children.Add(presets);

            AddPreview(p);
            Toggle(Page, "反转右摇杆 Y 轴", p.Flip, v => { p.Flip = v; AxisView?.Refresh(); });
            Toggle(Page, "交换左右摇杆", p.Swap, v => { p.Swap = v; AxisView?.Refresh(); });
        }
        else if (Tab == 2)
        {
            // Card 1: Rumble + In-place Test + USB Audio
            var feedbackCard = SupportGroup("震动与手柄音频", "\uE7F5");
            SliderRow(feedbackCard, "震动强度", 0, 100, p.Rumble, v => p.Rumble = v);
            AddInlineTestBar(feedbackCard);
            SliderRow(feedbackCard, "扬声器音量", -1, 100, p.Speaker, v => p.Speaker = v);
            Toggle(feedbackCard, "方案生效期间静音手柄麦克风", p.MuteMic, v => p.MuteMic = v, 240);

            // Card 2: Touchpad Mouse (lightweight quick toggle)
            var touchCard = SupportGroup("触控板鼠标", "\uE962");
            var inertiaSlider = new StackPanel { Spacing = 6, Visibility = p.TouchMouse ? Visibility.Visible : Visibility.Collapsed };
            Toggle(touchCard, "单指滑动控制 Windows 鼠标", p.TouchMouse, v =>
            {
                p.TouchMouse = v;
                inertiaSlider.Visibility = v ? Visibility.Visible : Visibility.Collapsed;
            }, 240);
            SliderRow(inertiaSlider, "滑动惯性", 0, 100, p.TouchInertia, v => p.TouchInertia = v);
            Hint(inertiaSlider, "抬手后继续滑动，再触碰即停。设为 0% 可关闭。");
            touchCard.Children.Add(inertiaSlider);

            // Card 3: Collapsible Advanced Feel & Extras (Gyro + Instant Adaptive Triggers + Lightbar)
            var activeTags = new List<string>();
            if (p.Gyro > 0) activeTags.Add("陀螺仪开");
            if (app.Triggers.Enabled || p.TriggerEffects?.Enabled == true || p.Resistance > 0) activeTags.Add("自适应扳机开");
            if (p.Light > 0) activeTags.Add("自定义灯条");
            string summary = activeTags.Count > 0 ? "（" + string.Join(" · ", activeTags) + "）" : "（陀螺仪 · 自适应扳机 · 灯条）";

            var advStack = new StackPanel { Spacing = 10 };
            Header(advStack, "陀螺仪");
            Choice(advStack, "输出方式", ["关闭", "按住 L2 → 右摇杆", "始终 → 右摇杆", "按住 L2 → 鼠标", "始终 → 鼠标"], p.Gyro, v => p.Gyro = v);
            SliderRow(advStack, "灵敏度", 1, 400, p.Gain, v => p.Gain = v);
            SliderRow(advStack, "平滑", 0, 95, p.Smooth, v => p.Smooth = v);
            Toggle(advStack, "反转陀螺仪 Y 轴", p.InvertGyro, v => p.InvertGyro = v);
            ButtonRow(advStack, "静置校准  ·  1.5 秒", async () =>
            {
                if (app.engine?.Current.Raw is { Full: true })
                {
                    app.engine.Calibrate = true;
                    app.NotifyHud("开始静置校准", "请将手柄平放保持静止 1.5 秒");
                }
                else
                {
                    await app.ShowMessageAsync(XamlRoot, RequestedTheme, "无法校准", "请连接支持完整报告的 DualSense 手柄。");
                }
            });

            AdaptiveControls(advStack, p);

            Header(advStack, "灯条");
            Choice(advStack, "灯条颜色", ["不接管", "蓝色", "青绿", "紫色", "橙色", "熄灭"], p.Light, v => p.Light = v);

            var advExpander = new Expander
            {
                Header = "高级手感与扩展 " + summary,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                IsExpanded = activeTags.Count > 0,
                Content = advStack
            };
            Page.Children.Add(advExpander);
        }

        Scroll.ChangeView(null, 0, null, true);
        Rise(Page);
    }

    string FormatManagedState(Status s, string? currentLabel = null)
    {
        if (!app.Manage) return "当前状态：已关闭（虚拟手柄生效时不会自动隐藏实体手柄）";
        string cur = currentLabel ?? (app.Paused ? "已暂停" : s.Released ? "原生直连" : s.Raw == null ? "未连接" :
            s.Mode == OutputMode.Direct ? "转换未就绪" : s.Note);
        return s.Released ? "已释放 · " + cur
            : s.Mode == OutputMode.Keyboard ? "键盘模式 · 不隐藏实体手柄"
            : s.Managed ? "已接管 · " + s.Mode
            : s.Raw == null ? s.Note
            : s.Warning == "" ? "等待接管"
            : "未接管 · " + s.Warning;
    }

    void AddOverclockSection()
    {
        Header(Page, "DualSense USB 1000Hz 超频（免关内存完整性）");
        var statusText = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Text = "正在检测 DualSense USB 与内存完整性状态…" };
        var detailText = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.76 };
        var feedbackText = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.86, Visibility = Visibility.Collapsed };

        var primaryBtn = new Button { Content = "开启 USB 1000Hz 超频", Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var uninstallBtn = new Button { Content = "卸载超频驱动" };
        var refreshBtn = new Button { Content = "刷新检测" };
        var actionRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { primaryBtn, uninstallBtn, refreshBtn } };

        Page.Children.Add(statusText);
        Page.Children.Add(detailText);
        Page.Children.Add(actionRow);
        Page.Children.Add(feedbackText);
        Hint(Page, "采用微软签名且符合 Windows 11 内存完整性（HVCI）的 HIDUSBF NoPatch 驱动（SweetLow / Battle Beaver）。仅重写标准 DualSense 的 USB 中断端点（bInterval=4 精确 1000Hz，不动等时 4ch 音频与鼠键），若系统拦截将自动回滚至原生 250Hz。提示：极少数游戏反作弊可能审查第三方 USB 过滤驱动，可随时一键还原或卸载。");

        OverclockHealth? latest = null;
        async Task RefreshOc()
        {
            if (App.Testing)
            {
                statusText.Text = "检测到标准 DualSense USB（默认 250 Hz · HVCI 内存完整性已开启 · 免关闭支持）";
                detailText.Text = "驱动版本：HIDUSBF NoPatch（HVCI 兼容） · 仅需管理员权限，无需关闭核心隔离";
                uninstallBtn.Visibility = Visibility.Collapsed;
                return;
            }
            primaryBtn.IsEnabled = uninstallBtn.IsEnabled = refreshBtn.IsEnabled = false;
            try
            {
                latest = await Task.Run(Overclock.Inspect);
                statusText.Text = latest.Summary;
                string hvciLabel = latest.MemoryIntegrityOn ? "已开启（免关闭兼容）" : "未开启";
                string drvLabel = !latest.ServiceInstalled && !latest.DriverFileExists
                    ? "未安装（开启时自动部署内置 NoPatch 驱动）"
                    : latest.DriverIsNoPatch ? "已就绪 · NoPatch（HVCI 兼容）" : "检测到旧版或 Patch 驱动（开启时自动升级为 NoPatch）";
                detailText.Text = $"内存完整性：{hvciLabel}   ·   驱动：{drvLabel}";

                bool canToggle = latest.DualSenseUsbFound || latest.FilterEnabled;
                if (!VirtualSense.Elevated)
                {
                    primaryBtn.Content = latest.FilterEnabled ? "以管理员重启并恢复 250Hz" : "以管理员重启并开启 1000Hz";
                    primaryBtn.IsEnabled = canToggle;
                }
                else
                {
                    primaryBtn.Content = latest.FilterEnabled ? "恢复默认 250Hz" : "开启 USB 1000Hz 超频";
                    primaryBtn.IsEnabled = canToggle;
                }
                uninstallBtn.Visibility = latest.ServiceInstalled || latest.DriverFileExists ? Visibility.Visible : Visibility.Collapsed;
                uninstallBtn.IsEnabled = VirtualSense.Elevated && (latest.ServiceInstalled || latest.DriverFileExists);
            }
            catch (Exception ex) { statusText.Text = "超频状态检测失败：" + ex.Message; }
            finally { refreshBtn.IsEnabled = true; }
        }

        primaryBtn.Click += async (_, _) => await Guard(async () =>
        {
            if (App.Testing) return;
            if (!VirtualSense.Elevated)
            {
                if (!await Confirm("需要管理员权限", "配置 DualSense USB 1000Hz 过滤驱动需要管理员权限，是否以管理员重启本程序？")) return;
                app.RequestAdmin(settings: true);
                return;
            }
            bool turningOn = latest?.FilterEnabled != true;
            if (turningOn)
            {
                if (!await Confirm("开启 DualSense USB 1000Hz 超频",
                    "将为标准 DualSense 的 USB HID 接口绑定微软签名 HIDUSBF NoPatch 过滤驱动（不关闭内存完整性），并短暂重启手柄 USB 接口约 1 秒。继续？"))
                    return;
            }
            primaryBtn.IsEnabled = uninstallBtn.IsEnabled = false;
            feedbackText.Visibility = Visibility.Visible;
            feedbackText.Text = turningOn ? "正在校验 HVCI 驱动并重启手柄 USB 接口…" : "正在清除 DualSense 滤镜并恢复默认 250Hz…";
            try
            {
                string msg = await Task.Run(() => turningOn
                    ? Overclock.Enable1000Hz(() => app.engine?.SuspendForRestart(1200))
                    : Overclock.RestoreDefault(() => app.engine?.SuspendForRestart(1200)));
                feedbackText.Text = msg;
                app.NotifyHud(turningOn ? "DualSense 1000Hz 已开启" : "已恢复默认 250Hz", msg);
                RefreshComponents(false);
            }
            catch (Exception ex) { feedbackText.Text = "操作未完成：" + ex.Message; }
            finally { await RefreshOc(); }
        });

        uninstallBtn.Click += async (_, _) => await Guard(async () =>
        {
            if (App.Testing) return;
            if (!await Confirm("卸载超频驱动", "将先移除所有 DualSense USB 口上的超频滤镜并恢复原生 250Hz；若本机无其他外设使用 hidusbf，还会同时卸载驱动服务。继续？"))
                return;
            primaryBtn.IsEnabled = uninstallBtn.IsEnabled = false;
            feedbackText.Visibility = Visibility.Visible;
            feedbackText.Text = "正在安全清除滤镜并卸载驱动…";
            try
            {
                string msg = await Task.Run(() => Overclock.UninstallDriver(() => app.engine?.SuspendForRestart(1200)));
                feedbackText.Text = msg;
                app.NotifyHud("超频驱动已清理", msg);
                RefreshComponents(false);
            }
            catch (Exception ex) { feedbackText.Text = "卸载未完成：" + ex.Message; }
            finally { await RefreshOc(); }
        });

        refreshBtn.Click += async (_, _) => await RefreshOc();
        _ = RefreshOc();
    }

    void DiagnosticsPage(Profile p)
    {
        var cur = app.engine?.Current ?? new Status();
        diag = new() { TextWrapping = TextWrapping.Wrap, Text = $"{app.Audio}\n实体手柄    {cur.Note}\n当前方案    {cur.Name}\n{cur.Warning}".Trim() };
        readings = new() { TextWrapping = TextWrapping.Wrap, Text = cur.Released ? "已停止采集" : "等待输入" };
        ComponentPanel();
        Header(Page, "全局接管（HidHide 防双输入）");
        managedState = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Text = FormatManagedState(cur) };
        Page.Children.Add(managedState);
        Hint(Page, "虚拟手柄连接后隐藏实体手柄。连接失败时尝试 XInput。直连、键盘、暂停或退出时自动恢复。");
        ButtonRow(Page, app.Manage ? "关闭全局接管" : "开启全局接管", ToggleHidHideAsync);
        ButtonRow(Page, "获取 HidHide 官方安装程序 ↗", () =>
        {
            if (!App.Testing) Process.Start(new ProcessStartInfo("https://github.com/nefarius/HidHide/releases/latest") { UseShellExecute = true });
        });

        AddOverclockSection();

        Header(Page, "虚拟 DS5 手柄（DSE 兼容旧游戏）");
        Hint(Page, "部分旧游戏仅识别标准 DualSense（PID 0CE6），DualSense Edge 玩家可安装 HIDMaestro 将手柄虚拟为标准 DS5。安装需管理员权限并添加受信任证书。");
        ButtonRow(Page, "安装 HIDMaestro 驱动…", async () =>
        {
            if (App.Testing) return;
            if (!await Confirm("安装虚拟手柄驱动", "继续将请求管理员权限，安装 HIDMaestro 驱动和本机受信任签名证书？")) return;
            using var setup = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--install-sony") { UseShellExecute = true, Verb = "runas" });
        });
        if (!app.Manage)
        {
            Header(Page, "输入与兼容性");
            Toggle(Page, "虚拟输出时尝试独占实体手柄", p.Exclusive, v => { p.Exclusive = v; app.RefreshInfo(); }, 240);
            Hint(Page, "独占可减少重复输入。已被占用时自动退回共享读取，暂停或退出会释放独占。");
        }
        Header(Page, "设备状态");
        Page.Children.Add(diag);
        Header(Page, "原始数值监控");
        Page.Children.Add(readings);
        ButtonRow(Page, "打开配置与日志目录", () =>
        {
            Directory.CreateDirectory(Settings.Folder);
            Process.Start(new ProcessStartInfo(Settings.Folder) { UseShellExecute = true });
        });
        ButtonRow(Page, "打开 HidHide 配置或官方说明", () =>
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Nefarius Software Solutions\HidHide\x64\HidHideClient.exe");
            Process.Start(new ProcessStartInfo(File.Exists(path) ? path : "https://docs.nefarius.at/projects/HidHide/Simple-Setup-Guide/") { UseShellExecute = true });
        });
    }
}
