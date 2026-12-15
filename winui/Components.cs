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
    static string Sony(){
        try{
            using var ctx=new HIDMaestro.HMContext();
            if(!ctx.IsDriverInstalled)return "未检测到驱动";
            return VirtualSense.Elevated?"已安装":"已安装 · 需管理员权限";
        }catch{return "无法查询";}
    }
    static string FileVersion(string name){
        string path=App.FileInApp(name);
        if(!File.Exists(path))return "缺失";
        try{return FileVersionInfo.GetVersionInfo(path).FileVersion??"已包含";}catch{return "已包含";}
    }
    internal static readonly (string Name,string Feature)[] Names=[
        ("ViGEmBus","XInput / DS4"),("HidHide","全局接管"),("HIDMaestro","DSE / DS5 · 可选"),
        ("HIDMaestro.Core","虚拟手柄组件"),("ViGEm Client","Xbox / DS4 组件"),
        ("HidSharp","手柄读取"),("NAudio","音频控制"),(".NET","运行时"),("WinUI 3","界面运行库")];
    internal static string[] Read()=>[Driver("ViGEmBus"),Driver("HidHide"),Sony(),
        FileVersion("HIDMaestro.Core.dll"),FileVersion("Nefarius.ViGEm.Client.dll"),
        FileVersion("HidSharp.dll"),FileVersion("NAudio.Wasapi.dll"),Environment.Version.ToString(),FileVersion("Microsoft.WinUI.dll")];
}

public sealed partial class Dashboard
{
    TextBlock[]? componentRows;
    bool querying;
    internal string ComponentStatus=>string.Join(" | ",componentRows?.Select((r,i)=>Components.Names[i].Name+" "+r.Text)??[]);
    void ComponentPanel(){
        var title=new Grid();
        Header(title,"驱动与组件");
        var refresh=new Button{Content="刷新",HorizontalAlignment=HorizontalAlignment.Right};
        refresh.Click+=(_,_)=>RefreshComponents();
        title.Children.Add(refresh);Page.Children.Add(title);
        var panel=new Grid{RowSpacing=7,ColumnSpacing=8};
        panel.ColumnDefinitions.Add(new(){Width=new(150)});
        panel.ColumnDefinitions.Add(new());
        panel.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        componentRows=new TextBlock[Components.Names.Length];
        for(int i=0;i<componentRows.Length;i++){
            panel.RowDefinitions.Add(new(){Height=GridLength.Auto});
            var item=Components.Names[i];
            void Cell(TextBlock t,int col){Grid.SetRow(t,i);Grid.SetColumn(t,col);panel.Children.Add(t);}
            Cell(new(){Text=item.Name},0);
            Cell(new(){Text=item.Feature,Opacity=.72,TextTrimming=TextTrimming.CharacterEllipsis},1);
            Cell(componentRows[i]=new(){Text="检测中…",HorizontalAlignment=HorizontalAlignment.Right},2);
        }
        Page.Children.Add(panel);
        Hint(Page,(VirtualSense.Elevated?"管理员权限":"标准权限")+"   ·   DSE / DS5 驱动需管理员权限，直连无需虚拟驱动。");
        RefreshComponents();
    }
    internal async void RefreshComponents(){
        if(querying || componentRows==null)return;
        querying=true;
        try{
            var result=await Task.Run(Components.Read);
            if(componentRows==null)return;
            for(int i=0;i<result.Length;i++){
                var row=componentRows[i];
                row.Text=result[i];
                string key=result[i]=="运行中"?"SystemFillColorSuccessBrush":
                    result[i].Contains("未") || result[i].Contains("无法") || result[i]=="缺失"?"SystemFillColorCautionBrush":"TextFillColorPrimaryBrush";
                row.Foreground=(Brush)Application.Current.Resources[key];
            }
        }catch(Exception e){if(!App.Testing)Log.Write(e.Message);}
        finally{querying=false;}
    }
}
