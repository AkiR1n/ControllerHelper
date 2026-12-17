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
        int? pendingPick = null;
        flyout.Opening += (_, _) =>
        {
            pendingPick = null;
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
                        pendingPick = item;
                        flyout.Hide();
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
        // Defer profile mutation & editor rebuild until the Flyout finishes closing so WinUI never tears down the anchor mid-dismiss.
        flyout.Closed += (_, _) =>
        {
            if (pendingPick is not int chosen || syncing || chosen == index) return;
            pendingPick = null;
            update(chosen);
            MarkDraftDirty();
            BuildEditor();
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

    void Choice(Panel page, string label, string[] values, int index, Action<int> update, int width = 134, int sourceIndex = -1, bool modified = false, bool live = false)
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
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex >= 0 && !syncing)
            {
                update(box.SelectedIndex);
                if (live) app.ChangeLive(); else MarkDraftDirty();
            }
        };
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
    ToggleSwitch Toggle(Panel page, string label, bool value, Action<bool> update, int width = 220, bool live = false)
    {
        var box = new ToggleSwitch { OffContent = "", OnContent = "", MinWidth = 0, Width = 40, IsOn = value, HorizontalAlignment = HorizontalAlignment.Right };
        Describe(box, label);
        box.Toggled += (_, _) =>
        {
            if (!syncing)
            {
                update(box.IsOn);
                if (live) app.ChangeLive(); else MarkDraftDirty();
            }
        };
        SwitchRow(page, label, box);
        return box;
    }

    PageSlider SliderRow(Panel page, string label, int min, int max, int value, Action<int> update, bool live = false)
    {
        string Caption(int n) => n < 0 ? "跟随" : n + "%";
        var slider = new PageSlider { Minimum = min, Maximum = max, StepFrequency = 1, Value = value };
        var row = Row(page, label, 130, slider);
        var number = new TextBlock { Text = Caption(value), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        row.ColumnDefinitions.Add(new() { Width = new(54) }); Grid.SetColumn(number, 2); row.Children.Add(number);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(slider, label);
        if (label == "震动强度") motor = slider;
        slider.ValueChanged += (_, e) =>
        {
            int n = (int)e.NewValue; number.Text = Caption(n);
            if (!syncing)
            {
                update(n);
                AxisView?.Refresh();
                if (live) app.ChangeLive(); else MarkDraftDirty();
            }
        };
        return slider;
    }

    static void ArrangeTiles(Grid grid, double width, int min = 124)
    {
        int count = Math.Clamp((int)((width + 12) / min), 2, 4);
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
            app.quickView.Orb.FireSignalPulse(false);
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
                        if (syncing || p.KeyboardKeys[source] == vk) return;
                        p.KeyboardKeys[source] = vk; Display(); MarkDraftDirty();
                    });
                    container.Children.Add(captureBtn);
                    const int cols = 8;
                    for (int col = 0; col < cols; col++) choices.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
                    foreach (var entry in KeyboardOutput.Labels)
                    {
                        int key = entry.Key, n = choices.Children.Count;
                        if (n % cols == 0) choices.RowDefinitions.Add(new() { Height = GridLength.Auto });
                        var tile = new Button { Content = entry.Value, Tag = key, Width = 46, Height = 31, Padding = new(0), FontSize = 12, CornerRadius = new(4) };
                        tile.Click += (_, _) =>
                        {
                            flyout.Hide();
                            if (syncing || p.KeyboardKeys[source] == key) return;
                            p.KeyboardKeys[source] = key; Display(); MarkDraftDirty();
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
        ArrangeTiles(grid, Page.ActualWidth > 0 ? Page.ActualWidth : 396, 124);
        grid.SizeChanged += (_, args) => ArrangeTiles(grid, args.NewSize.Width, 124);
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
            wholeBtn.Click += (_, _) => { if (p.IsTouchSplit) { p.SetTouchSplit(false); MarkDraftDirty(); BuildEditor(); } };
            splitBtn.Click += (_, _) => { if (!p.IsTouchSplit) { p.SetTouchSplit(true); MarkDraftDirty(); BuildEditor(); } };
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
            ArrangeTiles(grid, Page.ActualWidth > 0 ? Page.ActualWidth : 396);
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
        if (Route == CompanionRoute.None || !window.AppWindow.IsVisible)
        {
            EditorPending = true;
            return;
        }
        EditorPending = false;
        var p = Edited;
        if (!app.Draft.Matches(p)) app.Draft.Bind(p);
        var draft = app.Draft.Working;
        motor = null; componentRows = null; diag = null; readings = null; managedState = null;
        CheckUpdate = null; InstallUpdate = null; updateText = null; AutoUpdate = null; UpdateChannel = null; DebugExport = null;
        LoginToggle = null; SilentToggle = null; AdminToggle = null; HudToggle = null; swatch = null;
        Array.Clear(BindingButtons);
        MappingTiles = null; AxisView = null;
        sourceBadges.Clear();
        AdaptiveSwitch = GlobalOverride = null; TriggerScope = null; EffectMode = new PageComboBox[2];
        Page.Children.Clear();
        Heading();

        if (Route == CompanionRoute.Log)
        {
            MountEmbeddedLog();
            return;
        }

        if (Route == CompanionRoute.Profiles)
        {
            ProfilesPage();
            Scroll.ChangeView(null, 0, null, true);
            Rise(Page);
            return;
        }

        if (Route == CompanionRoute.SettingsGeneral)
        {
            GeneralPage(); GroupSettings();
            Scroll.ChangeView(null, 0, null, true);
            Rise(Page);
            return;
        }
        if (Route == CompanionRoute.SettingsDrivers)
        {
            DiagnosticsPage(p); GroupSettings(); app.RefreshInfo();
            Scroll.ChangeView(null, 0, null, true);
            Rise(Page);
            return;
        }
        if (Route == CompanionRoute.SettingsAbout)
        {
            SupportPage();
            Scroll.ChangeView(null, 0, null, true);
            Rise(Page);
            return;
        }

        if (p.Mode == OutputMode.Direct)
        {
            DirectGuardPage(p);
            Scroll.ChangeView(null, 0, null, true);
            Rise(Page);
            return;
        }

        if (p.Mode == OutputMode.Keyboard || Route == CompanionRoute.KeyboardMapping)
        {
            if (Route == CompanionRoute.Axes)
            {
                Header(Page, "扳机触发阈值");
                SliderRow(Page, "扳机死区", 0, 90, draft.Trigger, v => draft.Trigger = v);
                AddPreview(draft);
                Hint(Page, "预览仅显示扳机状态，点右下角「保存」生效。");
            }
            else
            {
                KeyboardPage(draft);
            }
            RefreshDraftFooter();
            Scroll.ChangeView(null, 0, null, true);
            Rise(Page);
            return;
        }

        if (Route == CompanionRoute.Mapping)
        {
            MappingPage(draft);
        }
        else if (Route == CompanionRoute.Axes)
        {
            SliderRow(Page, "左摇杆死区", 0, 50, draft.Left, v => draft.Left = v);
            SliderRow(Page, "右摇杆死区", 0, 50, draft.Right, v => draft.Right = v);
            SliderRow(Page, "扳机死区", 0, 90, draft.Trigger, v => draft.Trigger = v);
            var curveSlider = SliderRow(Page, "响应曲线", 50, 250, draft.Curve, v => draft.Curve = v);

            var presets = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new(0, -2, 0, 2) };
            foreach (var (name, val) in new[] { ("敏捷 75%", 75), ("线性 100%", 100), ("微瞄 150%", 150) })
            {
                var pill = new Button { Content = name, Height = 28, Padding = new(10, 0, 10, 0), CornerRadius = new(4), FontSize = 12 };
                pill.Click += (_, _) => { curveSlider.Value = val; };
                presets.Children.Add(pill);
            }
            Page.Children.Add(presets);

            AddPreview(draft);
            Toggle(Page, "反转右摇杆 Y 轴", draft.Flip, v => { draft.Flip = v; AxisView?.Refresh(); });
            Toggle(Page, "交换左右摇杆", draft.Swap, v => { draft.Swap = v; AxisView?.Refresh(); });
        }
        else if (Route == CompanionRoute.Feel)
        {
            var feedbackCard = SupportGroup("即时反馈与声音", "\uE7F5");
            SliderRow(feedbackCard, "震动强度", 0, 100, p.Rumble, v => p.Rumble = v, live: true);
            AddInlineTestBar(feedbackCard);
            SliderRow(feedbackCard, "手柄音量", -1, 100, p.Speaker, v => p.Speaker = v, live: true);
            Toggle(feedbackCard, "方案生效时自动静音手柄麦克风", p.MuteMic, v => p.MuteMic = v, 220, live: true);
            Choice(feedbackCard, "灯条颜色", ["不接管", "蓝色", "青绿", "紫色", "橙色", "熄灭"], p.Light, v => p.Light = v, 96, live: true);
            Hint(feedbackCard, "震动、音量与灯条即时生效；下方触控板、陀螺仪与扳机点右下角「保存」生效。");

            var touchCard = SupportGroup("触控板鼠标与惯性", "\uE962");
            var inertiaSlider = new StackPanel { Spacing = 6, Visibility = draft.TouchMouse ? Visibility.Visible : Visibility.Collapsed };
            Toggle(touchCard, "单指滑动控制 Windows 鼠标", draft.TouchMouse, v =>
            {
                draft.TouchMouse = v;
                inertiaSlider.Visibility = v ? Visibility.Visible : Visibility.Collapsed;
            }, 220);
            SliderRow(inertiaSlider, "滑动惯性", 0, 100, draft.TouchInertia, v => draft.TouchInertia = v);
            Hint(inertiaSlider, "抬手后继续滑动，再触碰即停。设为 0% 可关闭。");
            touchCard.Children.Add(inertiaSlider);

            var gyroCard = SupportGroup("陀螺仪", "\uE809");
            Choice(gyroCard, "输出方式", ["关闭", "按住 L2 → 右摇杆", "始终 → 右摇杆", "按住 L2 → 鼠标", "始终 → 鼠标"], draft.Gyro, v => draft.Gyro = v, 96);
            SliderRow(gyroCard, "灵敏度", 1, 400, draft.Gain, v => draft.Gain = v);
            SliderRow(gyroCard, "平滑", 0, 95, draft.Smooth, v => draft.Smooth = v);
            Toggle(gyroCard, "反转陀螺仪 Y 轴", draft.InvertGyro, v => draft.InvertGyro = v);
            ButtonRow(gyroCard, "静置校准  ·  1.5 秒", async () =>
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

            var triggerCard = SupportGroup("自适应扳机", "\uE7FC");
            AdaptiveControls(triggerCard, draft);
        }

        RefreshDraftFooter();
        Scroll.ChangeView(null, 0, null, true);
        Rise(Page);
    }

    string FormatManagedState(Status s, string? currentLabel = null)
    {
        if (!app.Manage) return "当前状态：已关闭（虚拟手柄生效时不会自动隐藏实体手柄）";
        string cur = currentLabel ?? (app.Paused ? "已暂停" : !s.Connected ? "未连接" : s.Released ? "原生直连" :
            s.Mode == OutputMode.Direct ? "转换未就绪" : s.Note);
        return !s.Connected ? "等待连接"
            : s.Released ? "已释放 · " + cur
            : s.Mode == OutputMode.Keyboard ? "键盘模式 · 不隐藏实体手柄"
            : s.Managed ? "已隐藏实体手柄 · " + s.Mode
            : s.Raw == null ? s.Note
            : s.Warning == "" ? "正在隐藏…"
            : "未隐藏 · " + s.Warning;
    }

    void AddOverclockSection()
    {
        Header(Page, "USB 1000Hz 超频");
        var statusText = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Text = "正在检测…" };
        var detailText = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.72 };
        var feedbackText = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.86, Visibility = Visibility.Collapsed };

        var primaryBtn = new Button { Content = "开启 1000Hz", Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var uninstallBtn = new Button { Content = "卸载驱动" };
        var refreshBtn = new Button { Content = "刷新" };
        var actionRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { primaryBtn, uninstallBtn, refreshBtn } };

        Page.Children.Add(statusText);
        Page.Children.Add(detailText);
        Page.Children.Add(actionRow);
        Page.Children.Add(feedbackText);
        Hint(Page, "使用微软签名 HIDUSBF NoPatch（免关内存完整性），仅作用于标准 DualSense USB，异常自动回滚。");

        OverclockHealth? latest = null;
        async Task RefreshOc()
        {
            if (App.Testing)
            {
                statusText.Text = "标准 DualSense · 当前 250 Hz";
                detailText.Text = "内存完整性已开启 · 支持免关闭 1000Hz";
                uninstallBtn.Visibility = Visibility.Collapsed;
                return;
            }
            primaryBtn.IsEnabled = uninstallBtn.IsEnabled = refreshBtn.IsEnabled = false;
            try
            {
                latest = await Task.Run(Overclock.Inspect);
                statusText.Text = latest.DualSenseEdgeFound && !latest.DualSenseUsbFound
                    ? "DualSense Edge 原生 1000 Hz（无需超频）"
                    : !latest.DualSenseUsbFound
                        ? "未检测到 USB 连接的标准 DualSense"
                        : latest.FilterEnabled ? "已开启 USB 1000 Hz" : "标准 DualSense · 默认 250 Hz";
                string hvciLabel = latest.MemoryIntegrityOn ? "HVCI 已开（兼容）" : "HVCI 未开";
                string drvLabel = !latest.ServiceInstalled && !latest.DriverFileExists
                    ? "驱动待部署"
                    : latest.DriverIsNoPatch ? "NoPatch 已就绪" : "需升级 NoPatch";
                detailText.Text = $"{hvciLabel}  ·  {drvLabel}";

                bool canToggle = latest.DualSenseUsbFound || latest.FilterEnabled;
                if (!VirtualSense.Elevated)
                {
                    primaryBtn.Content = latest.FilterEnabled ? "管理员恢复 250Hz" : "管理员开启 1000Hz";
                    primaryBtn.IsEnabled = canToggle;
                }
                else
                {
                    primaryBtn.Content = latest.FilterEnabled ? "恢复 250Hz" : "开启 1000Hz";
                    primaryBtn.IsEnabled = canToggle;
                }
                uninstallBtn.Visibility = latest.ServiceInstalled || latest.DriverFileExists ? Visibility.Visible : Visibility.Collapsed;
                uninstallBtn.IsEnabled = VirtualSense.Elevated && (latest.ServiceInstalled || latest.DriverFileExists);
            }
            catch (Exception ex) { statusText.Text = "检测失败：" + ex.Message; }
            finally { refreshBtn.IsEnabled = true; }
        }

        primaryBtn.Click += async (_, _) => await Guard(async () =>
        {
            if (App.Testing) return;
            if (!VirtualSense.Elevated)
            {
                if (!await Confirm("需要管理员权限", "配置 1000Hz 超频需要管理员权限，是否重启本程序？")) return;
                app.RequestAdmin(settings: true);
                return;
            }
            bool turningOn = latest?.FilterEnabled != true;
            if (turningOn)
            {
                if (!await Confirm("开启 USB 1000Hz", "将部署微软签名 HIDUSBF NoPatch 并重启手柄 USB 约 1 秒。继续？"))
                    return;
            }
            primaryBtn.IsEnabled = uninstallBtn.IsEnabled = false;
            feedbackText.Visibility = Visibility.Visible;
            feedbackText.Text = turningOn ? "正在开启 1000Hz…" : "正在恢复 250Hz…";
            try
            {
                string msg = await Task.Run(() => turningOn
                    ? Overclock.Enable1000Hz(() => app.engine?.SuspendForRestart(1200))
                    : Overclock.RestoreDefault(() => app.engine?.SuspendForRestart(1200)));
                feedbackText.Text = msg;
                app.NotifyHud(turningOn ? "USB 1000Hz 已开启" : "已恢复默认 250Hz", msg);
                RefreshComponents(false);
            }
            catch (Exception ex) { feedbackText.Text = "操作未完成：" + ex.Message; }
            finally { await RefreshOc(); }
        });

        uninstallBtn.Click += async (_, _) => await Guard(async () =>
        {
            if (App.Testing) return;
            if (!await Confirm("卸载超频驱动", "将恢复 250Hz；若无其他外设使用 hidusbf，同时卸载驱动服务。继续？"))
                return;
            primaryBtn.IsEnabled = uninstallBtn.IsEnabled = false;
            feedbackText.Visibility = Visibility.Visible;
            feedbackText.Text = "正在卸载…";
            try
            {
                string msg = await Task.Run(() => Overclock.UninstallDriver(() => app.engine?.SuspendForRestart(1200)));
                feedbackText.Text = msg;
                app.NotifyHud("超频驱动已卸载", msg);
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
        diag = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.84, Text = $"{app.Audio}\n实体手柄    {cur.Note}\n当前方案    {cur.Name}\n{cur.Warning}".Trim() };
        readings = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.84, Text = cur.Released ? "已停止采集" : "等待输入" };

        ComponentPanel();

        AddOverclockSection();

        Header(Page, "全局接管（HidHide）");
        managedState = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Text = FormatManagedState(cur) };
        Page.Children.Add(managedState);
        Hint(Page, "虚拟输出时隐藏实体手柄，避免游戏双输入。直连与退出自动恢复。");
        var hidBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var toggleHid = new Button { Content = app.Manage ? "关闭接管" : "开启接管", Style = (Style)Application.Current.Resources[app.Manage ? "DefaultButtonStyle" : "AccentButtonStyle"] };
        toggleHid.Click += async (_, _) => await ToggleHidHideAsync();
        var openHid = new Button { Content = "配置 / 下载 ↗" };
        openHid.Click += (_, _) =>
        {
            if (App.Testing) return;
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Nefarius Software Solutions\HidHide\x64\HidHideClient.exe");
            Process.Start(new ProcessStartInfo(File.Exists(path) ? path : "https://github.com/nefarius/HidHide/releases/latest") { UseShellExecute = true });
        };
        hidBtns.Children.Add(toggleHid);
        hidBtns.Children.Add(openHid);
        Page.Children.Add(hidBtns);

        Header(Page, "虚拟 DS5（Edge 兼容）");
        Hint(Page, "DualSense Edge 需虚拟为标准 DS5 兼容旧游戏时安装 HIDMaestro。");
        ButtonRow(Page, "安装 HIDMaestro 驱动…", async () =>
        {
            if (App.Testing) return;
            if (!await Confirm("安装驱动", "将请求管理员权限安装 HIDMaestro 虚拟手柄驱动？")) return;
            using var setup = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--install-sony") { UseShellExecute = true, Verb = "runas" });
        });

        var advPanel = new StackPanel { Spacing = 8 };
        if (!app.Manage)
            Toggle(advPanel, "虚拟输出时尝试独占实体手柄", p.Exclusive, v => { p.Exclusive = v; app.RefreshInfo(); }, 220);
        advPanel.Children.Add(diag);
        advPanel.Children.Add(readings);
        ButtonRow(advPanel, "打开配置与日志目录", () =>
        {
            Directory.CreateDirectory(Settings.Folder);
            Process.Start(new ProcessStartInfo(Settings.Folder) { UseShellExecute = true });
        });
        Page.Children.Add(new Expander
        {
            Header = "诊断信息与日志目录",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = advPanel
        });
    }
}
