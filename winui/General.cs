using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Win32;

namespace ControllerHelper;

internal readonly record struct Shortcut(uint Modifiers,uint Key)
{
    internal const int Count=5;
    internal static readonly string[] Labels=["暂停 / 恢复","打开主面板","软件设置","操作日志","轮盘浮窗"];
    internal static readonly uint[] Masks=[3,6,5,7,2,1,4];
    internal static readonly uint[] Keys=Enumerable.Range(112,12).Concat(Enumerable.Range(65,26))
        .Concat(Enumerable.Range(48,10)).Select(n=>(uint)n).ToArray();
    internal static string KeyName(uint key)=>key>=112?"F"+(key-111):((char)key).ToString();
    internal static string ModifierName(uint mask)=>string.Join(" + ",new[]{"Ctrl","Alt","Shift"}
        .Where((_,i)=>(mask & (i==0?2:i==1?1:4))!=0));
    internal bool Valid=>this==default || Masks.Contains(Modifiers) && Keys.Contains(Key)
        && !(Modifiers==4 && Key<112) && !(Modifiers==1 && Key==115);
    public override string ToString()=>this==default?"未设置":ModifierName(Modifiers)+" + "+KeyName(Key);
}

internal sealed record GeneralOptions
{
    public bool Silent {get;init;}
    public bool HudEnabled {get;init;}=true;
    public bool TrayScroll {get;init;}=true;
    public RadialTrigger RadialTrigger {get;init;}=RadialTrigger.PsOptions;
    public Shortcut[] Bindings {get;init;}=[new(3,123),default,default,default,default];
    internal static GeneralOptions Parse(string json){
        var prefs=JsonSerializer.Deserialize<GeneralOptions>(json)??throw new InvalidDataException();
        var bindings=prefs.Bindings;
        if(bindings is {Length:4})bindings=[..bindings,default];
        if(bindings is not {Length:Shortcut.Count} || bindings.Any(k=>!k.Valid) ||
            bindings.Where(k=>k!=default).GroupBy(k=>k).Any(group=>group.Count()>1))
            throw new InvalidDataException();
        if(!Enum.IsDefined(prefs.RadialTrigger))throw new InvalidDataException();
        return prefs with{Bindings=bindings};
    }
}

public partial class App
{
    internal GeneralOptions General {get;private set;}=new();
    internal bool StartAtLogin {get;private set;}
    internal bool LoginAvailable=>Installed || Testing;
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string LoginName="ControllerHelper";
    internal static string LoginCommand(string path)=>"\""+path+"\" --login";
    static string GeneralFile=>Path.Combine(Settings.Folder,"general.json");
    internal static bool StartInTray(string mode,bool silent,bool forced)=>
        forced || (mode is "" or "--login" && silent);

