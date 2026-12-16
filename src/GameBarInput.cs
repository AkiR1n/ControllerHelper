using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace ControllerHelper;

// On some Windows 11 builds the overlay suspends HID ReadFile, but WM_INPUT
// continues to deliver reports. Register only while navigating the overlay.
// All window operations run on the engine thread; there is no UI-thread queue.
sealed class GameBarInput(string path) : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct Device { public ushort Page,Usage; public uint Flags; public nint Target; }
    [StructLayout(LayoutKind.Sequential)]
    struct Message { public nint Hwnd; public uint Id; public nuint WParam; public nint LParam; public uint Time; public int X,Y; public uint Private; }

    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern nint CreateWindowExW(uint ex,string cls,string title,uint style,int x,int y,int w,int h,nint parent,nint menu,nint module,nint param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(in Device device,uint count,uint size);
    [DllImport("user32.dll")] static extern bool PeekMessageW(out Message message,nint hwnd,uint min,uint max,uint remove);
    [DllImport("user32.dll")] static extern nint DefWindowProcW(nint hwnd,uint msg,nuint w,nint l);
    [DllImport("user32.dll")] static extern uint MsgWaitForMultipleObjectsEx(uint count,nint handles,uint timeout,uint mask,uint flags);
    [DllImport("user32.dll")] static extern uint GetRawInputData(nint handle,uint command,[Out] byte[] data,ref uint size,uint header);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern uint GetRawInputDeviceInfoW(nint handle,uint command,StringBuilder name,ref uint length);

    const uint Input=0xff, Sink=0x100, Remove=1, RawInput=0x10000003, DeviceName=0x20000007;
    const int Header=24; // RAWINPUTHEADER on win-x64
    readonly byte[] data=new byte[4096];
    nint window,source;
    bool registered;
    bool Register(uint flags,nint target){
        Device gamepad=new(){Page=1,Usage=5,Flags=flags,Target=target};
        return RegisterRawInputDevices(in gamepad,1,(uint)Marshal.SizeOf<Device>());
    }
    public bool Start(){
        if(registered)return true;
        window=CreateWindowExW(0,"STATIC","",0,0,0,0,0,-3,0,0,0); // HWND_MESSAGE
        if(window==0)return false;
        if(Register(Sink,window))return registered=true;
        Dispose();
        return false;
    }
    bool Matches(nint handle){
        if(handle==0)return false;
        if(source!=0)return handle==source;
        var name=new StringBuilder(1024);
        uint length=(uint)name.Capacity;
        if(GetRawInputDeviceInfoW(handle,DeviceName,name,ref length)==uint.MaxValue ||
           !path.Equals(name.ToString(),StringComparison.OrdinalIgnoreCase))return false;
        source=handle;
        return true;
    }
    internal static int CopyReport(ReadOnlySpan<byte> hid,Span<byte> output){
        if(hid.Length<8)return 0;
        uint size=BinaryPrimitives.ReadUInt32LittleEndian(hid);
        uint count=BinaryPrimitives.ReadUInt32LittleEndian(hid[4..]);
        if(size is not (10 or 64 or 78) || size>output.Length || count==0 ||
           (ulong)size*count>(ulong)(hid.Length-8))return 0;
        var report=hid.Slice(8+(int)((count-1)*size),(int)size);
        if(!Frame.Parse(report,out _))return 0;
        report.CopyTo(output);
        return (int)size;
    }
    int ReadPacket(nint handle,byte[] output){
        uint size=(uint)data.Length;
        uint n=GetRawInputData(handle,RawInput,data,ref size,Header);
        if(n<Header+8 || n>data.Length || BinaryPrimitives.ReadUInt32LittleEndian(data)!=2)return 0;
        if(!Matches((nint)BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(8))))return 0;
        return CopyReport(data.AsSpan(Header,(int)n-Header),output);
    }
    // A bounded wait lets pause, real disconnects and shutdown interrupt navigation.
    public int Read(byte[] output){
        long until=Environment.TickCount64+48;
        do{
            if(PeekMessageW(out var m,window,Input,Input,1)){
                if(m.Id!=Input)break;
                int len=ReadPacket(m.LParam,output);
                DefWindowProcW(m.Hwnd,m.Id,m.WParam,m.LParam);
                if(len!=0)return len;
            }else{
                long wait=until-Environment.TickCount64;
                if(wait<=0 || MsgWaitForMultipleObjectsEx(0,0,(uint)wait,0x0400,4)!=0)break;
            }
        }while(Environment.TickCount64<until);
        return 0;
    }
    public void Dispose(){
        if(registered)Register(Remove,0);
        if(window!=0)DestroyWindow(window);
        source=window=0;
        registered=false;
    }
}
