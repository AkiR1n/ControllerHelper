using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Hosting;
using Windows.System;
using Microsoft.Windows.Storage.Pickers;
using Windows.UI;


namespace ControllerHelper;

public sealed partial class Dashboard : UserControl
{
    readonly App app;
    readonly Window window;
    readonly bool editor;
    bool syncing;
    bool preferences;
    bool navigating;
    internal bool EditorPending {get;private set;}
    internal void PrepareEditor(){
        if(EditorPending)BuildEditor();
    }
    internal int Tab=>preferences?SettingsTabs.Items.IndexOf(SettingsTabs.SelectedItem) switch{1=>7,2=>8,3=>4,4=>6,_=>5}:Math.Max(0,Tabs.Items.IndexOf(Tabs.SelectedItem));
    internal void Navigate(int tab){
        navigating=true;
        preferences=tab>=4;
        Tabs.Visibility=preferences?Visibility.Collapsed:Visibility.Visible;
        PrefNav.Visibility=preferences?Visibility.Visible:Visibility.Collapsed;
        if(preferences)SettingsTabs.SelectedItem=SettingsTabs.Items[tab==7?1:tab==8?2:tab==4?3:tab==6?4:0];
        else Tabs.SelectedItem=Tabs.Items[tab];
        navigating=false;
        BuildEditor();
    }
    void Heading(){
        ProfileTitle.Text=preferences?"软件设置":Edited.Title;
        ProfilePath.Text=preferences?"ControllerHelper":app.index==0?"没有匹配的应用时使用此方案":Edited.Exe;
    }
    Profile Edited=>app.Edited;
    internal Slider? motor;
    internal Dashboard(App owner,Window host,bool large){
        app=owner;window=host;editor=large;
        InitializeComponent();
        Activity.Setup(editor);
        ExpandGlyph.Tapped+=(_,_)=>app.ShowPreview();
        ConnectLight();
        if(editor){
            PanelName.Text="完整面板";
            WidthLeft.Width=new(322);WidthRight.Width=new(1,GridUnitType.Star);
            Pin.Visibility=Hide.Visibility=Full.Visibility=Diagnostic.Visibility=Motor.Visibility=Visibility.Collapsed;
            Hotkey.Visibility=Quick.Visibility=Remove.Visibility=Editor.Visibility=Visibility.Visible;
            Tabs.SelectedItem=Tabs.Items[0];
            Tabs.SelectionChanged+=(_,_)=>{if(!navigating && !preferences)BuildEditor();};
            SettingsTabs.SelectionChanged+=(_,_)=>{if(!navigating && preferences)BuildEditor();};
            ReturnToGame.Click+=(_,_)=>Navigate(Math.Max(0,Tabs.Items.IndexOf(Tabs.SelectedItem)));
        }else{
            Root.ColumnSpacing=0;
            Columns.ColumnSpacing=0;
            Brand.PointerPressed+=(_,e)=>{
                if(!e.GetCurrentPoint(Brand).Properties.IsLeftButtonPressed)return;
                Shell.ReleaseCapture();Shell.SendMessage(App.Handle(window),0xA1,2,0);e.Handled=true;
            };
            KeyDown+=(_,e)=>{if(e.Key==VirtualKey.Escape && !Profiles.IsDropDownOpen && !app.Busy)app.HideQuick();};
        }
        Loaded+=(_,_)=>Rise(Root);
        Art.Click+=(_,_)=>app.ShowPreview();
        Theme.Click+=async (_,_)=>{app.Look.FollowSystem=false;await app.SwitchTheme(RequestedTheme!=ElementTheme.Dark);};
        Hide.Click+=(_,_)=>app.HideQuick();
        Quit.Click+=(_,_)=>app.Quit();
        Quick.Click+=(_,_)=>app.ShowQuick();
        Full.Click+=(_,_)=>{app.full.Navigate(0);app.ShowFull();};
        Preferences.Click+=(_,_)=>{app.full.Navigate(5);app.ShowFull();};
        Diagnostic.Click+=(_,_)=>app.ShowFull(true);
        Retry.Click+=(_,_)=>{if(app.engine!=null)app.engine.Restart=true;app.RefreshInfo();};
        Pin.Click+=(_,_)=>((OverlappedPresenter)window.AppWindow.Presenter).IsAlwaysOnTop=Pin.IsChecked==true;
        Direct.Click+=(_,_)=>app.Mode(OutputMode.Direct);
        KeysMode.Click+=(_,_)=>app.Mode(OutputMode.Keyboard);
        Xbox.Click+=(_,_)=>app.Mode(OutputMode.XInput);
        DS4.Click+=(_,_)=>app.Mode(OutputMode.DS4);
        DS5.Click+=(_,_)=>app.Mode(OutputMode.DS5);
        DSE.Click+=(_,_)=>app.Mode(OutputMode.DSE);
        Pause.Click+=(_,_)=>app.TogglePause();
        Lifetime.SelectionChanged+=(_,_)=>{
            if(!syncing && app.index>0 && Lifetime.SelectedIndex>=0){
                Edited.WhileRunning=Lifetime.SelectedIndex==1;app.Change();
            }
        };
        Auto.Toggled+=(_,_)=>{if(!syncing && app.Config.Auto!=Auto.IsOn){app.Config.Auto=Auto.IsOn;app.Change();}};
        Rumble.ValueChanged+=(_,e)=>{if(!syncing && Edited.Rumble!=(int)e.NewValue){Edited.Rumble=(int)e.NewValue;app.Change();}};
        Profiles.SelectionChanged+=(_,_)=>{if(!syncing && Profiles.SelectedIndex!=app.index)app.Select(Profiles.SelectedIndex);};
        Bind.Click+=async (_,_)=>await Guard(Pick);
        RecentApp.Click+=async (_,_)=>await Guard(Pick);
        Remove.Click+=async (_,_)=>await Guard(async ()=>{
            if(app.index==0 || !await Confirm("解除绑定","删除 "+Edited.Title+" 的应用方案？"))return;
            app.Config.Profiles.RemoveAt(app.index);app.Reload(0);app.Change();
        });
        Reset.Click+=async (_,_)=>await Guard(async ()=>{
            if(!await Confirm("恢复默认","保留输出模式和绑定，恢复当前方案的所有参数？"))return;
            app.Config.Profiles[app.index]=new(){Exe=Edited.Exe,Mode=Edited.Mode,WhileRunning=Edited.WhileRunning};
            app.Reload(app.index);app.Change();
        });
        Import.Click+=async (_,_)=>await Guard(async ()=>{
            var file=await Open(".json");
            if(file==null)return;
            var imported=Settings.Load(file);
            if(!await Confirm("替换所有方案","导入可能启用键盘、鼠标、反馈及音频控制。导入后会暂停，恢复后生效。"))return;
            app.Config=imported;app.Paused=true;app.Reload(0);app.Change();
        });
        Export.Click+=async (_,_)=>await Guard(async ()=>{
            var picker=new FileSavePicker(window.AppWindow.Id){SuggestedFileName="ControllerHelper"};
            picker.FileTypeChoices.Add("配置文件",new[]{".json"});
            var file=await picker.PickSaveFileAsync();
            if(file!=null)app.Config.Save(file.Path);
        });
    }
    internal static void Rise(FrameworkElement view){
        if(!view.IsLoaded || !new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)return;
        var visual=ElementCompositionPreview.GetElementVisual(view);
        var anim=visual.Compositor.CreateScalarKeyFrameAnimation();
        anim.InsertKeyFrame(0,.32f);anim.InsertKeyFrame(1,1);
        anim.Duration=TimeSpan.FromMilliseconds(170);
        visual.StartAnimation("Opacity",anim);
        var slide=visual.Compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0,new Vector3(0,7,0));slide.InsertKeyFrame(1,Vector3.Zero);
        slide.Duration=TimeSpan.FromMilliseconds(190);
        ElementCompositionPreview.SetIsTranslationEnabled(view,true);
        visual.StartAnimation("Translation",slide);
    }
    async Task Guard(Func<Task> action){
        if(app.Busy)return;
        app.Busy=true;
        var other=editor?app.compact:app.full;
        other.IsEnabled=false;
        try{await action();}
        catch(Exception e){Shell.MessageBox(App.Handle(window),e.Message,"ControllerHelper",48);}
        finally{other.IsEnabled=true;app.Busy=false;}
    }
    internal FileOpenPicker CreatePicker(params string[] extensions){
        var picker=new FileOpenPicker(window.AppWindow.Id);
        foreach(var ext in extensions)picker.FileTypeFilter.Add(ext);
        return picker;
    }
    async Task<string?> Open(params string[] extensions)=>
        (await CreatePicker(extensions).PickSingleFileAsync())?.Path;
    async Task<bool> Confirm(string heading,string message){
        var dialog=new ContentDialog{XamlRoot=XamlRoot,RequestedTheme=RequestedTheme,Title=heading,Content=message,
            PrimaryButtonText="确认",CloseButtonText="取消",DefaultButton=ContentDialogButton.Close};
        return await dialog.ShowAsync()==ContentDialogResult.Primary;
    }
    async Task Pick(){
        var picker=new GamePicker(app.Config,app.Recent){XamlRoot=XamlRoot,RequestedTheme=RequestedTheme};
        var result=await picker.ShowAsync();
        var path=picker.Accepted?picker.SelectedPath:result switch{ContentDialogResult.Primary=>picker.SelectedPath,ContentDialogResult.Secondary=>await Open(".exe"),_=>null};
        if(string.IsNullOrEmpty(path))return;
        app.Reload(app.Config.Bind(path));app.Change();
    }
    internal void LoadProfiles(string[] titles){
        syncing=true;Profiles.ItemsSource=titles;syncing=false;
    }
    Button[] OutputButtons=>[Direct,Xbox,DS4,DS5,DSE,KeysMode];
    int lastMode=-1;
    internal void Sync(){
        syncing=true;
        Profiles.SelectedIndex=app.index;
        Auto.IsOn=app.Config.Auto;
        Rumble.Value=Edited.Rumble;
        if(motor!=null)motor.Value=Edited.Rumble;
        Level.Text=Edited.Rumble+"%";
        Remove.IsEnabled=app.index>0;
        Heading();
        ToolTipService.SetToolTip(Profiles,app.index==0?"全局默认":Edited.Exe);
        Lifetime.Visibility=app.index>0?Visibility.Visible:Visibility.Collapsed;
        Lifetime.SelectedIndex=(Edited.WhileRunning??app.Config.KeepRunning)?1:0;
        Rumble.IsEnabled=Edited.Virtual;
        Pause.Content=app.Paused?"恢复":"暂停";
        var mode=(int)Edited.Mode;
        if(mode!=lastMode){
            Button[] buttons=OutputButtons;
            for(int i=0;i<buttons.Length;i++)buttons[i].Style=(Style)Application.Current.Resources[i==mode?"AccentButtonStyle":"DefaultButtonStyle"];
            Rise(buttons[mode]);lastMode=mode;ApplyAccent();
        }
        syncing=false;
    }
    internal OperationLog Journal=>Activity;
    internal Button QuickButton=>Quick;
    string? lastFocus,lastState;
    internal void Render(Status s,string warning){
        Activity.Render(app.Events,s);
        Model.Text=s.Released?(app.Paused?"已暂停":"原生直连"):s.Model==""?"等待手柄":s.Model;
        string current=s.Released?(app.Paused?"已暂停":"直连"):s.Raw==null?"未连接":s.Note;
        State.Text=current;
        if(managedState!=null)managedState.Text=!app.Manage?"已关闭":s.Released?"已释放   ·   "+current:
            s.Mode==OutputMode.Keyboard?"键盘模式   ·   不隐藏实体手柄":s.Managed?"已接管   ·   "+s.Mode:s.Raw==null?s.Note:s.Warning==""?"等待接管":"未接管   ·   "+s.Warning;
        if(current!=lastState){
            lastState=current;
            StatusDot.Fill=new SolidColorBrush(app.Paused?Color.FromArgb(255,220,147,18):
                s.Raw==null && !s.Released?Color.FromArgb(255,142,149,162):Color.FromArgb(255,27,178,123));
        }
        string status=current+"   ·   "+(app.active?.Title??"全局默认");
        if(status!=Active.Text){
            Active.Text=status;
            ToolTipService.SetToolTip(Active,"生效方案   "+status);
        }
        string focus=app.Recent==""?"选择正在运行的应用":
            (app.RecentIsForeground?"前台   ":"最近前台   ")+Path.GetFileName(app.Recent);
        if(focus!=lastFocus){
            lastFocus=FocusText.Text=focus;
            ToolTipService.SetToolTip(RecentApp,app.Recent==""?"查看运行中的程序":app.Recent);
        }
        Warning.Text=warning!=""?warning:s.Raw==null && !s.Released?s.Note:app.index>0 && !app.Config.Auto?"自动切换已关，使用全局方案。":"";
        if(s.Raw is Frame f){
            Connection.Text=(f.BT?"蓝牙":"USB")+"   ·   "+s.Rate+" Hz"+(f.Battery>=0?"   ·   "+(f.Charging?"充电 ":"")+f.Battery+"%":"");
            if(!editor)return;
            if(Tab==4 && readings!=null){
                var o=s.Mapped;
                readings.Text=$"原始摇杆   {f.LX}, {f.LY}   /   {f.RX}, {f.RY}\n陀螺仪   {f.Pitch}, {f.Yaw}\n映射摇杆   {o.LX}, {o.LY}   /   {o.RX}, {o.RY}\n按键   0x{o.Buttons:X4}      LT / RT   {o.LT} / {o.RT}";
            }
        }else{
            Connection.Text=s.Released?"软件已释放手柄":"通过 USB 或蓝牙连接";
            if(readings!=null)readings.Text=s.Released?"已停止采集":"等待输入";
        }
        if(diag!=null)diag.Text=$"{app.Audio}\n实体手柄    {s.Note}\n当前方案    {s.Name}\n{s.Warning}".Trim();
    }
}