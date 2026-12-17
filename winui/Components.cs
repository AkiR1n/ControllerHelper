using System;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System.Threading.Tasks;
using System.IO;
using System.Diagnostics;
using System.Linq;
namespace ControllerHelper;

internal static class Components
{
    [StructLayout(LayoutKind.Sequential)]
    struct ServiceStatus { public uint Type,State,Controls,Exit,Specific,Check,Wait; }
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern nint OpenSCManager(string? machine,string? database,uint access);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern nint OpenService(nint manager,string name,uint access);
    [DllImport("advapi32.dll",SetLastError=true)] static extern bool QueryServiceStatus(nint service,out ServiceStatus status);
    [DllImport("advapi32.dll")] static extern bool CloseServiceHandle(nint handle);
    internal static string State(uint state)=>state switch{
        4=>"运行中",1=>"已安装 · 未运行",2=>"正在启动",3=>"正在停止",7=>"已暂停",_=>"状态变化中"};
    static string Driver(string name){
        var manager=OpenSCManager(null,null,1);
        if(manager==0)return "无法查询";
        try{
            var driver=OpenService(manager,name,4);
            if(driver==0)return Marshal.GetLastWin32Error()==1060?"未安装":"无法查询";
            try{return QueryServiceStatus(driver,out var status)?State(status.State):"已安装 · 状态未知";}
            finally{CloseServiceHandle(driver);}
        }finally{CloseServiceHandle(manager);}
    }
    static volatile string? cachedSony;
    static string Sony(bool force=false){
        if(!force && cachedSony is {Length:>0} cached)return cached;
        try{
            using var ctx=new HIDMaestro.HMContext();
            string status=!ctx.IsDriverInstalled?"未检测到驱动":
                VirtualSense.Elevated?"已安装":"已安装 · 需管理员权限";
            cachedSony=status;
            return status;
        }catch{return "无法查询";}
    }
    static string FileVersion(string name){
        string path=App.FileInApp(name);
        if(!File.Exists(path))return "缺失";
        try{return FileVersionInfo.GetVersionInfo(path).FileVersion??"已包含";}catch{return "已包含";}
    }
    static readonly Lazy<string[]> StaticVersions=new(()=>[
        FileVersion("HIDMaestro.Core.dll"),FileVersion("Nefarius.ViGEm.Client.dll"),
        FileVersion("HidSharp.dll"),FileVersion("NAudio.Wasapi.dll"),Environment.Version.ToString(),FileVersion("Microsoft.WinUI.dll")]);
    static string HidUsbfStatus(){
        var h=Overclock.Inspect();
        if(!h.ServiceInstalled && !h.DriverFileExists)return "未安装";
        if(h.FilterEnabled)return h.DriverIsNoPatch?"已启用 · 1000Hz":"已启用 · 非 NoPatch";
        if(h.ServiceRunning)return h.DriverIsNoPatch?"运行中 · NoPatch":"运行中 · 非 NoPatch";
        return h.DriverIsNoPatch?"已安装 · NoPatch":"已安装 · 非 NoPatch";
    }
    internal static readonly (string Name,string Feature)[] Names=[
        ("ViGEmBus","Xbox / DS4"),("HidHide","隐藏实体手柄"),("HIDUSBF","USB 1000Hz"),("HIDMaestro","虚拟 DS5（可选）"),
        ("HIDMaestro.Core","虚拟手柄组件"),("ViGEm Client","Xbox / DS4 组件"),
        ("HidSharp","手柄读取"),("NAudio","音频控制"),(".NET","运行时"),("WinUI 3","界面运行库")];
    internal static string[] Read(bool forceSony=false){
        var versions=StaticVersions.Value;
        return [Driver("ViGEmBus"),Driver("HidHide"),HidUsbfStatus(),Sony(forceSony),
            versions[0],versions[1],versions[2],versions[3],versions[4],versions[5]];
    }
}