    void LoadGeneral(){
        try{if(File.Exists(GeneralFile))General=GeneralOptions.Parse(File.ReadAllText(GeneralFile));}
        catch(Exception ex){Log.Write("通用设置："+ex.GetType().Name);}
        if(!Installed)return;
        try{
            using var run=Registry.CurrentUser.OpenSubKey(RunKey);
            StartAtLogin=string.Equals(run?.GetValue(LoginName) as string,LoginCommand(Environment.ProcessPath!),StringComparison.OrdinalIgnoreCase);
        }catch(Exception ex){Log.Write("登录启动："+ex.GetType().Name);}
    }
    internal void SetLogin(bool enable){
        if(!Testing){
            if(!Installed)throw new InvalidOperationException("请先安装 ControllerHelper。");
            using var run=Registry.CurrentUser.CreateSubKey(RunKey);
            string command=LoginCommand(Environment.ProcessPath!);
            if(run.GetValue(LoginName) is object existing && !string.Equals(existing as string,command,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("同名启动项指向其他程序，未更改。");
            if(enable)run.SetValue(LoginName,command,RegistryValueKind.String);
            else run.DeleteValue(LoginName,false);
        }
        StartAtLogin=enable;
    }
    internal void SaveGeneral(GeneralOptions next){
        if(!Testing){
            Directory.CreateDirectory(Settings.Folder);
            File.WriteAllText(GeneralFile+".tmp",JsonSerializer.Serialize(next));
            File.Move(GeneralFile+".tmp",GeneralFile,true);
        }
        General=next;
        if(engine!=null)engine.RadialMode=next.RadialTrigger;
        shell?.SetTrayScrollEnabled(next.TrayScroll);
    }
    internal bool Bound(int slot)=>shell?.Bound(slot)==true;
    void RegisterShortcuts(){
        for(int i=0;i<Shortcut.Count;i++)
            if(General.Bindings[i]!=default && !shell!.Assign(i,General.Bindings[i],()=>{}))
                Log.Write("快捷键不可用："+Shortcut.Labels[i]);
        RefreshShortcutHint();
    }
    void RefreshShortcutHint(){
        // Shortcut status is shown live inside Software Settings -> General.
    }
    internal string ChangeShortcut(int slot,Shortcut key){
        if(!key.Valid)return "请选择其他组合，避免影响正常输入或关闭窗口。";
        var bindings=(Shortcut[])General.Bindings.Clone();
        if(key==bindings[slot] && (key==default || Bound(slot)))return "";
        int duplicate=Array.IndexOf(bindings,key);
        if(key!=default && duplicate>=0 && duplicate!=slot)return "该组合已用于「"+Shortcut.Labels[duplicate]+"」。";
        bindings[slot]=key;
        try{
            if(!shell!.Assign(slot,key,()=>SaveGeneral(General with {Bindings=bindings})))
                return "该快捷键已被占用或由系统保留，请换一组。";
        }catch(Exception){return "保存失败，原快捷键未更改。";}
        RefreshShortcutHint();
        return "";
    }
}

public sealed partial class Dashboard
{
    internal ToggleSwitch? LoginToggle,SilentToggle,AdminToggle,HudToggle,TrayScrollToggle;
    internal Button[] BindingButtons=new Button[Shortcut.Count];
    ToggleSwitch GeneralSwitch(string label,bool enabled,Action<bool> apply,Panel? host=null,int labelWidth=200){
        var toggle=new ToggleSwitch{IsOn=enabled,OnContent="",OffContent="",MinWidth=0,Width=40,HorizontalAlignment=HorizontalAlignment.Right};
        Describe(toggle,label);
        SwitchRow(host??Page,label,toggle);
        bool rollback=false;
        toggle.Toggled+=async (_,_)=>{
            if(rollback)return;
            try{apply(toggle.IsOn);}
            catch(Exception ex){
                rollback=true;toggle.IsOn=!toggle.IsOn;rollback=false;
                await app.ShowMessageAsync(XamlRoot,RequestedTheme,"无法保存设置",ex.Message);
            }
        };
        return toggle;
    }
    void GeneralPage(){
        Header(Page,"启动");
        LoginToggle=GeneralSwitch("开机自启动",app.StartAtLogin,app.SetLogin);
        LoginToggle.IsEnabled=app.LoginAvailable;
        SilentToggle=GeneralSwitch("静默启动（仅显示托盘双圆）",app.General.Silent,v=>app.SaveGeneral(app.General with {Silent=v}));
        TrayScrollToggle=GeneralSwitch("滚轮滚动托盘图标切换模式",app.General.TrayScroll,v=>app.SaveGeneral(app.General with {TrayScroll=v}));
        Hint(Page,"托盘图标支持左键呼出主面板、中键暂停/恢复；开启滚轮切换后，在托盘图标上滚动会预选模式并在 2.5 秒后自动切换。");

        Header(Page,"叠加浮层与轮盘");
        HudToggle=GeneralSwitch("切游戏 / 切模式时显示高透 HUD 胶囊",app.General.HudEnabled,v=>app.SaveGeneral(app.General with {HudEnabled=v}));
        var radialChoice=new PageComboBox{
            ItemsSource=RadialTriggers.Labels,
            SelectedIndex=(int)app.General.RadialTrigger,
            HorizontalAlignment=HorizontalAlignment.Stretch
        };
        Describe(radialChoice,"手柄呼出轮盘组合键");
        var radialSaveBtn=new Button{
            Content="保存",
            Height=32,
            Padding=new(12,0,12,0),
            CornerRadius=new(4),
            Style=(Style)Application.Current.Resources["AccentButtonStyle"],
            Visibility=Visibility.Collapsed
        };
        var radialRow=new Grid{ColumnSpacing=6};
        radialRow.ColumnDefinitions.Add(new());
        radialRow.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        radialRow.Children.Add(radialChoice);
        Grid.SetColumn(radialSaveBtn,1);
        radialRow.Children.Add(radialSaveBtn);
        radialChoice.SelectionChanged+=(_,_)=>{
            if(radialChoice.SelectedIndex<0 || syncing)return;
            bool dirty=(RadialTrigger)radialChoice.SelectedIndex!=app.General.RadialTrigger;
            radialSaveBtn.Visibility=dirty?Visibility.Visible:Visibility.Collapsed;
        };
        radialSaveBtn.Click+=(_,_)=>{
            if(radialChoice.SelectedIndex<0)return;
            app.SaveGeneral(app.General with{RadialTrigger=(RadialTrigger)radialChoice.SelectedIndex});
            radialSaveBtn.Visibility=Visibility.Collapsed;
        };
        Row(Page,"手柄呼出轮盘组合键",168,radialRow);
        Hint(Page,"游戏中按组合键呼出无焦点置顶极坐标轮盘：左摇杆回中后选协议、松手或 × 确认、右摇杆调强度、○ 收起。原生直连模式通过系统被动监听（不占用独占 HID），但无法拦截游戏自身收到按键，推荐触板+选项或 L1+R1+选项。");

        Header(Page,"全局快捷键");
        for(int i=0;i<Shortcut.Count;i++){
            int slot=i;
            var button=BindingButtons[i]=new Button{MinWidth=164,Height=32,Padding=new(8,0,8,0),
                HorizontalAlignment=HorizontalAlignment.Right,VerticalContentAlignment=VerticalAlignment.Center};
            void Refresh(){
                var key=app.General.Bindings[slot];
                string name=key.ToString()+(key!=default && !app.Bound(slot)?"（占用）":"");
                button.Content=name;
                Describe(button,Shortcut.Labels[slot]+" · "+name);
            }
            Refresh();
            button.Click+=async (_,_)=>await Guard(async ()=>{
                await EditShortcut(slot);
                Refresh();
            });
            Row(Page,Shortcut.Labels[i],122,button);
        }
        PermissionPage();
    }
    internal ContentDialog ShortcutDialog(int slot)=>
        HotkeyBox.CreateShortcutDialog(XamlRoot,RequestedTheme,Shortcut.Labels[slot],app.General.Bindings[slot],key=>app.ChangeShortcut(slot,key));
    async System.Threading.Tasks.Task EditShortcut(int slot){
        await ShortcutDialog(slot).ShowAsync();
    }
}
