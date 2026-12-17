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
        await Task.Delay(260);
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

        // ---- Recent Foreground & Lazy Companion Editor ----
        Observe(@"D:\Games\Aurora\Game.exe");
        Observe("");
        Observe(@"C:\Windows\explorer.exe");
        Check(Recent.EndsWith("Game.exe") && !RecentIsForeground, "recent app survives tray focus");
        Check(companion.Route == CompanionRoute.None && companion.MappingTiles == null, "defer hidden companion editor");

        // ---- Tray-First Primary Popover (Zero Logging When Primary Alone Is Open) ----
        ShowQuick(); Tick();
        await Task.Delay(320);
        Check(quickView.IsLoaded && Coordinator.IsPrimaryVisible && !Coordinator.IsCompanionVisible && !logging, "tray primary opens without input recording");
        Check(shell?.HasTray == true, "tray icon");
        TrayAction(0); Check(!Coordinator.IsPrimaryVisible, "tray hide");
        TrayAction(0); Check(Coordinator.IsPrimaryVisible, "tray restore");

        // ---- Context-Aware Protocol Modes & Vertical Rail ----
        var ds5Modes = ProtocolTheme.ModesFor("DualSense", OutputMode.XInput);
        var dseModes = ProtocolTheme.ModesFor("DualSense Edge", OutputMode.XInput);
        Check(ds5Modes.Length == 4 && !ds5Modes.Contains(OutputMode.DS5) && !ds5Modes.Contains(OutputMode.DSE), "DS5 hides DS5 and DSE modes (4 modes)");
        Check(dseModes.Length == 5 && dseModes.Contains(OutputMode.DS5) && !dseModes.Contains(OutputMode.DSE), "DSE offers DS5 downgrade without DSE output (5 modes)");

        // ---- Scheme B: Polar Radial Wheel Overlay (60ms Neutral Gate + 4/5-Mode Compass + HUD) ----
        radial!.Open("DualSense", OutputMode.XInput, "艾尔登法环", false, false, false, true, 80, fromGamepad: true, epoch: 10);
        await Task.Delay(180);
        Check(radial.IsOpen && !radial.StickArmed, "radial overlay open (DS5 4-mode, waiting neutral)");
        // Tilted walking stick before 60ms neutral must NOT select or close
        radial.FeedGamepad(Demo.Raw!.Value with { LX = 245, LY = 128 }, 1000);
        Check(radial.IsOpen && !radial.StickArmed && radial.PreviewMode == OutputMode.XInput, "radial ignores tilted walking stick before neutral");
        // Hold neutral 60ms to arm stick
        radial.FeedGamepad(Demo.Raw!.Value, 1010);
        radial.FeedGamepad(Demo.Raw!.Value, 1075);
        Check(radial.StickArmed, "radial arms stick after 60ms neutral");
        radial.FeedGamepad(Demo.Raw!.Value with { LX = 128, LY = 10 }, 1085); // Up -> Xbox (-90°)
        Check(radial.PreviewMode == OutputMode.XInput, "radial DS5 stick up selects XInput");
        radial.FeedGamepad(Demo.Raw!.Value with { LX = 245, LY = 128 }, 1095); // Right -> DS4 (0°)
        Check(radial.PreviewMode == OutputMode.DS4, "radial DS5 stick right selects DS4");
        radial.FeedGamepad(Demo.Raw!.Value with { LX = 128, LY = 245 }, 1105); // Down -> Direct (90°)
        Check(radial.PreviewMode == OutputMode.Direct, "radial DS5 stick down selects Direct");
        radial.FeedGamepad(Demo.Raw!.Value with { LX = 10, LY = 128 }, 1115); // Left -> Keyboard (180°)
        Check(radial.PreviewMode == OutputMode.Keyboard, "radial DS5 stick left selects Keyboard");
        radial.Close();
        Check(!radial.IsOpen, "radial overlay close (DS5)");

        // Next test 5-mode regular pentagon for DualSense Edge
        ToggleRadialOverlay(fromGamepad: false);
        await Task.Delay(180);
        Check(radial.IsOpen, "radial overlay open (DSE 5-mode)");
        radial.Open("DualSense Edge", OutputMode.XInput, "艾尔登法环", false, false, false, true, 80, fromGamepad: true, epoch: 11);
        radial.FeedGamepad(Demo.Raw!.Value, 2000);
        radial.FeedGamepad(Demo.Raw!.Value, 2070);
        radial.FeedGamepad(Demo.Raw!.Value with { LX = 128, LY = 10 }, 2080); // Up -> Xbox (-90°)
        Check(radial.PreviewMode == OutputMode.XInput, "radial DSE stick up selects XInput");
        radial.FeedGamepad(Demo.Raw!.Value with { LX = 200, LY = 230 }, 2090); // Lower-right -> DS5 (54°)
        Check(radial.PreviewMode == OutputMode.DS5, "radial DSE stick lower-right selects DS5");
        radial.FeedGamepad(Demo.Raw!.Value with { LX = 50, LY = 230 }, 2100); // Lower-left -> Direct (126°)
        Check(radial.PreviewMode == OutputMode.Direct, "radial DSE stick lower-left selects Direct");
        ToggleRadialOverlay(fromGamepad: false);
        Check(!radial.IsOpen, "radial overlay close (DSE)");

        NotifyHud("测试 HUD 胶囊", "DualSense Edge · Xbox 360");
        Check(hud is { IsVisible: true }, "overlay hud shown");
        hud?.Hide();
        Check(hud is { IsVisible: false }, "overlay hud hidden");

        // ---- Companion Popout Routes: Mapping, Axes, Feel, Log (Logging Gate) ----
        Mode(OutputMode.XInput);
        OpenCompanion(CompanionRoute.Mapping, toggleIfSame: false);
        Tick();
        await Task.Delay(250);
        Check(Coordinator.IsPrimaryVisible && Coordinator.IsCompanionVisible && companion.MappingTiles != null && !logging, "mapping popout materializes tiles without input logging");

        OpenCompanion(CompanionRoute.Log, toggleIfSame: false);
        Tick();
        await Task.Delay(160);
        Check(companion.Route == CompanionRoute.Log && logging, "log popout activates input recording");
        Coordinator.CloseCompanion();
        Tick();
        Check(!Coordinator.IsCompanionVisible && !logging, "closing log popout stops input recording");

        // ---- General Options, 5-Slot Shortcuts & Press-to-Record Dialog ----
        Check(!StartAtLogin && !General.Silent && !StartInTray("--login", false, false) &&
            StartInTray("--login", true, false) && StartInTray("", true, false) &&
            StartInTray("--tray", false, true) && !StartInTray("--restart-admin", true, false), "independent login and tray flags");
        Check(LoginCommand(@"C:\Apps Folder\ControllerHelper.exe") == "\"C:\\Apps Folder\\ControllerHelper.exe\" --login", "quoted login command");
        Check(Bound(0) && !Bound(1) && General.Bindings[0].ToString() == "Ctrl + Alt + F12", "default global shortcuts");
        Check(ChangeShortcut(1, new(3, 123)) != "" && !Bound(1) && Bound(0), "reject duplicate shortcuts");
        Check(ChangeShortcut(1, new(4, 65)) != "" && ChangeShortcut(1, new(1, 115)) != "" && !Bound(1), "reject unsafe shortcuts");
        Check(ChangeShortcut(4, new(6, 82)) == "" && Bound(4), "custom radial shortcut slot 4");
        var roundTrip = GeneralOptions.Parse(System.Text.Json.JsonSerializer.Serialize(General with { Silent = true, HudEnabled = false, TrayScroll = false, RadialTrigger = RadialTrigger.TouchOptions }));
        Check(roundTrip.Silent && !roundTrip.HudEnabled && !roundTrip.TrayScroll && roundTrip.RadialTrigger == RadialTrigger.TouchOptions && roundTrip.Bindings[4].ToString() == "Ctrl + Shift + R", "persist general options, tray scroll, and 5 shortcuts");
        var legacy4 = GeneralOptions.Parse("{\"Silent\":false,\"Bindings\":[{\"Modifiers\":3,\"Key\":123},{\"Modifiers\":0,\"Key\":0},{\"Modifiers\":0,\"Key\":0},{\"Modifiers\":0,\"Key\":0}]}");
        Check(legacy4.Bindings.Length == 5 && legacy4.Bindings[0].Key == 123 && legacy4.TrayScroll, "legacy 4-slot general.json migration");
        var appParsed = Appearance.Parse("{\"Layout\":1,\"PointerLight\":true,\"Glass\":0}");
        Check(appParsed.Layout == PanelLayout.Orbs && !appParsed.PointerLight && appParsed.Glass == GlassLevel.Ultra, "appearance PanelLayout and legacy PointerLight retirement");
        Check(ChangeShortcut(4, default) == "" && !Bound(4), "unbind shortcut");

        // ---- Settings Popout Navigation (General / Drivers / About) ----
        Click(quickView.SettingsBtn); await Task.Delay(200);
        Check(companion.Route == CompanionRoute.SettingsGeneral && companion.BindingButtons.All(b => b.ActualHeight >= 32), "gear opens settings popout");
        var backKey = companion.BackBtn.KeyboardAccelerators.Single();
        Check(backKey.Key == Windows.System.VirtualKey.Left && backKey.Modifiers == Windows.System.VirtualKeyModifiers.Menu, "Alt+Left back accelerator on companion");
        companion.LoginToggle!.IsOn = true; Check(StartAtLogin && !General.Silent, "login toggle independent");
        companion.SilentToggle!.IsOn = true; companion.LoginToggle.IsOn = false;
        Check(!StartAtLogin && General.Silent, "silent toggle independent");
        companion.SilentToggle.IsOn = false;

        var pickerDialog = companion.ShortcutDialog(0);
        var opened = pickerDialog.ShowAsync(); await Capture(pickerDialog, "shortcut");
        Check(pickerDialog.IsPrimaryButtonEnabled && pickerDialog.IsSecondaryButtonEnabled, "hotkey recorder dialog");
        pickerDialog.Hide(); await opened;
        Click(companion.BackBtn); await Task.Delay(150);
        Check(!Coordinator.IsCompanionVisible, "back closes companion popout");

        // ---- Permissions & ProtocolTheme ----
        Check(ParsePermission("ask-admin") == true && ParsePermission("standard") == false && ParsePermission("unexpected") == null, "startup preference validation");
        Check(!AutoRequest(null, false, false) && AutoRequest(true, false, false) && !AutoRequest(true, true, false) && !AutoRequest(true, false, true), "admin startup guard");
        Check(ResumeFlags(false, true, true) == " --permissions --paused" && ResumeFlags(true, false, false) == " --tray", "preserve pause and destination");
        Check(ProtocolTheme.TrayIconName(Demo with { Released = true, ProbedConnected = true }, false) == "DSE-Direct", "DSE direct tray icon state");
        Check(ProtocolTheme.TrayIconName(new Status("DualSense", Note: "直连") { Released = true, ProbedConnected = true }, false) == "Direct", "DS5 connected direct tray icon state");
        Check(ProtocolTheme.TrayIconName(new Status("", Note: "直连") { Released = true, ProbedConnected = false }, false) == "Waiting", "unplugged direct shows Waiting tray icon");
        Check(ProtocolTheme.TrayIconName(Demo, true) == "Paused", "paused tray icon state");

        // ---- Bind a sample game so Profiles Popout renders real game entries cleanly ----
        const string sampleGamePath = @"D:\Games\Aurora\Game.exe";
        Reload(Config.Bind(sampleGamePath));
        Check(Edited.Exe == sampleGamePath && Edited.Xbox, "bind new game defaults to Xbox");
        RenameProfile("极光远征");
        Check(Edited.Title == "极光远征", "rename bound game");
        TogglePreviewProfile();
        Check(PreviewingProfile && active == Edited, "preview override activates edited profile");
        TogglePreviewProfile();
        Check(!PreviewingProfile, "stop preview override");
        Select(0);

        // ---- Theme Loop: Dark & Light Visual Captures for Tray-First Primary + All Companion Popouts ----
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

            // Primary Tray Popover (DSE 5-mode Virtual XInput — resting rail hidden!)
            ShowQuick();
            quickView.SetRailRevealForTesting(false);
            quickView.Render(demoInput, "");
            Check(quickView.RailCount == 5 && !quickView.IsRailVisible, "DSE primary vertical rail hidden at rest");
            await Capture(quickView, "tray-primary" + (isDark ? "-dark" : ""));

            if (isDark)
            {
                // Hover/Scroll reveals vertical rail + 2.5s countdown inner ring + candidate bar
                StepModeCandidate(OutputMode.DS4, +1, fromTray: false);
                quickView.Render(demoInput, "");
                Check(ModeCandidate.Active && quickView.IsRailVisible, "2.5s candidate reveals rail and countdown");
                await Capture(quickView, "tray-candidate-dark");
                CancelModeCandidate();
                Check(!ModeCandidate.Active && !quickView.IsRailVisible, "cancel restores clean resting orb");
            }

            // Companion: Per-Game Auto-Profiles Popout
            OpenCompanion(CompanionRoute.Profiles, toggleIfSame: false);
            companion.Render(demoInput, "");
            await Capture(companion, "companion-profiles" + (isDark ? "-dark" : ""));

            // Companion: Mapping Popout (clean + B-tier dirty footer check)
            OpenCompanion(CompanionRoute.Mapping, toggleIfSame: false);
            companion.Render(demoInput, "");
            await Capture(companion, "companion-mapping" + (isDark ? "-dark" : ""));
            if (isDark)
            {
                Draft.Working.Left = 18;
                companion.MarkDraftDirty();
                Check(Draft.IsDirty && companion.SaveDraftBtn.Visibility == Visibility.Visible, "B-tier draft shows explicit Save/Cancel footer");
                await Capture(companion, "companion-mapping-dirty-dark");
                DiscardDraft();
                Check(!Draft.IsDirty && Edited.Left == 8, "discard restores clean draft without touching committed profile");
            }

            // Companion: Axes & Live Curve Popout
            OpenCompanion(CompanionRoute.Axes, toggleIfSame: false);
            companion.Render(demoInput, "");
            Check(companion.AxisView is { Live: true }, "live axis preview in companion");
            if (isDark) await Capture(companion, "companion-axes-dark");

            // Companion: Advanced Feel Popout
            OpenCompanion(CompanionRoute.Feel, toggleIfSame: false);
            companion.Render(demoInput, "");
            if (isDark) await Capture(companion, "companion-feel-dark");

            // Companion: Settings Popouts (General / Drivers + 1000Hz / About)
            OpenCompanion(CompanionRoute.SettingsGeneral, toggleIfSame: false);
            Check(companion.TrayScrollToggle != null, "tray scroll toggle present in General settings");
            await Capture(companion, "companion-settings-general" + (isDark ? "-dark" : ""));
            OpenCompanion(CompanionRoute.SettingsDrivers, toggleIfSame: false);
            await Capture(companion, "companion-settings-drivers" + (isDark ? "-dark" : ""));
            if (isDark)
            {
                OpenCompanion(CompanionRoute.SettingsAbout, toggleIfSame: false);
                await Capture(companion, "companion-settings-about-dark");
            }
            Coordinator.CloseCompanion();

            // Direct mode on Primary Tray Popover (compact 3-row audio card, real Hz, outer battery ring, HidHide hidden)
            Mode(OutputMode.Direct); Save();
            quickView.Orb.TransitionOutputMode(OutputMode.Direct, +1);
            quickView.Render(new Status("DualSense Edge", "直连", Rate: 1000)
            {
                Released = true,
                ProbedConnected = true,
                PassiveFresh = true,
                PassiveFull = true,
                PassiveBattery = 78
            }, "");
            await Capture(quickView, "tray-direct" + (isDark ? "-dark" : ""));

            // Scheme B: Radial Wheel Overlay capture (dark & light)
            radial!.Open(demoInput.Model, OutputMode.XInput, "极光远征", false, false, false, true, 80, fromGamepad: false, epoch: 20);
            await Capture(radial.VisualRoot, "radial-wheel" + (isDark ? "-dark" : ""));
            radial.Close();

            // Non-intrusive HUD Toast capture
            hud!.Show("极光远征 · Xbox 360", "DualSense Edge · 已生效", demoInput, false, durationMs: 4000);
            await Capture(hud.VisualRoot, "overlay-hud" + (isDark ? "-dark" : ""));
            hud.Hide();

            if (isDark)
            {
                // Standard DS5 connected -> 4-mode rail (reveal for verification)
                Mode(OutputMode.XInput); Save();
                quickView.Orb.TransitionOutputMode(OutputMode.XInput, -1);
                var ds5Input = demoInput with { Model = "DualSense", Rate = 250 };
                quickView.SetRailRevealForTesting(true);
                quickView.Render(ds5Input, "");
                Check(quickView.RailCount == 4 && quickView.IsRailVisible, "DS5 primary vertical rail has 4 nodes on hover");
                await Capture(quickView, "tray-primary-ds5-dark");
                quickView.SetRailRevealForTesting(false);

                // Pure-Orb Minimal Layout: resting (zero text), Input Drawer, Output Drawer!
                Look.Layout = PanelLayout.Orbs;
                ApplyAppearance(false);
                quickView.Render(ds5Input, "");
                Check(quickView.CurrentLayout == PanelLayout.Orbs && quickView.OpenDrawer == OrbDrawerKind.None, "pure-orb resting layout");
                await Capture(quickView, "tray-pure-orbs-dark");

                quickView.SetPureDrawer(OrbDrawerKind.Input);
                quickView.Render(ds5Input, "");
                Check(quickView.OpenDrawer == OrbDrawerKind.Input, "pure-orb input drawer expands");
                await Capture(quickView, "tray-pure-input-dark");

                quickView.SetPureDrawer(OrbDrawerKind.Output);
                quickView.Render(ds5Input, "");
                Check(quickView.OpenDrawer == OrbDrawerKind.Output, "pure-orb output drawer expands");
                await Capture(quickView, "tray-pure-output-dark");

                Look.Layout = PanelLayout.Standard;
                ApplyAppearance(false);

                radial!.Open("DualSense", OutputMode.XInput, "极光远征", false, false, false, true, 80, fromGamepad: false, epoch: 21);
                await Capture(radial.VisualRoot, "radial-ds5-dark");
                radial.Close();

                // DS4 state
                Mode(OutputMode.DS4); Save();
                quickView.Orb.TransitionOutputMode(OutputMode.DS4, +1);
                quickView.Render(demoInput with { Mode = OutputMode.DS4, Xbox = false, Note = "DS4 · 已连接" }, "");
                await Capture(quickView, "tray-ds4-dark");

                // Keyboard state (Primary + Keyboard Mapping Popout)
                Mode(OutputMode.Keyboard); Save();
                quickView.Render(demoInput with { Mode = OutputMode.Keyboard, Xbox = false, Note = "键盘" }, "");
                await Capture(quickView, "tray-keyboard-dark");
                OpenCompanion(CompanionRoute.KeyboardMapping, toggleIfSame: false);
                await Capture(companion, "companion-keyboard-dark");
                Coordinator.CloseCompanion();

                // Waiting state
                Mode(OutputMode.XInput); Save();
                quickView.Render(new Status("", "等待 DualSense 接入"), "");
                await Capture(quickView, "tray-waiting-dark");
            }
        }

        // ---- Rumble sync between Primary Tray Popover and Companion Feel Popout ----
        Mode(OutputMode.XInput);
        OpenCompanion(CompanionRoute.Feel, toggleIfSame: false);
        await Task.Delay(80);
        quickView.RumbleSlider.Value = 57;
        Check(companion.motor?.Value == 57 && Edited.Rumble == 57, "primary to companion rumble sync");
        companion.motor!.Value = 25;
        Check(quickView.RumbleSlider.Value == 25, "companion to primary rumble sync");

        // ---- KeyVisual & Audio PCM ----
        Check(Profile.Targets.Count(key => new KeyVisual(key).SystemGlyph != null) == 16, "Windows controller glyphs");
        Check(Profile.Sources.Concat(Profile.Targets).All(key => new KeyVisual(key).Icon().Children.Count > 0), "every controller key has content");
        Check(SpeakerCheck.Chime().Length > 0 && AudioGuard.BuildQuadHapticPcm().Length > 0, "speaker and 4ch haptic PCM generators");

        // ---- GamePicker with Icons & Launcher Tag ----
        var picker = new GamePicker(Config, sampleGamePath) { XamlRoot = companion.XamlRoot, RequestedTheme = ElementTheme.Dark };
        picker.Populate([
            new(sampleGamePath, "极光远征", true, true),
            new(@"C:\Program Files (x86)\Steam\steam.exe", "Steam", true, false),
            new(@"E:\Games\Rally.exe", "山地拉力", true, false)
        ]);
        var shown = picker.ShowAsync(); await Task.Delay(220);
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
        var reportSnap = companion.Snapshot(true, false);
        string bundle = await Task.Run(() => reportSnap.Export(fixture, fixture, false));
        Check(File.Exists(bundle), "debug report export");

        log.WriteLine("PASS smoke complete");
    }
}
