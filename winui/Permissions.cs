using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ControllerHelper;

public partial class App
{
    static string PermissionFile=>Path.Combine(Settings.Folder,"startup-permission.txt");
    internal bool? AlwaysAdmin {get;private set;}
    bool permissionPending;
    internal static bool? ParsePermission(string? value)=>value switch{
        "ask-admin"=>true,"standard"=>false,_=>null
    };
    internal static bool AutoRequest(bool? preference,bool elevated,bool setup)=>
        preference==true && !elevated && !setup;

    internal void SetPermission(bool value){
        if(!Testing){
            Directory.CreateDirectory(Settings.Folder);
            File.WriteAllText(PermissionFile+".tmp",value?"ask-admin":"standard");
            File.Move(PermissionFile+".tmp",PermissionFile,true);
        }
        AlwaysAdmin=value;
        permissionPending=false;
    }

    // A one-use rendezvous keeps the previous instance alive until the user
    // accepts UAC and the new instance reaches OnLaunched in the same account.
    static string ReadyName(Guid ticket)=>@"Local\ControllerHelper.Relaunch."+ticket.ToString("N");
    static void AwaitPrevious(string[] args){
        if(!VirtualSense.Elevated || args.Length<4 || !Guid.TryParseExact(args[2],"N",out var ticket)
            || !int.TryParse(args[3],out int pid))throw new InvalidOperationException("重启参数无效。");
        using var user=System.Security.Principal.WindowsIdentity.GetCurrent();
        if(args.Length<5 || user.User?.Value!=args[4])throw new InvalidOperationException("请使用同一 Windows 账户。");
        using var previous=Process.GetProcessById(pid);
        using var current=Process.GetCurrentProcess();
        if(previous.SessionId!=current.SessionId ||
           !string.Equals(previous.MainModule?.FileName,Environment.ProcessPath,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("无法确认原程序。");
        using var ready=EventWaitHandle.OpenExisting(ReadyName(ticket));
        ready.Set();
        if(!previous.WaitForExit(15000))throw new TimeoutException("原程序尚未退出，已取消重启。");
    }
    internal static string ResumeFlags(bool tray,bool settings,bool paused)=>
        (tray?" --tray":settings?" --permissions":"")+(paused?" --paused":"");

    internal bool RequestAdmin(bool tray=false,bool settings=false){
        if(Testing || VirtualSense.Elevated || quitting)return false;
        nint owner=quickWindow==null?0:Handle(settings?fullWindow:quickWindow);
        try{
            if(dirty)Save();
            if(dirty)throw new IOException("请先保存方案，再申请权限。");
            var ticket=Guid.NewGuid();
            using var ready=new EventWaitHandle(false,EventResetMode.ManualReset,ReadyName(ticket));
            using var user=System.Security.Principal.WindowsIdentity.GetCurrent();
            var start=new ProcessStartInfo(Environment.ProcessPath!,
                $"--restart-admin {ticket:N} {Environment.ProcessId} {user.User?.Value}"+ResumeFlags(tray,settings,Paused)){
                UseShellExecute=true,Verb="runas",WorkingDirectory=AppContext.BaseDirectory,
                ErrorDialogParentHandle=owner
            };
            using var child=Process.Start(start)??throw new IOException("无法启动管理员实例。");
            if(!ready.WaitOne(10000) || child.HasExited)throw new IOException("管理员实例未能启动，当前实例继续运行。");
            Quit();
            return true;
        }catch(Win32Exception ex) when(ex.NativeErrorCode==1223){
            // Windows UAC was declined. Do not retry during this session.
        }catch(Exception ex){
            Log.Write("申请权限："+ex.Message);
            if(!tray)Shell.MessageBox(owner,ex.Message,"ControllerHelper",48);
        }
        return false;
    }

    internal ContentDialog PermissionDialog(Dashboard panel)=>new(){
        XamlRoot=panel.XamlRoot,RequestedTheme=panel.RequestedTheme,
        Title="启动权限",
        Content="虚拟 DSE / DS5 需要管理员权限。直连、XInput 和 DS4 通常使用标准权限即可。\n\n选择每次申请后，Windows 可能在启动时要求确认。可在软件设置 → 运行权限中更改。",
        PrimaryButtonText="每次申请",CloseButtonText="标准启动",DefaultButton=ContentDialogButton.Close
    };
    void OfferPermission(Dashboard panel){
        if(Testing || !permissionPending || Busy)return;
        if(!panel.IsLoaded){
            void Ready(object sender,RoutedEventArgs e){
                panel.Loaded-=Ready;
                if((panel==full?fullWindow:quickWindow).AppWindow.IsVisible)OfferPermission(panel);
            }
            panel.Loaded+=Ready;
            return;
        }
        permissionPending=false;
        var other=panel==full?compact:full;
        Busy=true;other.IsEnabled=false;
        panel.DispatcherQueue.TryEnqueue(async ()=>{
            try{
                if(AlwaysAdmin==null){
                    var choice=await PermissionDialog(panel).ShowAsync();
                    SetPermission(choice==ContentDialogResult.Primary);
                }
                if(AlwaysAdmin==true && !VirtualSense.Elevated)RequestAdmin(settings:panel==full);
            }catch(Exception e){
                Log.Write("启动权限："+e.Message);
                Shell.MessageBox(Handle(panel==full?fullWindow:quickWindow),e.Message,"启动权限",48);
            }finally{
                Busy=false;
                if(!quitting)other.IsEnabled=true;
            }
        });
    }
}

public sealed partial class Dashboard
{
    void PermissionPage(){
        bool elevated=VirtualSense.Elevated;
        Header(Page,"当前会话");
        var row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=10,Margin=new(0,5,0,5)};
        row.Children.Add(new FontIcon{Glyph="\uEA18",FontSize=21});
        row.Children.Add(new TextBlock{Text=elevated?"已使用管理员权限运行":"正在使用标准权限",VerticalAlignment=VerticalAlignment.Center});
        Page.Children.Add(row);
        Hint(Page,"DSE 和 DS5 需要管理员权限及 HIDMaestro 驱动。");
        var once=new Button{Content=elevated?"已获得管理员权限":"申请管理员权限并重启",IsEnabled=!elevated};
        Page.Children.Add(once);
        var note=new TextBlock{TextWrapping=TextWrapping.Wrap,Opacity=.76,FontSize=13,
            Text="确认后会保存方案并重启，手柄连接会短暂中断。"};
        Page.Children.Add(note);
        once.Click+=(_,_)=>{
            if(app.Busy)return;
            app.Busy=true;
            try{if(!app.RequestAdmin(settings:true))note.Text="本次未提升权限，当前连接保持不变。";}
            finally{app.Busy=false;}
        };
        Header(Page,"启动偏好");
        var toggle=new ToggleSwitch{IsOn=app.AlwaysAdmin==true,OnContent="每次启动申请管理员权限",OffContent="每次启动申请管理员权限"};
        Page.Children.Add(toggle);
        Hint(Page,"下次启动生效。取消授权后会以普通权限运行。");
        bool restoring=false;
        toggle.Toggled+=(_,_)=>{
            if(restoring)return;
            try{app.SetPermission(toggle.IsOn);}
            catch(Exception e){
                restoring=true;toggle.IsOn=app.AlwaysAdmin==true;restoring=false;
                Shell.MessageBox(App.Handle(window),e.Message,"无法保存启动权限",48);
            }
        };
    }
}
