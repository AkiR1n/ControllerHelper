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
    internal int Tab=>preferences?SettingsTabs.Items.IndexOf(SettingsTabs.SelectedItem) switch{1=>5,2=>8,3=>4,4=>6,_=>7}:Math.Max(0,Tabs.Items.IndexOf(Tabs.SelectedItem));
    internal void Navigate(int tab){
        navigating=true;
        preferences=tab>=4;
        DeviceScroll.Visibility=preferences?Visibility.Collapsed:Visibility.Visible;
        Grid.SetColumn(Editor,preferences?0:1);
        Grid.SetColumnSpan(Editor,preferences?2:1);
        BackToProfile.Visibility=preferences?Visibility.Visible:Visibility.Collapsed;
        BackToProfile.KeyboardAccelerators[0].IsEnabled=preferences;
        Rename.Visibility=ProfilePath.Visibility=preferences?Visibility.Collapsed:Visibility.Visible;
        Tabs.Visibility=preferences?Visibility.Collapsed:Visibility.Visible;
        SettingsTabs.Visibility=preferences?Visibility.Visible:Visibility.Collapsed;
        Describe(Preferences,preferences?"返回方案":"软件设置");
        Preferences.Style=(Style)Application.Current.Resources[preferences?"AccentButtonStyle":"SubtleButtonStyle"];
        if(preferences)SettingsTabs.SelectedItem=SettingsTabs.Items[tab==5?1:tab==8?2:tab==4?3:tab==6?4:0];
        else Tabs.SelectedItem=Tabs.Items[tab];
        navigating=false;
        BuildEditor();
    }
    void Heading(){
        ProfileTitle.Text=preferences?"软件设置":Edited.Title;
        string path=app.index==0?"没有匹配的游戏时使用此方案":Edited.Exe;
        if(path!=ProfilePath.Text){
            ProfilePath.Text=path;
            ToolTipService.SetToolTip(ProfilePath,path);
        }
    }
    Profile Edited=>app.Edited;
    internal Slider? motor;
    internal Dashboard(App owner,Window host,bool large){
        app=owner;window=host;editor=large;
        InitializeComponent();
        if(editor)Activity.Setup();
        LogButton.Click+=(_,_)=>app.ShowPreview();
        BackToProfile.KeyboardAccelerators[0].IsEnabled=false;
        BackToProfile.Click+=(_,_)=>{
            if(!preferences || app.Busy)return;
            Navigate(Math.Max(0,Tabs.Items.IndexOf(Tabs.SelectedItem)));
            Tabs.SelectedItem?.Focus(FocusState.Programmatic);
        };
        ConnectLight();
        if(editor){
            PanelName.Text="完整面板";
            WidthLeft.Width=new(322);WidthRight.Width=new(1,GridUnitType.Star);
            Pin.Visibility=Hide.Visibility=Full.Visibility=Diagnostic.Visibility=Motor.Visibility=Visibility.Collapsed;
            Quick.Visibility=Editor.Visibility=Visibility.Visible;
            LogLabel.Visibility=Visibility.Collapsed;
            DeviceScroll.SizeChanged+=(_,_)=>FitJournal();
            DeviceStack.SizeChanged+=(_,_)=>FitJournal();
            Tabs.SelectedItem=Tabs.Items[0];
            Tabs.SelectionChanged+=(_,_)=>{if(!navigating && !preferences)BuildEditor();};
            SettingsTabs.SelectionChanged+=(_,_)=>{if(!navigating && preferences)BuildEditor();};
        }else{
            JournalDivider.Visibility=Art.Visibility=MoreModes.Visibility=AutoOptions.Visibility=RecentApp.Visibility=Visibility.Collapsed;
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
        void FitStatus(){
            double side=Math.Max(Tools.ActualWidth,FooterActions.ActualWidth)+8;
            StatusGroup.MaxWidth=Math.Max(0,FooterRow.ActualWidth-2*side);
        }
        FooterRow.SizeChanged+=(_,_)=>FitStatus();
        FooterActions.SizeChanged+=(_,_)=>FitStatus();
        Tools.SizeChanged+=(_,_)=>FitStatus();
        Preferences.Click+=(_,_)=>{
            if(app.Busy)return;
            var target=app.full;
            if(target.preferences && app.fullWindow.AppWindow.IsVisible)
                target.Navigate(Math.Max(0,target.Tabs.Items.IndexOf(target.Tabs.SelectedItem)));
            else target.Navigate(7);
            if(!editor)app.ShowFull();
        };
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
        Rename.Click+=async (_,_)=>await Guard(RenameCurrent);
        Bind.Click+=async (_,_)=>await Guard(Pick);
        RecentApp.Click+=async (_,_)=>await Guard(Pick);
        Remove.Click+=async (_,_)=>await Guard(async ()=>{
            if(app.index==0 || !await Confirm("解除绑定","删除 "+Edited.Title+" 的应用方案？"))return;
            app.Config.Profiles.RemoveAt(app.index);app.Reload(0);app.Change();
        });
        Reset.Click+=async (_,_)=>await Guard(async ()=>{
            if(!await Confirm("恢复默认","保留名称、输出模式和绑定，恢复当前方案的所有参数？"))return;
            app.Config.Profiles[app.index]=new(){Exe=Edited.Exe,Name=Edited.Name,Mode=Edited.Mode,WhileRunning=Edited.WhileRunning};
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
    static readonly Windows.UI.ViewManagement.UISettings UiSettings=new();
    internal static void Rise(FrameworkElement view){
        if(!view.IsLoaded || !UiSettings.AnimationsEnabled)return;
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
    internal ContentDialog RenameDialog(out TextBox input){
        var field=input=new TextBox{Header="方案名称",Text=Edited.Name,PlaceholderText=Edited.DefaultTitle,
            MaxLength=Profile.MaxNameLength,AcceptsReturn=false};
        var content=new StackPanel{Spacing=8};
        content.Children.Add(field);
        Hint(content,"留空恢复为「"+Edited.DefaultTitle+"」。");
        var dialog=new ContentDialog{XamlRoot=XamlRoot,RequestedTheme=RequestedTheme,Title="重命名方案",
            Content=content,PrimaryButtonText="保存",CloseButtonText="取消",DefaultButton=ContentDialogButton.Primary};
        dialog.Opened+=(_,_)=>{field.Focus(FocusState.Programmatic);field.SelectAll();};
        return dialog;
    }
    async Task RenameCurrent(){
        var dialog=RenameDialog(out var field);
        if(await dialog.ShowAsync()==ContentDialogResult.Primary)app.RenameProfile(field.Text);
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
    Button[] OutputButtons=>[Direct,Xbox,MoreModes];
    int lastMode=-1;
    internal void Sync(){
        syncing=true;
        Profiles.SelectedIndex=app.index;
        Auto.IsOn=app.Config.Auto;
        Rumble.Value=Edited.Rumble;
        if(motor!=null)motor.Value=Edited.Rumble;
        Level.Text=Edited.Rumble+"%";
        Remove.Visibility=editor && app.index>0?Visibility.Visible:Visibility.Collapsed;
        Heading();
        ToolTipService.SetToolTip(Profiles,Edited.Name==""?(app.index==0?"全局默认":Edited.Exe):
            Edited.Title+"\n"+(app.index==0?"全局默认":Edited.Exe));
        Lifetime.Visibility=editor && app.index>0?Visibility.Visible:Visibility.Collapsed;
        Lifetime.SelectedIndex=(Edited.WhileRunning??app.Config.KeepRunning)?1:0;
        Rumble.IsEnabled=Edited.Virtual;
        Pause.Content=app.Paused?"恢复":"暂停";
        int mode=Edited.Mode switch{OutputMode.Direct=>0,OutputMode.XInput=>1,_=>2};
        MoreModes.Content=mode==2?"✓ "+Edited.ModeName:"其他";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(MoreModes,mode==2?"已选中":"");
        if(mode!=lastMode){
            Button[] buttons=OutputButtons;
            for(int i=0;i<buttons.Length;i++)buttons[i].Style=(Style)Application.Current.Resources[i==mode?"AccentButtonStyle":"DefaultButtonStyle"];
            XboxMark.Visibility=mode==1?Visibility.Visible:Visibility.Collapsed;
            DirectMark.Visibility=mode==0?Visibility.Visible:Visibility.Collapsed;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(Xbox,mode==1?"已选中":"");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(Direct,mode==0?"已选中":"");
            if(buttons[mode].Visibility==Visibility.Visible)Rise(buttons[mode]);
            lastMode=mode;ApplyAccent();
        }
        syncing=false;
    }
    // Reserve space for the selected profile and any warning before growing the journal.
    void FitJournal(){
        if(DeviceScroll.ActualHeight<=0 || DeviceStack.DesiredSize.Height<=0 || preferences)return;
        // A ScrollViewer can arrange its content to fill the viewport even if it needs less space.
        double space=DeviceScroll.ActualHeight-DeviceStack.DesiredSize.Height+Activity.RowsHeight;
        Activity.Fit(Math.Clamp((int)((space-4)/OperationLog.RowHeight),2,6),app.Events);
    }
    internal OperationLog Journal=>Activity;
    internal Button QuickButton=>Quick;
    string? lastFocus,lastState;
    internal bool OutputReady {get;private set;}
    // Read the live output, independently of the scheme being edited.
    void ShowState(Status s,string current){
        bool ready=!app.Paused && !s.Released && s.Raw!=null && s.Mode!=OutputMode.Direct && s.Note!="键盘 · 等待前台";
        if(current==lastState && OutputReady==ready)return;
        lastState=current;
        OutputReady=ready;
        State.Text=current=="XInput · 已连接"?"Xbox 已连接":current;
        ToolTipService.SetToolTip(State,current);
        StatusDot.Fill=new SolidColorBrush(app.Paused?Color.FromArgb(255,215,146,15):
            ready?Color.FromArgb(255,21,165,105):Color.FromArgb(255,133,143,157));
    }
    string footerState="",footerProfile="";
    internal void Render(Status s,string warning){
        if(editor && !preferences)Activity.Render(app.Events,s);
        AxisView?.Render(s.Released || app.Paused?null:s.Raw);
        Model.Text=app.Paused?"已暂停":s.Released?"原生直连":s.Model==""?"等待手柄":s.Model;
        string current=app.Paused?"已暂停":s.Released?"直连":s.Raw==null?"未连接":
            s.Mode==OutputMode.Direct?"转换未就绪":s.Note;
        ShowState(s,current);
        if(managedState!=null)managedState.Text=!app.Manage?"已关闭":s.Released?"已释放   ·   "+current:
            s.Mode==OutputMode.Keyboard?"键盘模式   ·   不隐藏实体手柄":s.Managed?"已接管   ·   "+s.Mode:s.Raw==null?s.Note:s.Warning==""?"等待接管":"未接管   ·   "+s.Warning;
        string profile=app.active?.Title??"全局默认";
        if(current!=footerState || profile!=footerProfile){
            footerState=current;footerProfile=profile;
            int split=editor?-1:current.IndexOf(" · ",StringComparison.Ordinal);
            Active.Text=(split<0?current:current[..split])+" · "+profile;
            ToolTipService.SetToolTip(Active,current+" · "+profile);
        }
        string focus=!editor?"":app.Recent==""?"选择正在运行的应用":
            (app.RecentIsForeground?"前台   ":"最近前台   ")+Path.GetFileName(app.Recent);
        if(editor && focus!=lastFocus){
            lastFocus=FocusText.Text=focus;
            ToolTipService.SetToolTip(RecentApp,app.Recent==""?"查看运行中的程序":app.Recent);
        }
        bool waiting=s.Raw==null && !s.Released && !app.Paused;
        bool problem=warning!="" || waiting && s.Note is not ("等待 DualSense 接入" or "正在扫描 USB 与蓝牙…");
        string message=warning!=""?warning:waiting && problem?s.Note:
            app.index>0 && !app.Config.Auto?"自动切换已关闭，当前使用全局方案。":
            !editor && lastMode==2?"此方案使用"+Edited.ModeName+"，可在完整面板中更改。":"";
        if(Notice.Message!=message)Notice.Message=message;
        Notice.Severity=problem?InfoBarSeverity.Warning:InfoBarSeverity.Informational;
        if(Notice.IsOpen!=(message!="")){
            Notice.Visibility=message!=""?Visibility.Visible:Visibility.Collapsed;
            Notice.IsOpen=message!="";
            if(!editor){
                // Keep the profile picker visible with a one-line alert, without shrinking touch targets.
                DeviceStack.Spacing=Notice.IsOpen?6:8;
                foreach(var card in new[]{DeviceCard,OutputCard,ProfileCard}){
                    if(Notice.IsOpen)card.Padding=new Thickness(15,6,15,6);
                    else card.ClearValue(Border.PaddingProperty);
                }
            }
        }
        if(!app.Paused && !s.Released && s.Raw is Frame f){
            Connection.Text=(f.BT?"蓝牙":"USB")+(s.Rate>0?"  ·  "+s.Rate+" Hz":"")+(f.Battery>=0?"  ·  "+(f.Charging?"充电 ":"")+f.Battery+"%":"");
            if(!editor)return;
            if(Tab==4 && readings!=null){
                var o=s.Mapped;
                readings.Text=$"原始摇杆   {f.LX}, {f.LY}   /   {f.RX}, {f.RY}\n陀螺仪   {f.Pitch}, {f.Yaw}\n映射摇杆   {o.LX}, {o.LY}   /   {o.RX}, {o.RY}\n按键   0x{o.Buttons:X4}      LT / RT   {o.LT} / {o.RT}";
            }
        }else{
            Connection.Text=app.Paused?"恢复后继续转换":s.Released?"由游戏直接读取手柄":"通过 USB 或蓝牙连接";
            if(readings!=null)readings.Text=s.Released?"已停止采集":"等待输入";
        }
        if(diag!=null)diag.Text=$"{app.Audio}\n实体手柄    {s.Note}\n当前方案    {s.Name}\n{s.Warning}".Trim();
    }
}