using System;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Threading;
using Microsoft.UI.Xaml;
using Microsoft.UI.Windowing;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;

namespace ControllerHelper;
internal static class Program
{
    [STAThread]
    static int Main(string[] args){
        // The recovery process never displays windows or reads the user's profiles.
        if(args.Length>0 && args[0]=="--filter-guard"){
            if(args.Length!=2 || !int.TryParse(args[1],out int pid) || pid<=0)return 87;
            try{Takeover.Watch(pid);return 0;}
            catch(Exception e){Log.Write("手柄恢复失败："+e.Message);return 1;}
        }
        StartUi();
        return Environment.ExitCode;
    }
    static void StartUi(){
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_=>{
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            new App();
        });
    }
}

public partial class App : Application
{
    internal static string FileInApp(string name)=>Path.Combine(AppContext.BaseDirectory,name);
    internal static bool Testing {get;}=Environment.GetCommandLineArgs().Contains("--smoke");
    Mutex? mutex;
    EventWaitHandle? updateRequest;
    bool trayLaunch;
    internal Settings Config=new();
    internal Engine? engine;
    internal Profile Edited=>Config.Profiles[index];
    internal Profile? active;
    internal bool Paused,Busy,Manage;
    internal void SetManage(bool value){
        if(!Testing){
            Directory.CreateDirectory(Settings.Folder);
            if(value)File.WriteAllText(Takeover.Preference,"1");
            else File.Delete(Takeover.Preference);
        }
        Manage=value;
        Apply(true);RefreshViews();full.BuildEditor();
    }
    internal int index;
    internal Dashboard compact=null!,full=null!;
    internal Window quickWindow=null!,fullWindow=null!;
    Shell? shell;
    DispatcherQueueTimer? timer;
    bool quitting,dirty,dark,placed;
    long nextFocus,nextInfo,saveAt,dismissed=-1000;
    string focused="",conflict="",saveError="";
    internal string Audio="";
    internal string Recent {get;private set;}="";
    internal bool RecentIsForeground=>Recent!="" && focused==Recent;
    void Observe(string path){
        focused=path;
        if(Settings.IsOverlay(path))return;
        // Ignore the tray and shell flyouts when suggesting the previous application.
        if(path.Length==0)return;
        string name=Path.GetFileName(path);
        if(name.Equals("explorer.exe",StringComparison.OrdinalIgnoreCase) ||
           name.Equals("ShellExperienceHost.exe",StringComparison.OrdinalIgnoreCase) ||
           name.Equals("StartMenuExperienceHost.exe",StringComparison.OrdinalIgnoreCase) ||
           name.Equals("ControllerHelper.exe",StringComparison.OrdinalIgnoreCase))return;
        Recent=path;
    }
    string ThemeFile=>Path.Combine(Settings.Folder,"appearance.txt");
    public App(){
        InitializeComponent();
        UnhandledException+=(_,e)=>{Report(e.Exception);};
    }
    static void Report(Exception ex){
        if(Testing)File.WriteAllText(FileInApp("smoke-error.txt"),ex.ToString());
        else Log.Write(ex.ToString());
    }
    protected override async void OnLaunched(LaunchActivatedEventArgs args){
        var command=Environment.GetCommandLineArgs();
        string mode=command.Skip(1).FirstOrDefault()??"";
        bool restart=mode=="--restart-admin";
        trayLaunch=mode=="--tray" || restart && command.Contains("--tray");
        try{
            if(mode=="--install-sony"){
                if(!VirtualSense.Elevated){Shell.MessageBox(0,"安装驱动需要管理员权限。","ControllerHelper",48);Exit();return;}
                if(Shell.MessageBox(0,"安装 HIDMaestro 2.4.2 的虚拟手柄驱动和本机受信任签名证书？此操作会更改 Windows 驱动和证书存储，仅 DSE / DS5 需要。","确认安装驱动",0x134)==6){
                    using var ctx=new HIDMaestro.HMContext();
                    ctx.InstallDriver();
                    Shell.MessageBox(0,"驱动已安装。使用 DSE 或 DS5 时，请在软件设置 → 通用中申请管理员权限。","ControllerHelper",64);
                }
                Exit();return;
            }
            if(mode is "--test" or "--device" or "--loopback" or "--gamebar-test"){
                Environment.ExitCode=Tests.Run(mode);Exit();return;
            }
            if(!Testing){
                if(restart)AwaitPrevious(command);
                LoadGeneral();
                trayLaunch=StartInTray(mode,General.Silent,trayLaunch);
                mutex=new Mutex(true,@"Local\ControllerHelper.Desktop",out bool owner);
                if(!owner){
                    if(!trayLaunch)Shell.MessageBox(0,"已有 ControllerHelper 在运行，请先从托盘退出旧版。","ControllerHelper",64);
                    Environment.ExitCode=32;Exit();return;
                }
                Paused=(trayLaunch || restart) && command.Contains("--paused");
                try{if(File.Exists(PermissionFile))AlwaysAdmin=ParsePermission(File.ReadAllText(PermissionFile));}
                catch(IOException e){Log.Write(e.Message);}
                bool setup=trayLaunch && command.Contains("--setup-start");
                bool elevated=VirtualSense.Elevated;
                permissionPending=setup && AlwaysAdmin==true && !elevated;
                if(AutoRequest(AlwaysAdmin,elevated,setup) && RequestAdmin(trayLaunch))return;
                if(!Takeover.Recover())throw new IOException("无法恢复手柄，请关闭 HidHide 配置器后重试。");
                Manage=File.Exists(Takeover.Preference);
                Config=Settings.Load(Settings.FileName);
                LoadTriggers();
                StartUpdates();
                engine=new();
            }
            quickWindow=Create(false,out compact);
            fullWindow=Create(true,out full);
            dark=RequestedTheme==ApplicationTheme.Dark;
            if(!Testing && File.Exists(ThemeFile))dark=File.ReadAllText(ThemeFile)=="dark";
            LoadAppearance();
            SetTheme(dark,false);
            Reload(0);
            if(Testing){
                shell=new(Handle(quickWindow),_=>{});
                RegisterShortcuts();
                await Smoke();Quit();return;
            }
            Log.Write("ControllerHelper "+DebugReport.Version+" 启动，管理员="+VirtualSense.Elevated);
            shell=new(Handle(quickWindow),id=>quickWindow.DispatcherQueue.TryEnqueue(()=>TrayAction(id)));
            RegisterShortcuts();
            timer=quickWindow.DispatcherQueue.CreateTimer();
            timer.Interval=TimeSpan.FromMilliseconds(40);
            timer.Tick+=(_,_)=>Tick();
            timer.Start();
            try{Windows.Gaming.UI.GameBar.IsInputRedirectedChanged+=BarChanged;}catch(Exception){ /* Foreground fallback. */ }
            Observe(Native.Foreground());
            if(restart && command.Contains("--permissions")){full.Navigate(7);ShowFull();}
            else if(!trayLaunch || !shell.HasTray)ShowQuick();
            Tick();
            updateRequest=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\ControllerHelper.Update."+Environment.ProcessId);
        }catch(Exception ex){
            Report(ex);
            if(!Testing && !trayLaunch)Shell.MessageBox(0,ex.Message,"ControllerHelper",16);
            Quit();Environment.ExitCode=1;
        }
    }
    internal static nint Handle(Window w)=>WinRT.Interop.WindowNative.GetWindowHandle(w);
    Window Create(bool editor,out Dashboard view){
        var window=new Window{Title=editor?"ControllerHelper · 完整面板":"ControllerHelper · 快捷面板"};
        var panel=new Dashboard(this,window,editor);
        view=panel;
        window.Content=panel;
        var app=window.AppWindow;
        app.SetIcon(Shell.Icon);
        try{app.IsShownInSwitchers=editor && !Testing;}catch(NotImplementedException){}
        var presenter=(OverlappedPresenter)app.Presenter;
        if(!editor){
            presenter.IsResizable=presenter.IsMaximizable=presenter.IsMinimizable=false;
            presenter.SetBorderAndTitleBar(true,false);
            window.Activated+=(_,e)=>{
                if(!Testing && !quitting && e.WindowActivationState==WindowActivationState.Deactivated && !Busy &&
                   !presenter.IsAlwaysOnTop && app.IsVisible && !panel.Profiles.IsDropDownOpen){
                    dismissed=Environment.TickCount64;HideQuick();
                }
            };
        }else{
            if(AppWindowTitleBar.IsCustomizationSupported()){
                window.ExtendsContentIntoTitleBar=true;
                window.SetTitleBar(panel.Brand);
                app.TitleBar.ButtonBackgroundColor=Microsoft.UI.Colors.Transparent;
                app.TitleBar.ButtonInactiveBackgroundColor=Microsoft.UI.Colors.Transparent;
                void FitCaption(){
                    double scale=panel.XamlRoot?.RasterizationScale??1;
                    panel.CaptionRow.Margin=new Thickness(0,0,Math.Max(138,app.TitleBar.RightInset/scale),0);
                }
                panel.Loaded+=(_,_)=>FitCaption();
                panel.SizeChanged+=(_,_)=>FitCaption();
            }
            presenter.PreferredMinimumWidth=890;
            presenter.PreferredMinimumHeight=560;
        }
        app.Closing+=(_,e)=>{
            if(quitting)return;
            e.Cancel=true;
            if(Busy)return;
            if(editor && shell is {HasTray:false})window.DispatcherQueue.TryEnqueue(Quit);
            else if(editor)app.Hide();else HideQuick();
        };
        return window;
    }
    void TrayAction(int id){
        if(Busy && id!=3)return;
        switch(id){
            case 0:
                if(quickWindow.AppWindow.IsVisible)HideQuick();
                else if(Environment.TickCount64-dismissed>300)ShowQuick();
                break;
            case 1:ShowQuick();break;
            case 2:ShowFull();break;
            case 3:TogglePause();break;
            case 4:Quit();break;
            case 5:ShowPreview();break;
        }
    }
    internal void ShowQuick(){
        if(Busy)return;
        if(!quickWindow.AppWindow.IsVisible)Shell.Place(quickWindow,426,466,true,Testing);
        nextInfo=0;
        Reveal(quickWindow,compact);
        OfferPermission(compact);
    }
    static void Reveal(Window window,Dashboard panel){
        if(window.AppWindow.Presenter is OverlappedPresenter {State:OverlappedPresenterState.Minimized} p)p.Restore();
        window.AppWindow.Show(!Testing);
        if(!Testing){window.Activate();Shell.SetForegroundWindow(Handle(window));}
        Dashboard.Rise(panel.Root);
    }
    internal void HideQuick(){
        if(shell is {HasTray:false})ShowFull();
        else quickWindow.AppWindow.Hide();
    }
    internal void ShowFull(bool diag=false){
        if(Busy)return;
        if(compact.Pin.IsChecked!=true)quickWindow.AppWindow.Hide();
        if(!placed){Shell.Place(fullWindow,1110,792,false,Testing);placed=true;}
        if(diag)full.Navigate(4);
        nextInfo=0;
        Reveal(fullWindow,full);
        full.PrepareEditor();
        OfferPermission(full);
    }
    internal readonly InputEvents Events=new();
    bool logging;
    void UpdateLog(bool visible){
        if(logging!=visible){
            logging=visible;
            if(engine!=null)engine.ObserveInput=visible?Events.Push:null;
            if(!visible)Events.Clear(true);
        }
        if(visible)Events.Drain();
    }
    Window? previewWindow;
    InputPreview? preview;
    internal void ShowPreview(){
        if(Busy)return;
        if(previewWindow==null){
            var host=new Window{Title="ControllerHelper · 操作日志"};
            host.AppWindow.SetIcon(Shell.Icon);
            try{host.AppWindow.IsShownInSwitchers=!Testing;}catch(NotImplementedException){}
            if(host.AppWindow.Presenter is OverlappedPresenter p){
                p.PreferredMinimumWidth=520;
                p.PreferredMinimumHeight=400;
            }
            var content=new InputPreview(Events){RequestedTheme=compact.RequestedTheme,IsTabStop=true};
            content.KeyDown+=(_,e)=>{if(e.Key==Windows.System.VirtualKey.Escape)host.Close();};
            host.Content=content;
            host.Closed+=(_,_)=>{
                previewWindow=null;preview=null;
            };
            Shell.Place(host,840,620,false,Testing);
            previewWindow=host;preview=content;
            ApplyAppearance(false);
        }
        if(previewWindow.AppWindow.Presenter is OverlappedPresenter {State:OverlappedPresenterState.Minimized} presenter)presenter.Restore();
        previewWindow.AppWindow.Show(!Testing);
        if(!Testing){previewWindow.Activate();preview!.Focus(FocusState.Programmatic);}
        Tick();
    }
    internal void Quit(){
        if(quitting)return;
        quitting=true;
        updateJob?.Cancel();
        updateRequest?.Dispose();updateRequest=null;
        SaveAppearance();
        if(!Testing)try{Windows.Gaming.UI.GameBar.IsInputRedirectedChanged-=BarChanged;}catch(Exception){}
        timer?.Stop();shell?.Dispose();engine?.Dispose();
        if(dirty)Save();
        previewWindow?.Close();fullWindow?.Close();quickWindow?.Close();
        if(!Testing && mutex!=null)Log.Write("ControllerHelper 退出");
        mutex?.Dispose();Exit();
    }
    internal void SetTheme(bool value,bool save=true){
        dark=value;
        if(preview!=null)preview.RequestedTheme=value?ElementTheme.Dark:ElementTheme.Light;
        foreach(var view in new[]{compact,full}){
            view.RequestedTheme=value?ElementTheme.Dark:ElementTheme.Light;
            if(view==full && fullWindow.ExtendsContentIntoTitleBar){
                var bar=fullWindow.AppWindow.TitleBar;
                bar.ButtonForegroundColor=value?Microsoft.UI.Colors.White:Microsoft.UI.Colors.Black;
                bar.ButtonInactiveForegroundColor=value?Microsoft.UI.Colors.LightGray:Microsoft.UI.Colors.DimGray;
                bar.ButtonHoverBackgroundColor=Windows.UI.Color.FromArgb(24,value?(byte)255:(byte)0,value?(byte)255:(byte)0,value?(byte)255:(byte)0);
                bar.ButtonHoverForegroundColor=bar.ButtonForegroundColor;
            }
            view.ThemeGlyph.Glyph=value?"\uE706":"\uE708";

        }
        ApplyAppearance(save);
        if(save && full.Tab==5)full.BuildEditor();
        if(save && !Testing)try{
            Directory.CreateDirectory(Settings.Folder);
            File.WriteAllText(ThemeFile+".tmp",value?"dark":"light");
            File.Move(ThemeFile+".tmp",ThemeFile,true);
        }catch(Exception e){Log.Write(e.Message);Shell.MessageBox(Handle(quickWindow),"无法保存主题。"+e.Message,"ControllerHelper",48);}
    }
    internal void Reload(int i){
        index=i;
        RefreshLabels();
        Select(i);
    }
    void RefreshLabels(){
        var labels=Config.Profiles.Select(p=>p.Title).ToArray();
        compact.LoadProfiles(labels);full.LoadProfiles(labels);
    }
    internal void RenameProfile(string name){
        name=name.Trim();
        if(Edited.Name==name)return;
        if(name.Length>Profile.MaxNameLength || name.Any(char.IsControl))throw new ArgumentException("方案名称无效");
        Edited.Name=name;
        RefreshLabels();
        RefreshViews();
        // A display-only edit must not restart the output or rebuild the editor.
        QueueSave();
    }
    internal void Select(int i){
        if(i<0 || i>=Config.Profiles.Count)return;
        index=i;
        compact.Sync();full.Sync();full.BuildEditor();
    }
    internal void TogglePause(){
        Paused=!Paused;Apply(true);RefreshViews();
    }
    internal void Mode(OutputMode mode){
        Edited.Mode=mode;Change();
        if(mode==OutputMode.Keyboard)full.Navigate(0);
        else if(full.Tab<4)full.BuildEditor();
    }
    internal void RefreshViews(){compact.Sync();full.Sync();}
    void QueueSave(){
        dirty=true;saveAt=Environment.TickCount64+350;full.Saved.Text="正在保存…";
    }
    internal void Change(){
        QueueSave();Apply(true);RefreshViews();
    }
    void Save(){
        try{
            if(!Testing)Config.Save(Settings.FileName);
            dirty=false;saveError="";full.Saved.Text="已保存";
        }catch(Exception e){full.Saved.Text="未保存";saveError="保存失败 · "+e.Message;saveAt=Environment.TickCount64+3000;}
    }
    void BarChanged(object? sender,object? args){
        // Switch the mapping immediately, including when the game keeps focus.
        if(engine!=null)engine.GameBarFocused=BarInput();
        Interlocked.Exchange(ref nextFocus,0);
    }
    static bool BarInput(){
        try{return Windows.Gaming.UI.GameBar.IsInputRedirected;}
        catch(Exception){return false;}
    }
    void Apply(bool force=false){
        var p=Config.Resolve(focused,active,RunningPath);
        if(!force && p==active)return;
        if(engine!=null)engine.Desired=p.Effective(Manage,Paused,Triggers);
        active=p;
    }
    static bool RunningPath(string path){
        var ps=Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path));
        try{
            foreach(var proc in ps)try{
                if(string.Equals(Native.ImagePath(proc.Id),path,StringComparison.OrdinalIgnoreCase))return true;
            }catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}
            return false;
        }finally{foreach(var proc in ps)proc.Dispose();}
    }
    static bool Running(string name){
        var procs=Process.GetProcessesByName(name);
        foreach(var proc in procs)proc.Dispose();
        return procs.Length>0;
    }
    bool infoQuerying;
    async void RefreshDiagnosticsAsync(bool xbox,bool needAudio){
        if(infoQuerying)return;
        infoQuerying=true;
        try{
            var (nextConflict,nextAudio)=await System.Threading.Tasks.Task.Run(()=>{
                int count=Native.Count();
                string c=count>(xbox?1:0)?"有其他 XInput 手柄，请留意玩家顺序。":
                    Running("DSX") || Running("DS4Windows")?"其他映射软件正在运行，可能出现重复输入。":"";
                string? a=null;
                if(needAudio){
                    try{a=$"XInput 在线设备    {count} / 4\n手柄音频    {AudioScope.Describe()}";}
                    catch{a="无法读取音频设备";}
                }
                return (c,a);
            });
            conflict=nextConflict;
            if(nextAudio!=null)Audio=nextAudio;
        }catch(Exception e){if(!Testing)Log.Write(e.Message);}
        finally{infoQuerying=false;}
    }
    internal void RefreshInfo()=>nextInfo=0;
    (string Model,bool? Bluetooth,bool Released,OutputMode Mode,bool Managed,bool Paused,OutputMode? Requested,bool Warn)? lastReport;
    internal void Tick(){
        if(!Busy && updateRequest?.WaitOne(0)==true){
            updateRequest.Reset();
            if(autoHandoff){
                Observe(Native.Foreground());Apply();
                if(!Automatic || !Idle()){Log.Write("操作已恢复，取消自动更新");return;}
            }
            if(dirty)Save();
            if(dirty){Log.Write("未能保存配置，取消更新");return;}
            if(Paused && EventWaitHandle.TryOpenExisting(@"Local\ControllerHelper.Paused."+Environment.ProcessId,out var ack))
                using(ack)ack.Set();
            Quit();
            return;
        }
        long now=Environment.TickCount64;
        if(themeDue>0 && now>=themeDue)SaveAppearance();
        if(dirty && now>=saveAt)Save();
        bool opening=engine!=null && Interlocked.Read(ref engine.GuideUntil)>now;
        if(now>=Interlocked.Read(ref nextFocus) || opening || engine?.GameBarFocused==true){
            bool due=now>=Interlocked.Read(ref nextFocus);
            if(due)Interlocked.Exchange(ref nextFocus,now+220);
            string before=focused;
            if(!Testing){
                string path=Native.Foreground();
                bool bar=Settings.IsOverlay(path) || BarInput();
                if(engine!=null)engine.GameBarFocused=bar;
                // The shell can briefly take foreground while the overlay opens.
                Observe(bar || (opening && (path=="" || Path.GetFileName(path).Equals("ShellExperienceHost.exe",StringComparison.OrdinalIgnoreCase)))?"GameBar.exe":path);
            }
            if(due || before!=focused)Apply();
        }
        var s=engine?.Current??(Testing?Demo:new Status());
        bool quick=quickWindow.AppWindow.IsVisible,advanced=fullWindow.AppWindow.IsVisible;
        bool history=previewWindow?.AppWindow.IsVisible==true;
        bool visible=quick || advanced || history;
        if(now>=nextInfo){
            if(!Testing && visible)_=RefreshPalette();
            nextInfo=now+3000;
            if(!Testing){
                if(engine!=null)engine.UseGameBarShortcut=GuideSwitch.SystemEnabled()==false;
                if(visible){
                    bool diagTab=advanced && full.Tab==4;
                    if(diagTab)full.RefreshComponents();
                    RefreshDiagnosticsAsync(s.Xbox,diagTab);
                }
            }
        }
        if(!Testing){
            var current=(s.Model,s.Raw?.BT,s.Released,s.Mode,s.Managed,Paused,active?.Mode,s.Warning.Length>0);
            if(current!=lastReport){
                lastReport=current;
                Log.Write($"设备={s.Model} 连接={(s.Raw==null?"无":s.Raw.Value.BT?"蓝牙":"USB")} 方案={active?.Mode} 输出={(s.Released?"直连":s.Mode==OutputMode.Direct?"未就绪":s.Mode.ToString())} 接管={s.Managed} 暂停={Paused} {s.Warning}");
            }
        }
        string trayState=Paused?"Paused":s.Released?"Direct":
            s.Raw==null || s.Mode==OutputMode.Direct?"Waiting":s.Mode switch{
                OutputMode.XInput=>"XInput",OutputMode.DS4=>"DS4",OutputMode.DS5=>"DS5",
                OutputMode.DSE=>"DSE",OutputMode.Keyboard=>"Keyboard",_=>"Waiting"
            };
        if(trayState is not ("Paused" or "Direct" or "Waiting")){
            trayState=(s.Model=="DualSense Edge"?"DSE-":"DS5-")+trayState;
        }
        shell?.SetTrayIcon(trayState);
        shell?.Tip("ControllerHelper · "+(Paused?"已暂停":s.Note));
        UpdateLog(advanced || history);
        if(!Testing)ScheduleUpdates(now);
        if(!visible)return;
        string alert=saveError!=""?saveError:s.Warning!=""?s.Warning:s.Released?"":conflict;
        if(quick)compact.Render(s,alert);
        if(advanced)full.Render(s,alert);
        if(history)preview?.Drain();
    }
}