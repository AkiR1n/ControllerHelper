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
    sealed class UpdateFixture(bool timeout=false) : System.Net.Http.HttpMessageHandler
    {
        internal int Calls;
        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request,System.Threading.CancellationToken token){
            Calls++;
            if(timeout)throw new TaskCanceledException();
            return Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.Redirect){
                Headers={Location=new Uri("https://release-assets.githubusercontent.com/redirect")}
            });
        }
    }
    static readonly Status Demo=new("DualSense Edge","直连",new Frame(128,128,128,128,0,0,0,0,0,100,false,true,false),Rate:1000);
    static async Task Capture(UIElement view,string name){
        await Task.Delay(310);
        var bitmap=new RenderTargetBitmap();
        await bitmap.RenderAsync(view);
        var data=await bitmap.GetPixelsAsync();
        using var stream=new InMemoryRandomAccessStream();
        var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied,(uint)bitmap.PixelWidth,(uint)bitmap.PixelHeight,96,96,data.ToArray());
        await encoder.FlushAsync();
        stream.Seek(0);
        using var reader=new DataReader(stream.GetInputStreamAt(0));
        await reader.LoadAsync((uint)stream.Size);
        var bytes=new byte[(int)stream.Size];reader.ReadBytes(bytes);
        File.WriteAllBytes(FileInApp(name+".png"),bytes);
    }
    async Task Smoke(){
        using var log=new StreamWriter(FileInApp("smoke-results.txt")){AutoFlush=true};
        void Check(bool ok,string label){
            if(!ok)throw new Exception(label);
            log.WriteLine("PASS "+label);
        }
        Observe(@"D:\Games\Aurora\Game.exe");
        Observe("");
        Observe(@"C:\Windows\explorer.exe");
        Check(Recent.EndsWith("Game.exe") && !RecentIsForeground,"recent app survives tray focus");
        using(var proc=System.Diagnostics.Process.GetCurrentProcess())
            log.WriteLine($"START private={proc.PrivateMemorySize64} workingSet={proc.WorkingSet64}");
        Check(full.EditorPending && full.MappingTiles==null,"defer hidden editor");
        ShowQuick();Tick();
        await Task.Delay(400);
        Check(compact.IsLoaded && quickWindow.AppWindow.IsVisible && !logging,"quick panel without input recording");
        Check(shell?.HasTray==true,"tray icon");
        TrayAction(0);Check(!quickWindow.AppWindow.IsVisible,"tray hide");
        TrayAction(0);Check(quickWindow.AppWindow.IsVisible,"tray restore");
        ShowFull();Tick();
        await Task.Delay(300);
        Check(full.IsLoaded && !quickWindow.AppWindow.IsVisible && logging,"full panel with input recording");
        Check(!full.EditorPending && full.MappingTiles!=null,"materialize visible editor");
        Check(!StartAtLogin && !General.Silent && !StartInTray("--login",false,false) &&
            StartInTray("--login",true,false) && StartInTray("",true,false) &&
            StartInTray("--tray",false,true) && !StartInTray("--restart-admin",true,false),"independent login and tray flags");
        Check(LoginCommand(@"C:\Apps Folder\ControllerHelper.exe")=="\"C:\\Apps Folder\\ControllerHelper.exe\" --login","quoted login command");
        Check(Bound(0) && !Bound(1) && General.Bindings[0].ToString()=="Ctrl + Alt + F12","default global shortcuts");
        Check(ChangeShortcut(1,new(3,123))!="" && !Bound(1) && Bound(0),"reject duplicate shortcuts");
        Check(ChangeShortcut(1,new(4,65))!="" && ChangeShortcut(1,new(1,115))!="" && !Bound(1),"reject unsafe shortcuts");
        Check(ChangeShortcut(1,new(6,80))=="" && Bound(1),"custom shortcut");
        var roundTrip=GeneralOptions.Parse(System.Text.Json.JsonSerializer.Serialize(General with{Silent=true}));
        Check(roundTrip.Silent && roundTrip.Bindings[1].ToString()=="Ctrl + Shift + P","persist silent and shortcuts");
        try{shell!.Assign(1,new(3,78),()=>throw new IOException());throw new Exception("missing save error");}
        catch(IOException){Check(Bound(1) && General.Bindings[1]==new Shortcut(6,80),"retain previous binding on save failure");}
        Check(ChangeShortcut(1,default)=="" && !Bound(1),"unbind shortcut");
        full.Navigate(2);Click(full.Preferences);await Task.Delay(220);
        Check(full.Tab==7 && full.BindingButtons.All(b=>b.ActualHeight>=32),"gear opens general");
        Check(full.DeviceScroll.Visibility==Visibility.Collapsed && full.BackToProfile.Visibility==Visibility.Visible &&
            full.Page.Children.OfType<Border>().Count()==3,"settings fill the panel in three groups");
        var backKey=full.BackToProfile.KeyboardAccelerators.Single();
        Check(backKey.IsEnabled && backKey.Key==Windows.System.VirtualKey.Left &&
            backKey.Modifiers==Windows.System.VirtualKeyModifiers.Menu,"Alt+Left on settings back button");
        Click(full.BackToProfile);await Task.Delay(150);
        Check(!backKey.IsEnabled,"back accelerator disabled on profile page");
        Check(full.Tab==2 && full.DeviceScroll.Visibility==Visibility.Visible,"back restores the selected profile tab");
        Click(full.Preferences);await Task.Delay(150);
        full.LoginToggle!.IsOn=true;Check(StartAtLogin && !General.Silent,"login toggle independent");
        full.SilentToggle!.IsOn=true;full.LoginToggle.IsOn=false;
        Check(!StartAtLogin && General.Silent,"silent toggle independent");
        full.SilentToggle.IsOn=false;
        var pickerDialog=full.ShortcutDialog(0); // No OS-level shortcut registration in smoke mode.
        var opened=pickerDialog.ShowAsync();await Capture(pickerDialog,"shortcut");
        Check(pickerDialog.IsPrimaryButtonEnabled && pickerDialog.IsSecondaryButtonEnabled,"shortcut dialog");
        pickerDialog.Hide();await opened;
        full.Navigate(5);Click(full.Preferences);await Task.Delay(220);
        Check(full.Tab==2,"gear returns to previous profile page");
        ShowQuick();Click(compact.Preferences);await Task.Delay(240);
        Check(full.Tab==7 && fullWindow.AppWindow.IsVisible,"compact opens settings");
        Click(full.Preferences);await Task.Delay(220);
        Check(full.Tab==2,"return from compact settings");
        if(Environment.GetCommandLineArgs().Contains("--verify-folder")){
            full.Navigate(6);await Task.Delay(400);
            Click(full.DebugExport!);await Task.Delay(350);
            for(int i=0;i<600 && Busy;i++)await Task.Delay(100);
            Check(!Busy && full.DebugExport!.IsEnabled,"folder picker closed and export reenabled");
            return;
        }
        ShowQuick();
        Check(ParsePermission("ask-admin")==true && ParsePermission("standard")==false && ParsePermission("unexpected")==null,"startup preference validation");
        Check(!AutoRequest(null,false,false) && AutoRequest(true,false,false) && !AutoRequest(true,true,false) && !AutoRequest(true,false,true),"admin startup and setup guard");
        Check(ResumeFlags(false,true,true)==" --permissions --paused" && ResumeFlags(true,false,false)==" --tray","preserve pause and destination");
        Check(!permissionPending && AlwaysAdmin!=true,"no permission prompt on first use");
        Check(compact.MoreModes.Visibility==Visibility.Collapsed && full.MoreModes.Visibility==Visibility.Visible &&
            compact.Journal.ActualHeight==0 && compact.Xbox.ActualWidth>compact.Direct.ActualWidth,"simple quick panel");
        Click(compact.Xbox);await Task.Delay(110);
        Check(Edited.Xbox,"one click Xbox");
        foreach(bool dark in new[]{false,true}){
            SetTheme(dark,false);Tick();
            full.Navigate(0);
            var demoInput=Demo with {Raw=Demo.Raw!.Value with {LX=39,LY=60,RX=222,RY=158,LT=87,RT=198,
                Bits=(1<<1)|(1<<7)|(1<<10)|(1<<14)|(1<<15)|(1<<21),Finger=7,TouchX=423,TouchY=340,Finger2=43,TouchX2=1510,TouchY2=727}};
            ShowPreview();
            await Task.Delay(160);
            var view=preview!;
            var f=demoInput.Raw!.Value;
            var idle=Demo.Raw!.Value;
            void FrameAt(Frame raw,long time,ushort mask=0)=>Events.Record(new(raw,OutputMode.XInput,new Output(mask,0,0,0,0,0,0)),time);
            FrameAt(idle,100);
            FrameAt(f,120,0x1000);
            FrameAt(f,121,0x1000);
            FrameAt(f with{Finger=43,Finger2=7},122,0x1000);
            FrameAt(f with{Finger=-1},123,0x1000);
            FrameAt(idle,252);
            view.Drain();
            Check(view.Entries.Sum(e=>e.Raw.Split("触摸").Length-1)==2 && view.Entries.Sum(e=>e.Raw.Split("抬起").Length-1)==2,"dual touch swap "+dark);
            Check(view.Entries.Any(e=>e.Raw.Contains("左背键 松开 132 ms") && e.Mapped.Contains("A 松开 132 ms")),"Edge timing "+dark);
            FrameAt(idle with{Bits=2},300,0x4000);FrameAt(idle,303);view.Drain();
            Check(view.Entries.Last().Raw.EndsWith("3 ms") && view.Entries.Last().Mapped=="X 松开 3 ms","fast tap "+dark);
            FrameAt(idle with{Bits=2},400);
            var holdProfile=new Profile{Mode=OutputMode.XInput};
            holdProfile.Hold[1]=4;
            var holdMapper=new Mapper();
            var held=idle with{Bits=2};
            holdMapper.Apply(held,holdProfile,.2);
            var heldOut=holdMapper.Apply(held,holdProfile,.2);
            Events.Record(new(held,OutputMode.XInput,heldOut,HoldStarted:holdMapper.HoldStarted),800);
            view.Drain();
            Check(view.Entries[^2] is {Mapped:"—",Time:"—"} && view.Entries[^1] is {Raw:"× 叉 长按",Mapped:"Y 按下",Time:"00:00:00"},"delayed hold paired at submission");
            FrameAt(idle,810);
            Events.Record(new(idle with{Bits=4},OutputMode.Keyboard,Waiting:true),900);
            Events.Record(new(idle,OutputMode.Keyboard),940);
            Events.Record(new(idle with{Bits=2},OutputMode.Keyboard,Keys:"键盘 空格 按下"),1000);
            Events.Record(new(null,OutputMode.Keyboard,Keys:"键盘 空格 松开"),1010);
            view.Drain();
            Check(view.Entries[^4].Mapped=="等待前台" && view.Entries[^2].Mapped=="键盘 空格 按下" && view.Entries[^1].Mapped.EndsWith("松开"),"keyboard focus and release");
            Events.Push(new(null));view.Drain();
            Check(view.Entries.Last().Raw=="采集结束","disconnect retained "+dark);
            for(int n=0;n<550;n++)FrameAt(idle with{Bits=n%2},1100+n);
            view.Drain();Check(view.Entries.Count==500,"bounded log");
            int created=view.CreatedRows;
            if(dark){
                using var process=System.Diagnostics.Process.GetCurrentProcess();
                for(int batch=0;batch<60;batch++){
                    for(int n=0;n<1000;n++)FrameAt(idle with{Bits=(n+batch)%2},3000+batch*1000+n);
                    view.Drain();
                    if(batch%10==9){
                        await Task.Delay(45);
                        process.Refresh();
                        log.WriteLine($"STRESS frames={(batch+1)*1000} rows={view.Entries.Count} created={view.CreatedRows} private={process.PrivateMemorySize64} managed={GC.GetTotalMemory(false)} handles={process.HandleCount}");
                    }
                }
            }
            Check(view.Entries.Count==500 && view.CreatedRows==created && view.LastVisible==view.Entries[^1].Raw,"recycle log rows and preserve order");
            if(dark)Check(Events.Snapshot() is {Rows.Length:10000,Dropped:>0},"bounded debug history");
            view.ClearLog();Check(view.Entries.Count==0 && Events.Snapshot().Rows.Length==0,"clear log");
            Events.Clear(true);
            var drift=idle with{LX=150};
            var dead=new Mapper().Apply(drift,new Profile{Mode=OutputMode.XInput,Left=30},.004);
            Events.Record(new(drift,OutputMode.XInput,dead),1800);
            Events.Record(new(idle with{Finger=7,TouchX=50,TouchY=120},OutputMode.XInput),1850);
            Events.Record(new(idle with{Finger=7,TouchX=55,TouchY=124},OutputMode.XInput,new Output(0,0,0,0,0,0,0,5,4)),1860);
            view.Drain();
            Check(view.Entries[1].Raw.Contains("左摇杆") && view.Entries[1].Mapped=="—","stick within profile dead zone");
            Check(view.Entries[^1].Raw.Contains("移动") && view.Entries[^1].Mapped=="鼠标 Δ(5, 4)","touch maps to mouse");
            UpdateLog(false);
            Check(Events.Entries.Count==0 && Events.Snapshot().Rows.Length==0,"hidden panels clear history");
            UpdateLog(true);
            FrameAt(idle,2000);
            FrameAt(idle with{Bits=2},2010,0x1000);FrameAt(idle,2130);
            FrameAt(idle with{Bits=1<<21},2200,0x0100);FrameAt(idle,2262);
            FrameAt(idle with{Bits=1<<17},2300);FrameAt(idle,2340);
            Events.Record(new(idle with{Bits=1<<14,LT=160},OutputMode.XInput,new Output(0,148,0,0,0,0,0)),2420);
            FrameAt(idle,2580);
            FrameAt(idle with{Bits=4},2630,0x2000);FrameAt(idle,2712);
            FrameAt(idle with{Bits=2},2900,0x1000);view.Drain();
            await Capture(view,"preview"+(dark?"-dark":""));
            Check(view.HasVisibleRows,"rendered log rows");
            previewWindow!.Close();
            Check(preview==null,"preview close "+dark);
            Mode(OutputMode.XInput);Save();
            demoInput=demoInput with{Mode=OutputMode.XInput,Xbox=true,Note="XInput · 已连接"};
            compact.Render(demoInput,"");full.Render(demoInput,"");
            await Capture(compact,"compact"+(dark?"-dark":""));
            await Capture(full,"advanced"+(dark?"-dark":""));
            Check(VisualStateManager.GoToState(full.Art,"PointerOver",false),"journal hover state");
            await Capture(full,"journal-hover"+(dark?"-dark":""));
            var inset=full.Journal.TransformToVisual(full.Art).TransformPoint(default);
            Check(inset.X>=8 && inset.Y>=6 && full.Art.ActualWidth-full.Journal.ActualWidth-inset.X>=8 &&
                full.Art.ActualHeight-full.Journal.ActualHeight-inset.Y>=5 && full.Art.CornerRadius.TopLeft>=6 &&
                full.Journal.Aligned,$"rounded journal inset {inset.X:F1}, {inset.Y:F1}");
            VisualStateManager.GoToState(full.Art,"Normal",false);
            for(int step=0;step<512;step++){
                full.ShowLight(new((step*19)%full.ActualWidth,(step*31)%full.ActualHeight));
                if(step%64==63)await Task.Yield();
            }
            full.HideLight();
            Check(full.IsLoaded,"pointer sweep across cards and rounded controls");
            if(!dark){
                Shell.Place(fullWindow,890,600,false,true);
                await Capture(full,"narrow");
                Check(!full.Model.IsTextTrimmed && !full.State.IsTextTrimmed && full.Journal.Aligned,"narrow dashboard");
                Check(full.DeviceScroll.ScrollableHeight<1 && full.Journal.RowLimit<6 &&
                    full.Journal.Latest(true)=="A 按下",$"narrow profile fits with latest output {full.Journal.RowLimit}, overflow {full.DeviceScroll.ScrollableHeight}");
                Shell.Place(fullWindow,1110,792,false,true);
                await Task.Delay(160);
            }
            foreach(var surface in new[]{compact,full}){
                var status=surface.StatusGroup;
                double center=status.TransformToVisual(surface).TransformPoint(default).X+status.ActualWidth/2;
                Check(Math.Abs(center-surface.ActualWidth/2)<1.6,"status center "+surface.ActualWidth);
                Check(surface.Preferences.TransformToVisual(surface).TransformPoint(default).X<22 &&
                    surface.Preferences.TransformToVisual(surface).TransformPoint(default).Y>surface.ActualHeight-54 &&
                    center+status.ActualWidth/2<surface.FooterActions.TransformToVisual(surface).TransformPoint(default).X,"footer clearance "+surface.ActualWidth);
            }
            var guideChoice=full.Page.Children.OfType<Grid>().SelectMany(row=>row.Children.OfType<PageComboBox>())
                .Single(c=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(c)=="PS / Guide 键");
            Check(guideChoice.SelectedIndex==0 && Edited.Guide==GuideMethod.Disabled && guideChoice.SelectedItem?.ToString()=="不呼出任何功能（默认）","Guide disabled by default");
            foreach(var choice in new[]{GuideMethod.Auto,GuideMethod.Native,GuideMethod.GameBar,GuideMethod.Disabled}){
                guideChoice.SelectedIndex=((int)choice+1)%4;
                Check(Edited.Guide==choice,"UI Guide "+choice);
            }
            Check(full.Journal.RowLimit==6 && full.Journal.Latest(true)=="A 按下",$"restore all six rows {full.Journal.RowLimit} at {full.DeviceScroll.ActualHeight}");
            Check(!compact.Active.IsTextTrimmed && compact.Active.Text=="XInput · 全局默认","compact status fits");
            Check(compact.OutputReady && !compact.State.IsTextTrimmed && !full.Model.IsTextTrimmed &&
                !compact.Model.IsTextTrimmed && compact.DeviceScroll.ScrollableHeight<1,"connected without clipping "+dark);
            Check(Microsoft.UI.Xaml.Automation.AutomationProperties.GetItemStatus(compact.Xbox)=="已选中" &&
                Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(compact.Rumble)=="震动强度","mode and slider accessible");
            compact.Render(demoInput with{Mode=OutputMode.Direct,Xbox=false,Note="转换未就绪"},"");
            Check(!compact.OutputReady && compact.State.Text=="转换未就绪" && compact.Model.Text=="DualSense Edge","connected input with no output");
            compact.Render(new Status(Note:"等待 DualSense 接入"),"");
            Check(!compact.OutputReady && compact.State.Text=="未连接" && !compact.Notice.IsOpen,"waiting without warning");
            if(!dark)await Capture(compact,"waiting");
            compact.Render(demoInput with{Mode=OutputMode.Direct,Xbox=false},"驱动未就绪，请检查虚拟手柄。");
            if(!dark)await Capture(compact,"warning");else await Task.Delay(150);
            var bottom=compact.Notice.TransformToVisual(compact.DeviceScroll).TransformPoint(default).Y+compact.Notice.ActualHeight;
            Check(compact.Notice.ActualHeight>0 && bottom<=compact.DeviceScroll.ActualHeight+1,"warning above fold");
            Check(compact.DeviceScroll.ScrollableHeight<1,$"warning and profile fit {compact.DeviceScroll.ScrollableHeight}");
            Check(compact.Notice.IsOpen && compact.Notice.Severity==InfoBarSeverity.Warning,"visible device warning");
            compact.Render(demoInput,"");
            await Task.Delay(100);
            Check(!compact.Notice.IsOpen && compact.OutputReady && compact.DeviceScroll.ScrollableHeight<1,"clear warning on recovery");
            Check(Dashboard.AccentInk(Microsoft.UI.Colors.Red)==Microsoft.UI.Colors.Black &&
                Dashboard.AccentInk(Microsoft.UI.Colors.Blue)==Microsoft.UI.Colors.White,"contrast on saturated accents");
            Check(full.LightDemo()>=2 && compact.LightDemo()>=2,"adjacent glow "+dark);
            await Capture(compact,"light"+(dark?"-dark":""));
            Look.PointerLight=false;ApplyAppearance(false);
            Check(full.LightDemo()==0 && compact.LightDemo()==0,"glow switch "+dark);
            Look.PointerLight=true;ApplyAppearance(false);
            Check(compact.ActualTheme==full.ActualTheme && (full.ActualTheme==ElementTheme.Dark)==dark,"theme "+dark);
            Check(new KeyVisual("□ 方块").CreatePath().Data.Bounds.Width>10,"vector geometry");
            Check(Profile.Targets.Count(key=>new KeyVisual(key).SystemGlyph!=null)==16,"Windows controller glyphs");
            Check(Profile.Sources.Concat(Profile.Targets).All(key=>new KeyVisual(key).Icon().Children.Count>0),"every controller key has content");
            Check(full.QuickButton.TransformToVisual(full).TransformPoint(default).Y>full.ActualHeight-60 &&
                full.QuickButton.TransformToVisual(full).TransformPoint(default).X>full.ActualWidth-125,"bottom right quick action");
            Check(full.Journal.Aligned && full.Journal.LatestTime=="00:00:02" && full.Journal.Latest(false)=="× 叉 按下" && full.Journal.Latest(true)=="A 按下","paired full panel rows "+dark);
            var sim=new Operation(f,OutputMode.XInput,new Output(0x2101,35,100,-32767,32767,0,0),true);
            Check(InputEvents.Project(f,sim) is {Bits:50196,LX:0,LY:0,LT:35,RT:100,Contacts:0},"XInput actual mapped report");
            foreach(var mode in new[]{OutputMode.DS4,OutputMode.DS5,OutputMode.DSE}){
                var output=InputEvents.Project(f,sim with{Mode=mode});
                Check(output.Held(17) && output.Held(21)==(mode==OutputMode.DSE) &&
                    output.Contacts==(mode==OutputMode.DS4?0:2),"mapped report "+mode);
            }
            Events.Clear(true);
            bool Centered(FrameworkElement parent,Canvas icon){
                var at=icon.TransformToVisual(parent).TransformPoint(default);
                return Math.Abs(at.X+(icon.ActualWidth-parent.ActualWidth)/2)<1.5 && Math.Abs(at.Y+(icon.ActualHeight-parent.ActualHeight)/2)<1.5;
            }
            foreach(int layer in new[]{0,1,2}){
                full.MappingLayer!.SelectedIndex=layer;
                await Task.Delay(110);
                var tiles=full.MappingTiles!;
                Check(tiles.Children.Count==Profile.Sources.Length && tiles.Children.Cast<Grid>().All(pair=>
                    pair.Children[0] is Border {Child:Canvas source} left && Centered(left,source) &&
                    pair.Children[2] is Button {Content:Canvas target} right && Centered(right,target)),"centered source + target "+layer);
                var select=(Button)((Grid)tiles.Children[0]).Children[2];
                var popup=(Flyout)select.Flyout;
                popup.ShowAt(select);await Task.Delay(270);
                var options=(Grid)popup.Content;
                Check(options.Children.Count==(layer==0?18:19) && options.Children.Cast<Button>().All(b=>b.CornerRadius.TopLeft==8 && b.Content is Canvas glyph && Centered(b,glyph)),"rounded icon flyout "+layer);
                if(layer==0)await Capture(options,"key-options"+(dark?"-dark":""));
                popup.Hide();await Task.Delay(160);
            }
            full.MappingLayer!.SelectedIndex=0;
            Mode(OutputMode.Direct);Save();
            Check(compact.Profiles is PageComboBox && compact.Rumble is PageSlider,"page wheel controls");
            for(int i=0;i<9;i++){
                full.Navigate(i);Tick();await Task.Delay(70);
                if(Edited.Mode==OutputMode.Direct)full.Render(new Status(Note:"直连"){Released=true},"");
                Check(full.Tab==i && full.Page.Children.Count>0,"page "+i);
                if(i==2){
                    var inertia=full.Page.Children.OfType<Grid>().SelectMany(row=>row.Children.OfType<PageSlider>()).Single(s=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(s)=="滑动惯性");
                    inertia.Value=77;Check(Edited.TouchInertia==77,"inertia slider updates profile");
                    inertia.Value=35;
                    if(dark)await Capture(full,"motion-dark");
                }
                if(i==8){
                    var tone=SpeakerCheck.Chime();
                    Check(tone.Length==96000 && tone.Max()>0 && tone[0]==0 && tone[48000]==0,"stereo test tone");
                    Check(full.AdaptiveSwitch==null,"no duplicate trigger controls");
                    await Capture(full,"controller-test"+(dark?"-dark":""));
                }
                if(i==1){
                    Check(full.TriggerScope?.SelectedIndex==0,"profile triggers by default");
                    Mode(OutputMode.XInput);
                    var sliders=full.Page.Children.OfType<Grid>().SelectMany(g=>g.Children.OfType<PageSlider>()).Take(4).ToArray();
                    var initial=sliders.Select(s=>s.Value).ToArray();
                    for(int k=0;k<4;k++)sliders[k].Value=new[]{16,27,12,155}[k];
                    Check(Edited.Left==16 && Edited.Right==27 && Edited.Trigger==12 && Edited.Curve==155,"preview slider binding");
                    Check(Mapper.Response(.16,16,155)==0 && Mapper.Response(1.1,27,155)==1 &&
                        Math.Abs(Mapper.Response(.6,20,200)-.25)<1e-8 && Mapper.Response(.5,0,50)>.5,"radial curve boundaries");
                    Check(Mapper.TriggerValue(25,10)==0 && Mapper.TriggerValue(255,90)==255 &&
                        !KeyboardOutput.PastThreshold(25,10) && KeyboardOutput.PastThreshold(26,10),"trigger cutoffs");
                    Save();full.Render(demoInput,"");
                    var chart=full.AxisView!;
                    Check(chart.Live && chart.TriggerReadout(0).Contains("25"),"live response from raw report");
                    await Capture(full,"axes"+(dark?"-dark":""));
                    if(dark){
                        chart.Width=320;await Task.Delay(130);
                        Check(chart.ActualHeight>330,"narrow response graph on separate row");
                        await Capture(chart,"axes-narrow");
                        chart.Width=double.NaN;
                    }
                    full.Render(demoInput with{Released=true},"");
                    Check(!chart.Live && chart.TriggerReadout(0).StartsWith("死区"),"release clears marker");
                    for(int k=0;k<4;k++)sliders[k].Value=initial[k];
                    Mode(OutputMode.Direct);Save();Tick();
                    full.AdaptiveSwitch!.IsOn=true;
                    full.EffectMode[0].SelectedIndex=1;
                    Click(full.ApplyEffects!);await Task.Delay(110);
                    Check(Edited.TriggerEffects is {Enabled:true,Synchronized:true,Left.Style:TriggerStyle.Constant,Right.Style:TriggerStyle.Constant} && !Triggers.Enabled,"save synced profile triggers");
                    Check((Edited with{Mode=OutputMode.Direct}).Effective(false,false).Adaptive==null,"direct releases synced triggers");
                    var applied=(Edited with{Mode=OutputMode.DSE}).Effective(false,false);
                    var report=Reports.Make(false,0,applied,0,false,true,false);
                    Check(report.AsSpan(11,11).SequenceEqual(report.AsSpan(22,11)) && report[11]==0x21,"synced L2 R2 report");
                    Check(TriggerPair.Parse(System.Text.Json.JsonSerializer.Serialize(Edited.TriggerEffects))!.Synchronized,"persist synchronization");
                    full.ApplyEffects!.StartBringIntoView(new BringIntoViewOptions{AnimationDesired=false,VerticalAlignmentRatio=1});
                    await Capture(full,"synced-triggers"+(dark?"-dark":""));
                    full.AdaptiveSwitch.IsOn=false;
                    Check(full.EffectMode[1].SelectedIndex==1,"split starts from applied synchronized values");
                    full.TriggerScope!.SelectedIndex=1;
                    full.GlobalOverride!.IsOn=true;
                    full.AdaptiveSwitch!.IsOn=false;
                    full.EffectMode[0].SelectedIndex=2;full.EffectMode[1].SelectedIndex=3;
                    Check(!Triggers.Enabled,"trigger changes pending");
                    Click(full.ApplyEffects!);
                    await Task.Delay(110);
                    Check(Triggers.Enabled && Triggers.Left.Style==TriggerStyle.Progressive && Triggers.Right.Style==TriggerStyle.Pulse,"apply trigger pair");
                    full.ApplyEffects!.StartBringIntoView(new BringIntoViewOptions{AnimationDesired=false,VerticalAlignmentRatio=1});
                    await Capture(full,"triggers"+(dark?"-dark":""));
                    full.GlobalOverride.IsOn=false;Check(!Triggers.Enabled,"restore profile effects");
                    full.TriggerScope.SelectedIndex=0;
                    Check(full.AdaptiveSwitch.IsOn && full.EffectMode[0].SelectedIndex==1,"profile survived global override");
                    full.TriggerScope.SelectedIndex=1;
                    full.GlobalOverride!.IsOn=true;
                    Check(!full.AdaptiveSwitch!.IsOn && full.EffectMode[0].SelectedIndex==2 && full.EffectMode[1].SelectedIndex==3,"restore independent global trigger settings");
                    full.GlobalOverride.IsOn=false;
                    Edited.TriggerEffects=null;
                    SetTriggers(TriggerPair.Default);
                }
                if(i==6){
                    var groups=full.Page.Children.OfType<Border>().Select(b=>(StackPanel)b.Child).ToArray();
                    var choices=groups.SelectMany(g=>g.Children.OfType<CheckBox>()).ToArray();
                    Check(groups.Length==3 && choices.Length==2 && choices.All(c=>!Dashboard.LightSurface(c)),"no glow around checkboxes");
                    Check(Dashboard.LightSurface(full.CheckUpdate!) && Dashboard.LightSurface(new PageComboBox()),"retain control light");
                    full.ShowLight(choices[0].TransformToVisual(full.Root).TransformPoint(new(8,14)));
                    await Capture(full,"support-hover"+(dark?"-dark":""));
                    full.HideLight();
                }
                if(i==7){
                    var toggle=full.AdminToggle!;
                    toggle.IsOn=true;Check(AlwaysAdmin==true,"admin opt in");
                    toggle.IsOn=false;Check(AlwaysAdmin==false,"admin opt out");
                    Check(full.Page.Children.OfType<Border>().SelectMany(card=>((StackPanel)card.Child).Children.OfType<Button>()).Single().IsEnabled!=VirtualSense.Elevated,"current access reflects token");
                    await Capture(full,"general"+(dark?"-dark":""));
                }
                if(i==4){
                    for(int j=0;j<60 && full.ComponentStatus.Contains("检测中");j++)await Task.Delay(50);
                    Check(!full.ComponentStatus.Contains("检测中") && full.ComponentStatus.Contains("HidHide"),full.ComponentStatus);
                    await Capture(full,"diagnostics"+(dark?"-dark":""));
                }
                if(i==5){
                    var filePicker=full.CreatePicker(Dashboard.PictureTypes);
                    Check(filePicker.FileTypeFilter.Contains(".png") && filePicker.FileTypeFilter.Contains(".webp"),"desktop picker with picture filters");
                    Look.Transparency=62;Look.Frost=60;Look.Font="Microsoft YaHei UI";
                    await LoadPicture(FileInApp("controller.png"));
                    Check(BackgroundPhoto!=null && full.FontFamily.Source==Look.Font,"picture and font "+dark);
                    var photo=BackgroundPhoto;Look.Frost=40;await BlurPicture(false);
                    Check(ReferenceEquals(BackgroundPhoto,photo),"reuse background bitmap");
                    Check(Math.Abs(full.Dimming-(dark?.42:0))<.001,"auto dim "+dark);
                    Look.AutoDim=false;ApplyAppearance();Check(full.Dimming==0,"disable dim");
                    Look.AutoDim=true;Look.Palette=3;Look.Custom=0x326699;ApplyAppearance();
                    Check(Accent.R==50 && Accent.B==153,"custom accent");
                    Look.Palette=2;ApplyAppearance();
                    Check(Accent==Extract(await Wallpaper.Read(FileInApp("controller.png"))),"photo accent");
                    full.BuildEditor();
                    await Capture(full,"theme"+(dark?"-dark":""));
                    Look.Palette=1;await RefreshPalette();
                    Check(full.appliedColor==Accent && compact.appliedColor==Accent,"desktop wallpaper or system fallback "+dark);
                    var restored=Appearance.Parse(System.Text.Json.JsonSerializer.Serialize(Look));
                    Check(restored.Palette==1 && restored.Custom==0x326699,"saved palette "+dark);
                    Look=new();await LoadPicture("");
                }
            }
        }
        full.Navigate(0);
        await Task.Delay(230);
        var reveal=SwitchTheme(false);
        await Task.Delay(165);
        bool showing=full.Revealing && compact.Revealing;
        await reveal;
        Check(showing && !full.Revealing && !compact.Revealing && full.ActualTheme==ElementTheme.Light,"circle reveal and cleanup");
        await SwitchTheme(true);
        const string path=@"D:\Games\Aurora\Game.exe";
        RenameProfile("常用方案");
        Check(Edited.Title=="常用方案" && compact.Profiles.SelectedItem as string==Edited.Title,"rename global");
        Reload(Config.Bind(path));
        Check(Edited.Name=="" && Edited.Title=="Game.exe","new binding starts with executable name");
        full.Navigate(6);
        Check(full.Rename.Visibility==Visibility.Collapsed,"hide rename in settings");await Capture(full,"support-dark");
        var links=full.Page.Children.OfType<Border>().Select(b=>(StackPanel)b.Child)
            .SelectMany(g=>g.Children.OfType<StackPanel>()).SelectMany(panel=>panel.Children.OfType<HyperlinkButton>()).ToArray();
        Check(links.All(link=>!Dashboard.LightSurface(link) && link.Padding.Left>=8 && link.ActualHeight>=31),"padded links without reveal outlines");
        Check(links.Length==3 && links.All(link=>link.ActualWidth>0 && link.NavigateUri.Scheme=="https")
            && links[0].NavigateUri.AbsoluteUri==Release.Latest && links[1].NavigateUri.AbsoluteUri==Dashboard.NewIssue
            && links[2].NavigateUri.AbsoluteUri==Dashboard.Repository,"GitHub support links");
        Check(!Automatic && full.CheckUpdate!.IsEnabled && full.InstallUpdate!.Visibility==Visibility.Collapsed,"manual update by default");
        Check(Updates.Startup && !Updates.Preview && NextCheck(100,Updates,true)==5100 &&
            NextCheck(100,new(false),true)==long.MaxValue && NextCheck(100,new(false,true),true)==100+Interval,"independent startup preference");
        var prefs=new UpdateOptions(false,true,true);
        Check(UpdateOptions.Parse(System.Text.Json.JsonSerializer.Serialize(prefs))==prefs,"persist preview channel and switches");
        full.AutoUpdate!.IsOn=true;
        Check(Automatic,"opt into updates");full.AutoUpdate.IsOn=false;
        Check(!Automatic && !SafeToRestart(true,false,false,false,false,true)
            && !SafeToRestart(false,false,true,false,false,true) && !SafeToRestart(false,false,false,true,false,false)
            && !SafeToRestart(false,false,false,false,false,false) && SafeToRestart(false,false,false,false,true,false)
            && SafeToRestart(false,false,false,false,false,true),"defer when busy or mapping");
        byte[] bytes=[12,2,34,71,90];
        string digest=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        string assetName="ControllerHelper-0.0.10-Setup.exe";
        string Remote(string hash,string repository,bool preview=false,bool draft=false)=>System.Text.Json.JsonSerializer.Serialize(new{
            tag_name="v0.0.10",draft,prerelease=preview,assets=new[]{new{name=assetName,size=bytes.Length,digest="sha256:"+hash,
                browser_download_url=repository+"/releases/download/v0.0.10/"+assetName}}});
        var local=new BuildId(new Version(0,0,9));
        var release=Release.Parse(Remote(digest,Dashboard.Repository),local)!;
        Check(release.Version==new BuildId(new Version(0,0,10)) && Release.Parse(Remote(digest,Dashboard.Repository),release.Version)==null
            && Release.Parse(Remote(digest,Dashboard.Repository),new BuildId(new Version(0,1,0)))==null,"numeric stable versions only");
        Check(Release.Parse(Remote(digest,Dashboard.Repository,true),local)==null &&
            Release.Parse(Remote(digest,Dashboard.Repository,false,true),local)==null,"skip draft and preview");
        var stable=Remote(digest,Dashboard.Repository);
        var beta=Remote(digest,Dashboard.Repository,true).Replace("0.0.10","0.0.11-preview.2");
        var feed="["+stable+","+beta+","+beta.Replace("preview.2","preview.10")+"]";
        Check(Release.Parse(feed,local)!.Version==release.Version && Release.Parse(feed,local,true)!.Version.ToString()=="0.0.11-preview.10","preview channel includes stable and ranks numerically");
        var rc=new BuildId(new Version(0,0,10),2);
        Check(Release.Parse(stable,rc)!.Version==release.Version && Release.Parse(beta,rc)==null &&
            Release.Parse(stable,BuildId.Read("0.0.11-preview.2")!.Value)==null,"graduate to stable without downgrading");
        Check(BuildId.Read("0.0.11-preview.0")==null && BuildId.Read("0.0.11-preview.3+foo")==null && BuildId.Current.Core.Build>=0,"canonical build id");
        foreach(bool timeout in new[]{false,true}){
            using var fixtureHandler=new UpdateFixture(timeout);
            using var client=new System.Net.Http.HttpClient(fixtureHandler);
            var budget=new UpdateRound(client);
            bool stopped=false;
            try{
                using var metadata=await budget.Get(new Uri(Release.Api),default);
                using var response=await budget.Open(release.Url,default);
            }catch(InvalidOperationException)when(!timeout){stopped=true;}
            catch(OperationCanceledException)when(timeout){stopped=true;}
            Check(stopped && fixtureHandler.Calls==budget.Requests && budget.Requests==(timeout?1:3),
                timeout?"stop immediately on timeout":"three requests including metadata and redirects");
        }
        foreach(var bad in new[]{Remote("",Dashboard.Repository),Remote(digest,"https://example.org")}){
            bool refused=false;try{Release.Parse(bad,local);}catch(InvalidDataException){refused=true;}
            Check(refused,"reject untrusted asset or missing hash");
        }
        using(var result=new MemoryStream()){
            await release.VerifyCopy(new MemoryStream(bytes),result,default);
            Check(result.ToArray().SequenceEqual(bytes),"verified download");
        }
        foreach(var bad in new[]{bytes[..2],new byte[bytes.Length],new byte[bytes.Length+1]}){
            bool refused=false;try{await release.VerifyCopy(new MemoryStream(bad),Stream.Null,default);}catch(InvalidDataException){refused=true;}
            Check(refused,"reject corrupt download");
        }
        Check(full.DebugFolder()!=null,"folder picker created");
        full.Navigate(6);
        var fixture=Directory.CreateDirectory(FileInApp("support-"+Guid.NewGuid().ToString("N"))).FullName;
        var stamp=new DateTimeOffset(2026,1,2,3,4,5,TimeSpan.Zero).AddTicks(1234567);
        Events.Record(new(Demo.Raw!.Value with{Bits=2},OutputMode.XInput,new Output(0x1000,0,0,0,0,0,0),
            Received:stamp,Submitted:stamp.AddTicks(3333)),2300,stamp.AddMilliseconds(8));
        var logs=new[]{"helper.log","helper.log.old","setup.log","setup.log.old"};
        var original=string.Join("\n",Enumerable.Range(1,610).Select(n=>$"{n} event"))+
            "\nWarning D:\\Games\\Aurora\\Game.exe\nHID\\VID_054C&PID_0DF2\\TESTSERIAL\nlast-event";
        foreach(var name in logs)File.WriteAllText(Path.Combine(fixture,name),original);
        var data=full.Snapshot(true,true);
        string bundle=await Task.Run(()=>data.Export(fixture,fixture,false));
        string ReadZip(System.IO.Compression.ZipArchive zip,string name){
            using var reader=new StreamReader(zip.GetEntry(name)!.Open());return reader.ReadToEnd();
        }
        using(var zip=System.IO.Compression.ZipFile.OpenRead(bundle)){
            Check(zip.Entries.All(e=>!e.FullName.Contains("..") && !e.FullName.Contains('\\')),"safe zip names");
            foreach(var item in zip.Entries){
                var body=ReadZip(zip,item.FullName);
                Check(!body.Contains("Game.exe") && !body.Contains("Aurora") && !body.Contains("TESTSERIAL") &&
                    !body.Contains("controller.png"),"masked "+item.FullName);
                if(item.Name.EndsWith(".json")){
                    using var doc=System.Text.Json.JsonDocument.Parse(body);
                    var root=doc.RootElement;
                    Check(item.Name switch{
                        "system.json"=>root.GetProperty("Windows").GetString()!.Length>0,
                        "components.json"=>root[0].GetProperty("Name").GetString()=="ViGEmBus",
                        "devices.json"=>root.TryGetProperty("XInputSlotsUsed",out _),
                        "status.json"=>root.TryGetProperty("Actual",out _),
                        "settings.json"=>root.GetProperty("Profiles")[1].GetProperty("Options").GetProperty("Exe").GetString()=="",
                        "manifest.json"=>root.GetProperty("OperationCount").GetInt32()>0,
                        _=>false
                    },"populated "+item.Name);
                }
            }
            Check(logs.All(n=>ReadZip(zip,"logs/"+n).StartsWith("1 event") && ReadZip(zip,"logs/"+n).EndsWith("last-event")),"no log tail truncation");
            var summary=ReadZip(zip,"environment.md");
            Check(summary.Contains("### ControllerHelper") && summary.Contains("HidHide") && !summary.Contains("按下") && !summary.Contains("event"),"public issue summary");
            var ops=ReadZip(zip,"logs/operations.log");
            using var entry=System.Text.Json.JsonDocument.Parse(ops.TrimEnd().Split('\n').Last());
            var row=entry.RootElement;
            Check(row.GetProperty("Received").GetDateTimeOffset()==stamp && row.GetProperty("Submitted").GetDateTimeOffset()==stamp.AddTicks(3333)
                && row.GetProperty("Mapped").GetString()!.Contains("A 按下") && row.GetProperty("Raw").GetString()!.Contains("× 叉"),"input and submission timestamps in debug log");
            Check(ReadZip(zip,"settings.json").Contains("KeyboardKeys") && ReadZip(zip,"settings.json").Contains("TriggerEffects"),"all profile settings");
        }
        var rawData=full.Snapshot(true,false);
        var rawZip=await Task.Run(()=>rawData.Export(fixture,fixture,true));
        using(var zip=System.IO.Compression.ZipFile.OpenRead(rawZip)){
            Check(zip.GetEntry("logs/operations.log")==null && logs.All(n=>ReadZip(zip,"logs/"+n)==original),"original logs optional without key history");
        }
        Check(bundle!=rawZip && !Directory.EnumerateFiles(fixture,"*.partial").Any(),"unique complete ZIP files");
        Events.Clear(true);
        full.Navigate(0);
        Check(Edited.Xbox && compact.Profiles.SelectedIndex==1 && full.Profiles.SelectedIndex==1,"profile sync");
        var renameDialog=full.RenameDialog(out var nameInput);
        var renameShown=renameDialog.ShowAsync();
        nameInput.Text="极光远征";
        await Capture(renameDialog,"rename");
        renameDialog.Hide();await renameShown;
        Check(Edited.Name=="" && nameInput.MaxLength==Profile.MaxNameLength && full.Rename.Visibility==Visibility.Visible,"cancel rename");
        var beforeRename=full.MappingTiles;
        RenameProfile("  极光远征  ");
        Check(Edited.Title=="极光远征" && full.ProfileTitle.Text==Edited.Title && compact.Profiles.SelectedItem as string==Edited.Title &&
            full.Profiles.SelectedItem as string==Edited.Title && ReferenceEquals(beforeRename,full.MappingTiles),"sync edited name without rebuilding controls");
        Check(Edited.Exe==path && ReferenceEquals(Config.Match(path),Edited) && Edited.Xbox,"renaming preserves game binding and mode");
        var namedFile=Path.Combine(fixture,"named-profiles.json");
        Config.Save(namedFile);
        var namedProfiles=Settings.Load(namedFile);
        Check(namedProfiles.Match(path).Title==Edited.Title && namedProfiles.Profiles[0].Title=="常用方案","named profile round trip");
        var maskedSettings=DebugReport.SettingsSnapshot(this);
        Check(!maskedSettings.Contains("极光远征") && !maskedSettings.Contains("常用方案"),"no custom names in support settings");
        await Capture(full,"named-profile");
        RenameProfile("   ");
        Check(Edited.Title=="Game.exe" && Edited.Exe==path,"empty name restores file name");
        Config.Profiles[0].Name="";Reload(index);
        full.Tabs.SelectedItem=full.Tabs.Items[3];
        await Task.Delay(80);
        compact.Rumble.Value=57;
        Check(full.motor?.Value==57 && Edited.Rumble==57,"quick to full rumble");
        full.motor!.Value=21;
        Check(compact.Rumble.Value==21,"full to quick rumble");
        Check(Edited.Rumble==21 && Config.Profiles[0].Rumble==80,"independent values");
        Check(compact.Lifetime.SelectedIndex==1 && Edited.WhileRunning==true,"default process lifetime");
        full.Lifetime.SelectedIndex=0;
        Check(Edited.WhileRunning==false && compact.Lifetime.SelectedIndex==0,"lifetime sync");
        compact.Lifetime.SelectedIndex=1;
        foreach(var mode in Enum.GetValues<OutputMode>()){
            Mode(mode);
            Check(Edited.Mode==mode && Config.Profiles[0].Mode==OutputMode.Direct,"output "+mode);
        }
        Mode(OutputMode.DS4);Save();active=Edited;
        full.Navigate(0);
        full.Render(Demo with{Note="DS4 · 已连接",Mode=OutputMode.DS4,Name=Edited.Title},"");
        await Capture(full,"ds4-map-dark");
        full.Tabs.SelectedItem=full.Tabs.Items[1];Tick();
        full.Render(Demo with{Note="DS4 · 已连接",Mode=OutputMode.DS4,Name=Edited.Title},"");
        full.Saved.Text="已保存";
        await Capture(full,"application-dark");
        full.AdaptiveSwitch!.IsOn=false;full.EffectMode[0].SelectedIndex=2;full.EffectMode[1].SelectedIndex=3;
        await Task.Delay(100);
        full.ApplyEffects!.StartBringIntoView(new BringIntoViewOptions{AnimationDesired=false,VerticalAlignmentRatio=1});
        await Capture(full,"profile-triggers-dark");
        full.Tabs.SelectedItem=full.Tabs.Items[0];
        Mode(OutputMode.XInput);
        full.Render(Demo with{Note="XInput · Game Bar",Mode=OutputMode.XInput,Xbox=true,Name=Edited.Title,
            Mapped=new Output(0x1108,45,192,16000,12500,0,0)},"");
        await Capture(full,"gamebar-dark");
        Mode(OutputMode.Direct);TogglePause();Check(Paused && !Edited.Xbox,"pause");TogglePause();
        SetManage(true);
        Check(compact.Direct.IsEnabled && full.Direct.IsEnabled && !Edited.Virtual && !compact.Rumble.IsEnabled,"direct available under takeover");
        void Click(Button button){
            var peer=new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(button);
            ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer).Invoke();
        }
        Click(full.MoreModes);await Task.Delay(220);
        Check(full.KeysMode.IsLoaded && full.KeysMode.ActualHeight>0,"other modes menu");
        var keyboardPeer=new Microsoft.UI.Xaml.Automation.Peers.MenuFlyoutItemAutomationPeer(full.KeysMode);
        ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)keyboardPeer).Invoke();
        await Task.Delay(180);
        Check(Edited.Mode==OutputMode.Keyboard && full.Tab==0 && full.MappingTiles?.Children.Count==25 && full.MappingLayer==null,"keyboard mapping from full panel menu");
        var source=(Grid)full.MappingTiles!.Children[1];
        var keyButton=(Button)source.Children[2];
        var pick=(Flyout)keyButton.Flyout;
        pick.ShowAt(keyButton);await Task.Delay(260);
        var keyGrid=(Grid)pick.Content;
        Check(keyGrid.Children.Count==KeyboardOutput.Labels.Count && keyGrid.ActualWidth>=390,"keyboard palette layout");
        await Capture(keyGrid,"keyboard-keys-dark");
        Click(keyGrid.Children.Cast<Button>().Single(x=>(int)x.Tag==32));await Task.Delay(210);
        Check(Edited.KeyboardKeys[1]==32 && Edited.Keys[1]==1 && Config.Profiles[0].KeyboardKeys[1]==0,"assign one keyboard key independently");
        active=Edited;
        full.Render(Demo with{Mode=OutputMode.Keyboard,Note="键盘 · 等待前台"},"");
        Check(!full.OutputReady,"keyboard waiting for focus");
        full.Saved.Text="已保存";
        await Capture(full,"keyboard-dark");
        full.Navigate(1);
        var checkKeys=Demo with{Mode=OutputMode.Keyboard,Note="键盘",Raw=Demo.Raw!.Value with{Bits=3<<14,LT=1,RT=255}};
        full.Render(checkKeys,"");
        Check(full.AxisView is {Live:true} keyGraph && keyGraph.TriggerReadout(0).EndsWith("松开") &&
            keyGraph.TriggerReadout(1).EndsWith("触发"),"keyboard preview uses digital threshold");
        await Capture(full,"keyboard-axes-dark");
        full.Render(checkKeys with{Raw=null},"");
        Check(!full.AxisView!.Live,"disconnect clears preview");
        Click(full.Pause);await Task.Delay(90);
        full.Render(checkKeys,"");
        Check(!full.AxisView!.Live,"pause ignores stale frames");
        Check(!full.OutputReady && full.State.Text=="已暂停","stale frame cannot override pause");
        full.Navigate(0);
        Check(Paused && Edited.Mode==OutputMode.Keyboard && (string)compact.Pause.Content=="恢复","pause preserves keyboard mode");
        Click(full.Direct);await Task.Delay(110);
        Check(Paused && Edited.Mode==OutputMode.Direct,"editing does not resume paused output");
        TogglePause();
        Check(Manage && !Edited.Effective(true,false).Managed && Edited.KeyboardKeys[1]==32,"direct takes precedence, keeps key bindings");
        var direct=new Status(Note:"直连"){Released=true};
        compact.Render(direct,"");full.Render(direct,"");
        await Capture(compact,"direct-dark");
        active=Config.Profiles[0];
        full.Navigate(4);Tick();
        full.Render(Demo with{Note="XInput · 全局接管",Mode=OutputMode.XInput,Xbox=true,Managed=true,Name=Edited.Title},"");
        full.Saved.Text="已保存";
        await Capture(full,"takeover-dark");
        SetManage(false);
        Check(full.Direct.IsEnabled && !Edited.Virtual && !compact.Rumble.IsEnabled,"restore direct");
        var picker=new GamePicker(Config,path){XamlRoot=compact.XamlRoot,RequestedTheme=compact.RequestedTheme};
        var scan=await Task.Run(picker.Scan);
        log.WriteLine($"Readable processes: {scan.Length}");
        string? target=Environment.GetCommandLineArgs().FirstOrDefault(s=>s.StartsWith("--verify-app="))?.Substring(13);
        if(!string.IsNullOrEmpty(target)){
            var found=scan.FirstOrDefault(p=>p.Windowed && string.Equals(Path.GetFileName(p.Exe),target,StringComparison.OrdinalIgnoreCase));
            Check(found!=null,"running window visible in picker");
            var sample=new Settings();
            var selected=sample.Profiles[sample.Bind(found!.Exe)];
            var foreground=Native.Foreground();
            log.WriteLine("Live foreground matches requested app: "+string.Equals(foreground,found.Exe,StringComparison.OrdinalIgnoreCase));
            Check(sample.Resolve(found.Exe,null,RunningPath)==selected,"live game exact binding");
            Check(sample.Resolve("",null,RunningPath)==selected,"live background startup");
            selected.WhileRunning=null;
            Check(sample.Resolve("",selected,RunningPath)==sample.Profiles[0],"return to global");
            sample.KeepRunning=true;
            Check(sample.Resolve("",selected,RunningPath)==selected,"live game background retention");
        }
        picker.Populate([new(path,"极光远征",true,true),new(@"E:\Library\Orbit\Game.exe","Orbit",true,false),
            new(@"E:\Games\Rally.exe","山地拉力",true,false),new(path,"",false,true),new(@"C:\Games\Launcher.exe","",false,false)]);
        void CheckSearch(GamePicker dialog,string label){
            var q=dialog.Query;
            var b=dialog.RefreshButton;
            var icon=dialog.RefreshGlyph;
            var center=icon.TransformToVisual(b).TransformPoint(new(icon.ActualWidth/2,icon.ActualHeight/2));
            Check(icon.ActualWidth>0 && Math.Abs(center.X-b.ActualWidth/2)<1 && Math.Abs(center.Y-b.ActualHeight/2)<1,label+" glyph centered");
            var pos=b.TransformToVisual(q).TransformPoint(new Windows.Foundation.Point());
            var count=dialog.CountLabel;
            var apps=dialog.BackgroundApps;
            var text=count.TransformToVisual(q).TransformPoint(default);
            var check=apps.TransformToVisual(q).TransformPoint(default);
            var list=dialog.Rows.TransformToVisual(q).TransformPoint(default);
            Check(pos.Y>=q.ActualHeight+7 && Math.Abs(pos.X)<1 && q.ActualWidth>180 &&
                list.Y>=pos.Y+b.ActualHeight+7,label+" refresh below search gap="+(pos.Y-q.ActualHeight).ToString("0.0"));
            Check(text.X>=pos.X+b.ActualWidth+7 && check.X>=text.X+count.ActualWidth+7 &&
                check.X+apps.ActualWidth<=q.ActualWidth+1 && count.ActualWidth>0,label+$" toolbar separated [width {q.ActualWidth:0.0}, count {text.X:0.0}+{count.ActualWidth:0.0}, options {check.X:0.0}+{apps.ActualWidth:0.0}]");
        }
        var shown=picker.ShowAsync();await Task.Delay(300);
        CheckSearch(picker,"quick");
        Check(picker.Rows.Items.Count==3,"window filtering");
        picker.Rows.SelectedIndex=0;
        Check(picker.SelectedPath==path,"recent process first");
        picker.Rows.SelectedIndex=-1;
        await Capture(picker,"picker-dark");
        picker.Query.Text=@"E:\Library\Orbit\Game.exe";picker.Filter();
        picker.RefreshState(true);
        await Task.Delay(140);
        CheckSearch(picker,"quick filled busy");
        await Capture(picker,"picker-quick-busy");
        picker.RefreshState(false);
        picker.Query.Text="极光";picker.Filter();
        Check(picker.SelectedPath==path,"title search");
        picker.Query.Text="";picker.BackgroundApps.IsChecked=true;picker.Filter();
        Check(picker.Rows.Items.Count==4,"background and deduplication");
        picker.Hide();await shown;
        var wide=new GamePicker(Config){XamlRoot=full.XamlRoot,RequestedTheme=ElementTheme.Light};
        wide.Populate([]);
        var wideShown=wide.ShowAsync();await Task.Delay(350);
        CheckSearch(wide,"full");
        wide.RefreshState(true);
        wide.Query.Text="Game.exe";
        await Task.Delay(100);
        CheckSearch(wide,"busy");
        await Capture(wide,"picker-busy");
        wide.RefreshState(false);
        wide.Query.Text="";
        await Capture(wide,"picker-light");
        ((StackPanel)wide.Content).Width=226;
        wide.Query.Text=@"E:\Games\A very long directory\Game.exe";
        wide.Query.Focus(FocusState.Programmatic);
        await Task.Delay(150);
        CheckSearch(wide,"narrow filled");
        await Capture(wide,"picker-narrow");
        wide.Hide();await wideShown;
        Check(Config.Bind(path.ToUpperInvariant())==1 && Edited.Rumble==21,"binding reuse");
        Check(Config.Bind(@"E:\Library\Orbit\Game.exe")==2,"same-name paths");
        log.WriteLine("PASS smoke complete");
    }
}