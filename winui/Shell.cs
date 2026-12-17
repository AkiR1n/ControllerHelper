using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace ControllerHelper;

// The WinUI windows share a tray endpoint on the quick window's HWND.
internal sealed class Shell : IDisposable
{
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Notice {
        public int size;
        public nint hwnd;
        public uint id,flags,message;
        public nint icon;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string tip;
        public uint state,mask;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)] public string info;
        public uint version;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string title;
        public uint infoFlags;
        public Guid guid;
        public nint balloon;
    }
    delegate nint Hook(nint hwnd,uint msg,nint w,nint l,nuint id,nuint data);
    [DllImport("comctl32.dll")] static extern bool SetWindowSubclass(nint h,Hook hook,nuint id,nuint data);
    [DllImport("comctl32.dll")] static extern bool RemoveWindowSubclass(nint h,Hook hook,nuint id);
    [DllImport("comctl32.dll")] static extern nint DefSubclassProc(nint h,uint m,nint w,nint l);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern bool Shell_NotifyIcon(uint action,ref Notice data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern nint LoadImage(nint h,string path,int type,int x,int y,uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessage(string msg);
    [DllImport("user32.dll")] static extern nint CreatePopupMenu();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool AppendMenu(nint h,uint flags,nuint id,string label);
    [DllImport("user32.dll")] static extern uint TrackPopupMenu(nint menu,uint flags,int x,int y,int reserved,nint hwnd,nint rect);
    [DllImport("user32.dll")] static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out PointInt32 point);
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern int MessageBox(nint h,string text,string title,uint flags);
    [DllImport("user32.dll")] internal static extern bool ReleaseCapture();
    [DllImport("user32.dll")] internal static extern nint SendMessage(nint h,uint msg,nint w,nint l);
    readonly Hook hook;
    readonly Action<int> dispatch;
    readonly uint recreated=RegisterWindowMessage("TaskbarCreated");
    Notice data;
    public bool HasTray { get; private set; }
    readonly int[] ids=new int[Shortcut.Count];
    internal bool Bound(int slot)=>ids[slot]!=0;
    internal bool Assign(int slot,Shortcut value,Action save){
        int old=ids[slot],first=1509+2*slot;
        int next=old==first?first+1:first;
        // Keep the previous registration until both Windows and the file accept the change.
        if(value==default)next=0;
        else if(!App.Testing && !Native.RegisterHotKey(data.hwnd,next,value.Modifiers|0x4000,value.Key))return false;
        try{save();}
        catch{
            if(next!=0 && !App.Testing)Native.UnregisterHotKey(data.hwnd,next);
            throw;
        }
        ids[slot]=next;
        if(old!=0 && !App.Testing)Native.UnregisterHotKey(data.hwnd,old);
        return true;
    }
    public Shell(nint hwnd,Action<int> action){
        hook=Process;
        dispatch=action;
        if(!SetWindowSubclass(hwnd,hook,1,0))throw new InvalidOperationException("托盘窗口初始化失败");
        int pixels=(int)Math.Round(16*GetDpiForWindow(hwnd)/96d);
        data=new(){size=Marshal.SizeOf<Notice>(),hwnd=hwnd,id=1,flags=7,message=0x8041,
            icon=LoadImage(0,Icon,1,pixels,pixels,0x10),tip="ControllerHelper",info="",title=""};
        HasTray=Shell_NotifyIcon(0,ref data);
    }
    public static string Icon=>Path.Combine(AppContext.BaseDirectory,"controller.ico");
    public void Notify(string text){
        if(!HasTray || App.Testing)return;
        var notice=data;
        notice.flags=0x10;notice.title="ControllerHelper · 更新";notice.info=text;notice.infoFlags=1;
        Shell_NotifyIcon(1,ref notice);
    }
    string? trayState;
    int trayPixels;
    public void SetTrayIcon(string state){
        if(!HasTray || App.Testing)return;
        int pixels=Math.Max(16,(int)Math.Round(16*GetDpiForWindow(data.hwnd)/96d));
        if(trayState==state && trayPixels==pixels)return;
        string path=Path.Combine(AppContext.BaseDirectory,"tray",state+".ico");
        nint icon=LoadImage(0,path,1,pixels,pixels,0x10);
        if(icon==0)icon=LoadImage(0,Icon,1,pixels,pixels,0x10);
        if(icon==0)return;
        var update=data;
        update.flags=2; // NIF_ICON
        update.icon=icon;
        if(!Shell_NotifyIcon(1,ref update)){
            DestroyIcon(icon);
            return;
        }
        nint previous=data.icon;
        data.icon=icon;
        trayState=state;
        trayPixels=pixels;
        if(previous!=0)DestroyIcon(previous);
    }
    public void Tip(string text){
        text=text.Replace("\r\n","\n").TrimEnd('\r','\n');
        if(text.Length>120)text=text[..120].TrimEnd('\r','\n');
        if(data.tip==text)return;
        data.tip=text;
        if(!HasTray)return;
        var update=data;
        update.flags=4; // NIF_TIP
        Shell_NotifyIcon(1,ref update);
    }
    nint Process(nint h,uint msg,nint w,nint l,nuint id,nuint ctx){
        if(msg==recreated)HasTray=Shell_NotifyIcon(0,ref data);
        if(msg==0x0312 && w!=0){
            int slot=Array.IndexOf(ids,(int)w);
            if(slot>=0){dispatch(slot switch{0=>3,1=>1,2=>2,3=>5,4=>6,_=>5});return 0;}
        }
        if(msg==data.message && w==1){
            if(l==0x202)dispatch(0);
            if(l==0x208)dispatch(3);
            if(l==0x205){
                var menu=CreatePopupMenu();
                try{
                    AppendMenu(menu,0,1,"打开主面板");
                    AppendMenu(menu,0,6,"轮盘浮窗");
                    AppendMenu(menu,0,2,"软件设置");
                    AppendMenu(menu,0,3,"暂停 / 恢复");
                    AppendMenu(menu,0x800,0,"");
                    AppendMenu(menu,0,4,"退出");
                    GetCursorPos(out var point);
                    SetForegroundWindow(h);
                    var command=TrackPopupMenu(menu,0x102,point.X,point.Y,0,h,0);
                    if(command!=0)dispatch((int)command);
                }finally{DestroyMenu(menu);}
            }
            return 0;
        }
        return DefSubclassProc(h,msg,w,l);
    }
    public static void Place(Window window,int width,int height,bool corner,bool test){
        var app=window.AppWindow;
        var hwnd=WinRT.Interop.WindowNative.GetWindowHandle(window);
        GetCursorPos(out var point);
        var a=DisplayArea.GetFromPoint(point,DisplayAreaFallback.Primary).WorkArea;
        if(!test && !app.IsVisible)app.Move(new(a.X+5,a.Y+5));
        double scale=GetDpiForWindow(hwnd)/96d;
        int w=Math.Min(a.Width-16,(int)Math.Ceiling(width*scale));
        int h=Math.Min(a.Height-16,(int)Math.Ceiling(height*scale));
        int x=a.X+(corner?a.Width-w-12:(a.Width-w)/2);
        int y=a.Y+(corner?a.Height-h-12:(a.Height-h)/2);
        app.MoveAndResize(new(test?-22000:x,test?-22000:y,w,h));
    }
    public void Dispose(){
        foreach(int id in ids)if(id!=0 && !App.Testing)Native.UnregisterHotKey(data.hwnd,id);
        Shell_NotifyIcon(2,ref data);
        RemoveWindowSubclass(data.hwnd,hook,1);
        if(data.icon!=0)DestroyIcon(data.icon);
    }
}