public sealed partial class Dashboard
{
    TextBlock[]? componentRows;
    string[]? lastComponents;
    bool querying,componentPending;
    internal string ComponentStatus=>string.Join(" | ",componentRows?.Select((r,i)=>Components.Names[i].Name+" "+r.Text)??[]);
    void ApplyComponents(TextBlock[] rows,string[] result){
        bool isDark=ActualTheme==ElementTheme.Dark;
        for(int i=0;i<result.Length && i<rows.Length;i++){
            var row=rows[i];
            row.Text=result[i];
            if(result[i]=="运行中" || result[i].StartsWith("已启用 · 1000Hz") || result[i].StartsWith("运行中 · NoPatch"))
                row.Foreground=new SolidColorBrush(isDark?ProtocolTheme.XInputHi:ProtocolTheme.XInputDarkText);
            else if(result[i].Contains("未") || result[i].Contains("无法") || result[i]=="缺失" || result[i].Contains("非 NoPatch"))
                row.Foreground=new SolidColorBrush(isDark?ProtocolTheme.KeyboardHi:ProtocolTheme.KeyboardDarkText);
            else
                row.ClearValue(TextBlock.ForegroundProperty);
        }
    }
    void ComponentPanel(){
        var title=new Grid();
        Header(title,"驱动状态");
        var refresh=new Button{Content="刷新",Height=28,Padding=new(10,0,10,0),FontSize=12,HorizontalAlignment=HorizontalAlignment.Right};
        refresh.Click+=(_,_)=>RefreshComponents(true);
        title.Children.Add(refresh);Page.Children.Add(title);
        var panel=new Grid{RowSpacing=6,ColumnSpacing=8};
        panel.ColumnDefinitions.Add(new(){Width=new(112)});
        panel.ColumnDefinitions.Add(new());
        panel.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        componentRows=new TextBlock[Components.Names.Length];
        // Show the 4 core drivers prominently; keep the 6 runtime library versions tucked cleanly inside an Expander.
        for(int i=0;i<4;i++){
            panel.RowDefinitions.Add(new(){Height=GridLength.Auto});
            var item=Components.Names[i];
            void Cell(TextBlock t,int col){Grid.SetRow(t,i);Grid.SetColumn(t,col);panel.Children.Add(t);}
            Cell(new(){Text=item.Name,FontSize=13},0);
            Cell(new(){Text=item.Feature,FontSize=12,Opacity=.68,TextTrimming=TextTrimming.CharacterEllipsis},1);
            Cell(componentRows[i]=new(){Text="检测中…",FontSize=12.5,HorizontalAlignment=HorizontalAlignment.Right},2);
        }
        Page.Children.Add(panel);
        var libPanel=new Grid{RowSpacing=5,ColumnSpacing=8};
        libPanel.ColumnDefinitions.Add(new(){Width=new(124)});
        libPanel.ColumnDefinitions.Add(new());
        libPanel.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        for(int i=4;i<componentRows.Length;i++){
            int r=i-4;
            libPanel.RowDefinitions.Add(new(){Height=GridLength.Auto});
            var item=Components.Names[i];
            void Cell(TextBlock t,int col){Grid.SetRow(t,r);Grid.SetColumn(t,col);libPanel.Children.Add(t);}
            Cell(new(){Text=item.Name,FontSize=12},0);
            Cell(new(){Text=item.Feature,FontSize=11.5,Opacity=.66,TextTrimming=TextTrimming.CharacterEllipsis},1);
            Cell(componentRows[i]=new(){Text="—",FontSize=12,HorizontalAlignment=HorizontalAlignment.Right},2);
        }
        Page.Children.Add(new Expander{
            Header=VirtualSense.Elevated?"组件版本 · 管理员权限":"组件版本 · 标准权限",
            HorizontalAlignment=HorizontalAlignment.Stretch,
            HorizontalContentAlignment=HorizontalAlignment.Stretch,
            Content=libPanel
        });
        if(lastComponents!=null)ApplyComponents(componentRows,lastComponents);
        RefreshComponents();
    }
    internal async void RefreshComponents(bool force=false){
        if(componentRows==null)return;
        if(querying){componentPending=true;return;}
        querying=true;
        try{
            do{
                componentPending=false;
                bool refreshSony=force;
                force=false;
                var result=await Task.Run(()=>Components.Read(refreshSony));
                lastComponents=result;
                var rows=componentRows;
                if(rows!=null)ApplyComponents(rows,result);
            }while(componentPending && componentRows!=null);
        }catch(Exception e){if(!App.Testing)Log.Write(e.Message);}
        finally{querying=false;}
    }
}
