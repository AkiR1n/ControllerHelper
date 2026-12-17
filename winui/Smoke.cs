using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using System.Runtime.InteropServices.WindowsRuntime;

namespace ControllerHelper;

public partial class App
{
    sealed class UpdateFixture(bool timeout = false) : System.Net.Http.HttpMessageHandler
    {
        internal int Calls;
        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request, System.Threading.CancellationToken token)
        {
            Calls++;
            if (timeout) throw new TaskCanceledException();
            return Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.Redirect)
            {
                Headers = { Location = new Uri("https://release-assets.githubusercontent.com/redirect") }
            });
        }
    }

    static readonly Status Demo = new("DualSense Edge", "直连", new Frame(128, 128, 128, 128, 0, 0, 0, 0, 0, 100, false, true, false), Rate: 1000);

    static async Task Capture(UIElement view, string name)
    {
        await Task.Delay(280);
        var bitmap = new RenderTargetBitmap();
        await bitmap.RenderAsync(view);
        var data = await bitmap.GetPixelsAsync();
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, data.ToArray());
        await encoder.FlushAsync();
        stream.Seek(0);
        using var reader = new DataReader(stream.GetInputStreamAt(0));
        await reader.LoadAsync((uint)stream.Size);
        var bytes = new byte[(int)stream.Size];
        reader.ReadBytes(bytes);
        File.WriteAllBytes(FileInApp(name + ".png"), bytes);
    }

    async Task Smoke()
    {
        using var log = new StreamWriter(FileInApp("smoke-results.txt")) { AutoFlush = true };
        void Check(bool ok, string label)
        {
            if (!ok) throw new Exception(label);
            log.WriteLine("PASS " + label);
        }
        void Click(Button button)
        {
            var peer = new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(button);
            ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer).Invoke();
        }

        // ---- Recent Foreground & Lazy Editor ----
        Observe(@"D:\Games\Aurora\Game.exe");
        Observe("");
        Observe(@"C:\Windows\explorer.exe");
        Check(Recent.EndsWith("Game.exe") && !RecentIsForeground, "recent app survives tray focus");
        Check(full.EditorPending && full.MappingTiles == null, "defer hidden editor");

        // ---- Scheme A: QuickFlyout + Tray ----
        ShowQuick(); Tick();
        await Task.Delay(350);
        Check(quickView.IsLoaded && quickWindow.AppWindow.IsVisible && !logging, "quick flyout without input recording");
        Check(shell?.HasTray == true, "tray icon");
        TrayAction(0); Check(!quickWindow.AppWindow.IsVisible, "tray hide");
        TrayAction(0); Check(quickWindow.AppWindow.IsVisible, "tray restore");

        // ---- Context-Aware Protocol Modes (No DSE output; DS5 hides DS5 -> 4 modes; DSE shows 5 modes) ----
        var ds5Modes = ProtocolTheme.ModesFor("DualSense", OutputMode.XInput);
        var dseModes = ProtocolTheme.ModesFor("DualSense Edge", OutputMode.XInput);
        Check(ds5Modes.Length == 4 && !ds5Modes.Contains(OutputMode.DS5) && !ds5Modes.Contains(OutputMode.DSE), "DS5 hides DS5 and DSE modes (4 modes)");
        Check(dseModes.Length == 5 && dseModes.Contains(OutputMode.DS5) && !dseModes.Contains(OutputMode.DSE), "DSE offers DS5 downgrade without DSE output (5 modes)");

        // ---- Scheme B: Polar Radial Wheel Overlay + HUD ----
        // First test 4-mode cardinal compass for standard DS5
        radial!.Open("DualSense", OutputMode.XInput, "艾尔登法环", false, false, false, true, 80);
        await Task.Delay(200);
        Check(radial.IsOpen, "radial overlay open (DS5 4-mode)");
        radial.FeedGamepad(Demo.Raw!.Value);
        radial.FeedGamepad(Demo.Raw!.Value with { LX = 128, LY = 10 }); // Up -> Xbox (-90°)
        Check(radial.PreviewMode == OutputMode.XInput, "radial DS5 stick up selects XInput");
        radial.FeedGamepad(Demo.Raw!.Value with { LX = 245, LY = 128 }); // Right -> DS4 (0°)
        Check(radial.PreviewMode == OutputMode.DS4, "radial DS5 stick right selects DS4");
        radial.FeedGamepad(Demo.Raw!.Value with { LX = 128, LY = 245 }); // Down -> Direct (90°)
        Check(radial.PreviewMode == OutputMode.Direct, "radial DS5 stick down selects Direct");
        radial.FeedGamepad(Demo.Raw!.Value with { LX = 10, LY = 128 }); // Left -> Keyboard (180°)
        Check(radial.PreviewMode == OutputMode.Keyboard, "radial DS5 stick left selects Keyboard");
        radial.Close();
        Check(!radial.IsOpen, "radial overlay close (DS5)");

        // Next test 5-mode regular pentagon for DualSense Edge
        ToggleRadialOverlay(fromGamepad: false);
        await Task.Delay(200);
        Check(radial.IsOpen, "radial overlay open (DSE 5-mode)");
        radial.Open("DualSense Edge", OutputMode.XInput, "艾尔登法环", false, false, false, true, 80);
        radial.FeedGamepad(Demo.Raw!.Value);
        radial.FeedGamepad(Demo.Raw!.Value with { LX = 128, LY = 10 }); // Up -> Xbox (-90°)
        Check(radial.PreviewMode == OutputMode.XInput, "radial DSE stick up selects XInput");
        radial.FeedGamepad(Demo.Raw!.Value with { LX = 200, LY = 230 }); // Lower-right -> DS5 (54°)
        Check(radial.PreviewMode == OutputMode.DS5, "radial DSE stick lower-right selects DS5");
        radial.FeedGamepad(Demo.Raw!.Value with { LX = 50, LY = 230 }); // Lower-left -> Direct (126°)
        Check(radial.PreviewMode == OutputMode.Direct, "radial DSE stick lower-left selects Direct");
        ToggleRadialOverlay(fromGamepad: false);
        Check(!radial.IsOpen, "radial overlay close (DSE)");

        NotifyHud("测试 HUD 胶囊", "DualSense Edge · Xbox 360");
        Check(hud is { IsVisible: true }, "overlay hud shown");
        hud?.Hide();
        Check(hud is { IsVisible: false }, "overlay hud hidden");

        // ---- Full Workbench ----
        ShowFull(); Tick();
        await Task.Delay(300);
        Check(full.IsLoaded && !quickWindow.AppWindow.IsVisible && logging, "full workbench with input recording");
        Check(!full.EditorPending && full.Page.Children.Count > 0, "materialize visible direct editor");
        Mode(OutputMode.XInput);
        await Task.Delay(120);
        Check(full.MappingTiles != null, "materialize mapping tiles in XInput mode");

        // ---- General Options, 5-Slot Shortcuts & Press-to-Record Dialog ----
        Check(!StartAtLogin && !General.Silent && !StartInTray("--login", false, false) &&
            StartInTray("--login", true, false) && StartInTray("", true, false) &&
            StartInTray("--tray", false, true) && !StartInTray("--restart-admin", true, false), "independent login and tray flags");
        Check(LoginCommand(@"C:\Apps Folder\ControllerHelper.exe") == "\"C:\\Apps Folder\\ControllerHelper.exe\" --login", "quoted login command");
        Check(Bound(0) && !Bound(1) && General.Bindings[0].ToString() == "Ctrl + Alt + F12", "default global shortcuts");
        Check(ChangeShortcut(1, new(3, 123)) != "" && !Bound(1) && Bound(0), "reject duplicate shortcuts");
        Check(ChangeShortcut(1, new(4, 65)) != "" && ChangeShortcut(1, new(1, 115)) != "" && !Bound(1), "reject unsafe shortcuts");
        Check(ChangeShortcut(4, new(6, 82)) == "" && Bound(4), "custom radial shortcut slot 4");
        var roundTrip = GeneralOptions.Parse(System.Text.Json.JsonSerializer.Serialize(General with { Silent = true, HudEnabled = false, RadialTrigger = RadialTrigger.TouchOptions }));
        Check(roundTrip.Silent && !roundTrip.HudEnabled && roundTrip.RadialTrigger == RadialTrigger.TouchOptions && roundTrip.Bindings[4].ToString() == "Ctrl + Shift + R", "persist general options and 5 shortcuts");
        // Verify legacy 4-slot JSON upgrades seamlessly to 5 slots
        var legacy4 = GeneralOptions.Parse("{\"Silent\":false,\"Bindings\":[{\"Modifiers\":3,\"Key\":123},{\"Modifiers\":0,\"Key\":0},{\"Modifiers\":0,\"Key\":0},{\"Modifiers\":0,\"Key\":0}]}");
        Check(legacy4.Bindings.Length == 5 && legacy4.Bindings[0].Key == 123, "legacy 4-slot general.json migration");
        Check(ChangeShortcut(4, default) == "" && !Bound(4), "unbind shortcut");

        // ---- Settings Navigation (3 Unified Tabs: 7, 4, 6) ----
        full.Navigate(2); Click(full.Preferences); await Task.Delay(220);
        Check(full.Tab == 7 && full.BindingButtons.All(b => b.ActualHeight >= 32), "gear opens general settings");
        Check(full.DeviceScroll.Visibility == Visibility.Collapsed && full.BackToProfile.Visibility == Visibility.Visible, "settings expand full width");
        var backKey = full.BackToProfile.KeyboardAccelerators.Single();
        Check(backKey.IsEnabled && backKey.Key == Windows.System.VirtualKey.Left && backKey.Modifiers == Windows.System.VirtualKeyModifiers.Menu, "Alt+Left back accelerator");
        Click(full.BackToProfile); await Task.Delay(150);
        Check(!backKey.IsEnabled && full.Tab == 2 && full.DeviceScroll.Visibility == Visibility.Visible, "back restores profile tab");

        Click(full.Preferences); await Task.Delay(150);
        full.LoginToggle!.IsOn = true; Check(StartAtLogin && !General.Silent, "login toggle independent");
        full.SilentToggle!.IsOn = true; full.LoginToggle.IsOn = false;
        Check(!StartAtLogin && General.Silent, "silent toggle independent");
        full.SilentToggle.IsOn = false;
        var pickerDialog = full.ShortcutDialog(0);
        var opened = pickerDialog.ShowAsync(); await Capture(pickerDialog, "shortcut");
        Check(pickerDialog.IsPrimaryButtonEnabled && pickerDialog.IsSecondaryButtonEnabled, "hotkey recorder dialog");
        pickerDialog.Hide(); await opened;
        Click(full.Preferences); await Task.Delay(150);

        // ---- Permissions & ProtocolTheme ----
        Check(ParsePermission("ask-admin") == true && ParsePermission("standard") == false && ParsePermission("unexpected") == null, "startup preference validation");
        Check(!AutoRequest(null, false, false) && AutoRequest(true, false, false) && !AutoRequest(true, true, false) && !AutoRequest(true, false, true), "admin startup guard");
        Check(ResumeFlags(false, true, true) == " --permissions --paused" && ResumeFlags(true, false, false) == " --tray", "preserve pause and destination");
        Check(ProtocolTheme.TrayIconName(Demo with { Released = true }, false) == "DSE-Direct", "DSE direct tray icon state");
        Check(ProtocolTheme.TrayIconName(new Status(Note: "直连") { Released = true }, false) == "Direct", "DS5/default direct tray icon state");
        Check(ProtocolTheme.TrayIconName(Demo, true) == "Paused", "paused tray icon state");

        // ---- Theme Loop: Dark & Light Visual Captures + Mode-Adaptive UI ----
        foreach (bool isDark in new[] { false, true })
        {
            SetTheme(isDark, false); Tick();
            Mode(OutputMode.XInput); Save();
            var demoInput = Demo with
            {
                Mode = OutputMode.XInput,
                Xbox = true,
                Managed = true,
                Note = "XInput · 已连接",
                Raw = Demo.Raw!.Value with { LX = 39, LY = 60, RX = 222, RY = 158, LT = 87, RT = 198, Battery = 78, Bits = (1 << 1) | (1 << 7) | (1 << 10) | (1 << 14) | (1 << 15) | (1 << 21) }
            };

            ShowQuick();
            quickView.Render(demoInput, "");
            await Capture(quickView, "quick-flyout" + (isDark ? "-dark" : ""));

            // Scheme B: Radial Wheel Overlay capture (dark & light)
            radial!.Open(demoInput.Model, OutputMode.XInput, "艾尔登法环", false, false, false, true, 80);
            await Capture(radial.VisualRoot, "radial-wheel" + (isDark ? "-dark" : ""));
            radial.Close();

            // Surface 2: Non-intrusive HUD Toast capture
            hud!.Show("艾尔登法环 · Xbox 360", "DualSense Edge · HidHide 已接管", demoInput, false, durationMs: 4000);
            await Capture(hud.VisualRoot, "overlay-hud" + (isDark ? "-dark" : ""));
            hud.Hide();

            ShowFull();
            full.Navigate(0);
            full.Render(demoInput, "");
            await Capture(full, "workbench-map" + (isDark ? "-dark" : ""));

            // Axes tab
            full.Navigate(1);
            full.Render(demoInput, "");
            Check(full.AxisView is { Live: true }, "live axis preview");
            await Capture(full, "workbench-axes" + (isDark ? "-dark" : ""));

            // Feedback & Extensions tab
            full.Navigate(2);
            full.Render(demoInput, "");
            await Capture(full, "workbench-feedback" + (isDark ? "-dark" : ""));

            // Direct mode -> Mode-Adaptive 4ch Guard page
            Mode(OutputMode.Direct); Save();
            full.Render(new Status("DualSense Edge", "直连") { Released = true, ProbedConnected = true }, "");
            Check(full.Tabs.Visibility == Visibility.Collapsed && full.Page.Children.Count > 0, "direct mode collapses to 4ch guard page");
            await Capture(full, "workbench-direct" + (isDark ? "-dark" : ""));
            ShowQuick();
            quickView.Render(new Status("DualSense Edge", "直连") { Released = true, ProbedConnected = true }, "");
            await Capture(quickView, "quick-direct" + (isDark ? "-dark" : ""));

            if (isDark)
            {
                // Standard DS5 connected -> 4-mode UI (Xbox / DS4 / Direct / Keyboard; DS5 hidden!)
                Mode(OutputMode.XInput); Save();
                var ds5Input = demoInput with { Model = "DualSense", Rate = 250 };
                quickView.Render(ds5Input, "");
                await Capture(quickView, "quick-flyout-ds5-dark");

                radial!.Open("DualSense", OutputMode.XInput, "艾尔登法环", false, false, false, true, 80);
                await Capture(radial.VisualRoot, "radial-ds5-dark");
                radial.Close();

                Mode(OutputMode.DS4); Save();
                quickView.Render(demoInput with { Mode = OutputMode.DS4, Xbox = false, Note = "DS4 · 已连接" }, "");
                await Capture(quickView, "quick-ds4-dark");

                Mode(OutputMode.XInput); Save();
                quickView.Render(new Status("", "等待 DualSense 接入"), "");
                await Capture(quickView, "quick-waiting-dark");
            }

            // Settings tabs
            ShowFull();
            full.Navigate(7); await Capture(full, "settings-general" + (isDark ? "-dark" : ""));
            full.Navigate(4); await Capture(full, "settings-drivers" + (isDark ? "-dark" : ""));
            full.Navigate(6); await Capture(full, "settings-about" + (isDark ? "-dark" : ""));
            full.Navigate(0);
        }

        // ---- KeyVisual, Preview Override, Profile Binding & Naming ----
        Check(Profile.Targets.Count(key => new KeyVisual(key).SystemGlyph != null) == 16, "Windows controller glyphs");
        Check(Profile.Sources.Concat(Profile.Targets).All(key => new KeyVisual(key).Icon().Children.Count > 0), "every controller key has content");
        Check(SpeakerCheck.Chime().Length > 0 && AudioGuard.BuildQuadHapticPcm().Length > 0, "speaker and 4ch haptic PCM generators");

        const string path = @"D:\Games\Aurora\Game.exe";
        Reload(Config.Bind(path));
        Check(Edited.Exe == path && Edited.Xbox, "bind new game defaults to Xbox");
        RenameProfile("极光远征");
        Check(Edited.Title == "极光远征" && full.ProfileTitle.Text == "极光远征", "rename bound game");
        TogglePreviewProfile();
        Check(PreviewingProfile && active == Edited, "preview override activates edited profile");
        TogglePreviewProfile();
        Check(!PreviewingProfile, "stop preview override");

        // ---- Rumble sync between QuickFlyout and Full Workbench ----
        full.Navigate(2);
        await Task.Delay(80);
        quickView.RumbleSlider.Value = 57;
        Check(full.motor?.Value == 57 && Edited.Rumble == 57, "quick flyout to workbench rumble sync");
        full.motor!.Value = 25;
        Check(quickView.RumbleSlider.Value == 25, "workbench to quick flyout rumble sync");

        // ---- GamePicker with Icons & Launcher Tag ----
        var picker = new GamePicker(Config, path) { XamlRoot = full.XamlRoot, RequestedTheme = ElementTheme.Dark };
        picker.Populate([
            new(path, "极光远征", true, true),
            new(@"C:\Program Files (x86)\Steam\steam.exe", "Steam", true, false),
            new(@"E:\Games\Rally.exe", "山地拉力", true, false)
        ]);
        var shown = picker.ShowAsync(); await Task.Delay(250);
        Check(picker.Rows.Items.Count == 3, "game picker renders icons and launcher tag");
        picker.Hide(); await shown;

        // ---- Update Release Parser & Debug Bundle ----
        byte[] bytes = [12, 2, 34, 71, 90];
        string digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        string assetName = "ControllerHelper-0.0.10-Setup.exe";
        string Remote(string hash, string repository) => System.Text.Json.JsonSerializer.Serialize(new
        {
            tag_name = "v0.0.10", draft = false, prerelease = false,
            assets = new[] { new { name = assetName, size = bytes.Length, digest = "sha256:" + hash, browser_download_url = repository + "/releases/download/v0.0.10/" + assetName } }
        });
        var rel = Release.Parse(Remote(digest, Dashboard.Repository), new BuildId(new Version(0, 0, 9)))!;
        Check(rel.Version == new BuildId(new Version(0, 0, 10)), "update release parser");
        var fixture = Directory.CreateDirectory(FileInApp("support-" + Guid.NewGuid().ToString("N"))).FullName;
        var reportSnap = full.Snapshot(true, false);
        string bundle = await Task.Run(() => reportSnap.Export(fixture, fixture, false));
        Check(File.Exists(bundle), "debug report export");

        log.WriteLine("PASS smoke complete");
    }
}
