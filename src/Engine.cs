using System;
using System.Collections.Generic;
using System.Threading;
using System.Diagnostics;
using System.IO;
using HidSharp;

namespace ControllerHelper;

sealed record Status(string Model="",string Note="正在扫描 USB 与蓝牙…",Frame? Raw=null,Output Mapped=default,
                     int Rate=0,bool Xbox=false,string Name="",string Warning="",OutputMode Mode=OutputMode.Direct,bool Managed=false,bool TouchClick=false)
{
    public bool Virtual=>Mode is not (OutputMode.Direct or OutputMode.Keyboard);
    public bool Released {get;init;}
    public bool OverlayInput {get;init;}
    public bool ProbedConnected {get;init;}
    public bool ProbedBluetooth {get;init;}
    public bool PassiveRadialReady {get;init;}
}

// Captured after submission. A missing target must never look like a successful remap.
readonly record struct Operation(Frame? Raw,OutputMode Mode=OutputMode.Direct,Output Sent=default,
    bool Touch=false,bool Shortcut=false,string? Keys=null,bool Waiting=false,
    DateTimeOffset Received=default,DateTimeOffset Submitted=default,int HoldStarted=0);

sealed class Engine : IDisposable
{
    const int RadialOpenAckTimeoutMs = 750;

    readonly Thread worker;
    readonly ManualResetEvent stop=new(false);
    readonly object radialGate=new();
    readonly RadialDetector radialDetector=new();
    readonly PsChordGuard chordGuard=new();
    public readonly RadialReducer Radial=new();

    public volatile Profile Desired=new();
    public volatile Status Current=new();
    public volatile Action<Operation>? ObserveInput;
    public volatile RadialTrigger RadialMode=RadialTrigger.PsOptions;
    public volatile Action<long>? RadialOpenRequested;
    public volatile Action<long>? RadialCloseRequested;
    public volatile Action? RadialWakeUi;
    public volatile bool Calibrate,Restart,GameBarFocused;

    long radialEpochCounter;
    long activeRadialEpoch;
    long radialOpeningAtMs;
    volatile bool radialOpening;
    volatile bool radialOpen;
    int lastObservedBits;
    bool started;

    public bool RadialOpen => radialOpen;
    public long ActiveRadialEpoch => Interlocked.Read(ref activeRadialEpoch);

    long suspendUntil;
    public void SuspendForRestart(int ms = 1200)
    {
        Interlocked.Exchange(ref suspendUntil, Environment.TickCount64 + Math.Clamp(ms, 200, 5000));
        Restart = true;
    }
    public volatile bool UseGameBarShortcut=GuideSwitch.SystemEnabled()==false;
    public long GuideUntil;
    public long PulseUntil;
    int pulseMotors=0x6565;
    public void TestRumble(int motors){
        Interlocked.Exchange(ref pulseMotors,motors & 0xffff);
        Interlocked.Exchange(ref PulseUntil,Environment.TickCount64+350);
    }

    public bool ConfirmRadialOpen(long epoch, OutputMode[] modes, OutputMode currentMode, int intensity, bool allowIntensity)
    {
        lock (radialGate)
        {
            if (epoch != activeRadialEpoch || !radialOpening) return false;
            radialOpening = false;
            radialOpen = true;
            Radial.Begin(epoch, modes, currentMode, intensity, allowIntensity, Volatile.Read(ref lastObservedBits), Environment.TickCount64);
            return true;
        }
    }

    public void RejectRadialOpen(long epoch)
    {
        lock (radialGate)
        {
            if (epoch != activeRadialEpoch) return;
            radialOpening = false;
            radialOpen = false;
            Radial.Stop(epoch);
        }
    }

    public long BeginUiRadial(OutputMode[] modes, OutputMode currentMode, int intensity, bool allowIntensity)
    {
        lock (radialGate)
        {
            long epoch = Interlocked.Increment(ref radialEpochCounter);
            Interlocked.Exchange(ref activeRadialEpoch, epoch);
            radialOpening = false;
            radialOpen = true;
            Radial.Begin(epoch, modes, currentMode, intensity, allowIntensity, Volatile.Read(ref lastObservedBits), Environment.TickCount64);
            return epoch;
        }
    }

    public void EndRadial(long epoch)
    {
        lock (radialGate)
        {
            if (epoch != 0 && epoch != activeRadialEpoch) return;
            int held = Radial.HeldBits | Volatile.Read(ref lastObservedBits);
            chordGuard.SuppressUntilRelease(held);
            radialOpening = false;
            radialOpen = false;
            Radial.Stop();
        }
    }

    string error="";
    Profile? failedExclusive;
    readonly Takeover filter=new();

    public Engine(bool autoStart = true){
        worker=new Thread(Run){IsBackground=true,Name="DualSense input"};
        if (autoStart) Start();
    }
    public void Start(){
        if (started) return;
        started = true;
        worker.Start();
    }
    public void Dispose(){
        stop.Set();
        if(!started || worker.Join(2500))stop.Dispose();
    }

    bool HandleRadialFrame(Frame f, long nowMs, out bool suppressed, out Frame guardedFrame, out bool psSuppressed, out bool touchSuppressed)
    {
        Volatile.Write(ref lastObservedBits, f.Bits);
        psSuppressed = false;
        touchSuppressed = false;
        guardedFrame = f;

        // Release stuck opening suppression if the UI failed to acknowledge within 750 ms.
        if (radialOpening && !radialOpen && nowMs - Interlocked.Read(ref radialOpeningAtMs) >= RadialOpenAckTimeoutMs)
        {
            long staleEpoch;
            lock (radialGate)
            {
                staleEpoch = activeRadialEpoch;
                radialOpening = false;
            }
            Log.Write($"轮盘打开确认超时 (epoch={staleEpoch})，已恢复正常输出");
        }

        if (radialDetector.Update(f, RadialMode, nowMs))
        {
            long nextOrClosedEpoch = 0;
            bool shouldOpen = false;
            bool shouldClose = false;
            lock (radialGate)
            {
                chordGuard.SuppressUntilRelease(f.Bits);
                if (radialOpen || radialOpening)
                {
                    nextOrClosedEpoch = activeRadialEpoch;
                    radialOpen = false;
                    radialOpening = false;
                    Radial.Stop();
                    shouldClose = true;
                }
                else
                {
                    nextOrClosedEpoch = Interlocked.Increment(ref radialEpochCounter);
                    Interlocked.Exchange(ref activeRadialEpoch, nextOrClosedEpoch);
                    Interlocked.Exchange(ref radialOpeningAtMs, nowMs);
                    radialOpening = true;
                    shouldOpen = true;
                }
            }
            if (shouldOpen)
            {
                Log.Write($"组合键触发轮盘 (trigger={RadialMode}, epoch={nextOrClosedEpoch})");
                RadialOpenRequested?.Invoke(nextOrClosedEpoch);
                suppressed = true;
                return true;
            }
            if (shouldClose)
            {
                Log.Write($"组合键关闭轮盘 (epoch={nextOrClosedEpoch})");
                RadialCloseRequested?.Invoke(nextOrClosedEpoch);
                suppressed = true;
                return true;
            }
        }

        if (radialOpen)
        {
            Radial.Feed(f, nowMs, out bool wake);
            if (wake) RadialWakeUi?.Invoke();
            suppressed = true;
            return false;
        }
        if (radialOpening)
        {
            suppressed = true;
            return false;
        }

        guardedFrame = chordGuard.Filter(f, RadialMode, nowMs, out psSuppressed, out touchSuppressed);
        suppressed = false;
        return false;
    }

    void NotifyRadialDisconnect()
    {
        radialDetector.Reset(requireRelease: false);
        chordGuard.Reset();
        long closingEpoch = 0;
        lock (radialGate)
        {
            if (radialOpen || radialOpening)
            {
                closingEpoch = activeRadialEpoch;
                radialOpen = false;
                radialOpening = false;
                Radial.Stop();
            }
        }
        if (closingEpoch != 0) RadialCloseRequested?.Invoke(closingEpoch);
    }

    void Run()
    {
        // Single process-wide Raw Input receiver owned by the engine thread.
        // Shared cleanly between Direct/Paused passive combo detection and Xbox Game Bar fallback.
        using var rawReceiver = new GameBarInput();
        var passiveBatch = new List<Frame>(16);

        while(!stop.WaitOne(0)){
            try{
                long waitMs = Interlocked.Read(ref suspendUntil) - Environment.TickCount64;
                if (waitMs > 0)
                {
                    rawReceiver.Stop();
                    if (stop.WaitOne((int)Math.Min(waitMs, 200))) break;
                    continue;
                }
                if(Restart)failedExclusive=null;
                Restart=false;
                if(filter.Active)filter.Release();
                var initial=Desired;
                if(initial.Mode==OutputMode.Direct){
                    using var directAudio=new AudioGuard();
                    string directWarning="";
                    void ApplyDirectAudio(){
                        if(initial.Speaker<0 && !initial.MuteMic)return;
                        try{directAudio.Apply(initial);directWarning="";}
                        catch(Exception e){directWarning="音频："+e.Message;Log.Write(e.Message);}
                    }
                    var probe=Reports.ProbePhysical();
                    if(probe.Connected)ApplyDirectAudio();
                    bool wantPassive = RadialMode != RadialTrigger.Disabled || radialOpen || radialOpening;
                    bool passiveOk = false;
                    if (wantPassive)
                    {
                        rawReceiver.SetTargetPath("");
                        passiveOk = rawReceiver.Start();
                        if (!passiveOk) Log.Write($"直连被动组合键监听注册失败: Win32={rawReceiver.LastError}");
                    }
                    else
                    {
                        rawReceiver.Stop();
                    }
                    Current=new(Model:probe.Model,Note:"直连",Name:initial.Title,Warning:directWarning){
                        Released=true,ProbedConnected=probe.Connected,ProbedBluetooth=probe.Bluetooth,PassiveRadialReady=passiveOk
                    };
                    long nextProbe=Environment.TickCount64+1500;
                    while(!Restart && ReferenceEquals(initial,Desired) && !stop.WaitOne(0)){
                        bool needPassive = RadialMode != RadialTrigger.Disabled || radialOpen || radialOpening;
                        if (needPassive && !rawReceiver.IsActive)
                        {
                            rawReceiver.SetTargetPath("");
                            passiveOk = rawReceiver.Start();
                            if (!passiveOk) Log.Write($"直连被动组合键监听注册失败: Win32={rawReceiver.LastError}");
                        }
                        else if (!needPassive && rawReceiver.IsActive)
                        {
                            rawReceiver.Stop();
                            passiveOk = false;
                        }

                        if (rawReceiver.IsActive)
                        {
                            if (rawReceiver.DrainFrames(20, passiveBatch) > 0)
                            {
                                long frameNow = Environment.TickCount64;
                                for (int i = 0; i < passiveBatch.Count; i++)
                                    HandleRadialFrame(passiveBatch[i], frameNow, out _, out _, out _, out _);
                            }
                        }
                        else if (stop.WaitOne(25))
                        {
                            break;
                        }

                        long tick=Environment.TickCount64;
                        if (radialOpening && !radialOpen && tick - Interlocked.Read(ref radialOpeningAtMs) >= RadialOpenAckTimeoutMs)
                        {
                            lock (radialGate) radialOpening = false;
                        }
                        if(tick<nextProbe)continue;
                        nextProbe=tick+1500;
                        var updated=Reports.ProbePhysical();
                        if(updated.Connected && (!probe.Connected || (probe.Bluetooth && !updated.Bluetooth)))ApplyDirectAudio();
                        else if(!updated.Connected && probe.Connected){
                            directAudio.Dispose();
                            directWarning="";
                            rawReceiver.InvalidateDevices();
                            NotifyRadialDisconnect();
                        }
                        if(updated!=probe || Current.Warning!=directWarning || Current.PassiveRadialReady!=passiveOk){
                            probe=updated;
                            Current=new(Model:probe.Model,Note:"直连",Name:initial.Title,Warning:directWarning){
                                Released=true,ProbedConnected=probe.Connected,ProbedBluetooth=probe.Bluetooth,PassiveRadialReady=passiveOk
                            };
                        }
                    }
                    continue;
                }
                rawReceiver.Stop();
                var d=Reports.Find();
                if(!ReferenceEquals(initial,Desired))continue;
                bool request=initial.Virtual && initial.Exclusive && initial!=failedExclusive;
                using var s=new InputStream(d,request,true);
                try{
                    if(initial.Mode==OutputMode.Keyboard)KeyboardSession(d,s,initial);
                    else Session(d,s,request,rawReceiver);
                }finally{
                    rawReceiver.Stop();
                    try{ObserveInput?.Invoke(new(null));}finally{filter.Release();}
                }
            }catch(Exception e){
                rawReceiver.Stop();
                NotifyRadialDisconnect();
                if(error!=e.Message){error=e.Message;Log.Write(error);}
                Current=new(Note:e.Message);
                var failed=Desired;
                for(int retry=0;retry<26 && !Restart && ReferenceEquals(Desired,failed);retry++)
                    if(stop.WaitOne(50))break;
            }
        }
        try{filter.Dispose();}catch(Exception e){Log.Write(e.Message);}
    }

    void KeyboardSession(HidDevice d,InputStream stream,Profile p){
        using var keys=new KeyboardOutput();
        using var audio=new AudioGuard();
        string audioWarning="";
        if (p.MuteMic)
        {
            try { audio.Apply(-1, true); }
            catch (Exception e) { audioWarning = "音频：" + e.Message; Log.Write(e.Message); }
        }
        string? changes=null;
        keys.Accepted=(key,down)=>{
            if(ObserveInput==null)return;
            var label="键盘 "+KeyboardOutput.Labels[key]+(down?" 按下":" 松开");
            changes=changes==null?label:changes+"、"+label;
        };
        void Report(Frame? input,bool waiting=false,DateTimeOffset received=default){
            if(input!=null || changes!=null)ObserveInput?.Invoke(new(input,OutputMode.Keyboard,Keys:changes,Waiting:waiting,
                Received:received,Submitted:changes==null?default:DateTimeOffset.UtcNow));
            changes=null;
        }
        var raw=new byte[d.GetMaxInputReportLength()];
        string model=d.ProductID==0x0df2?"DualSense Edge":"DualSense";
        long start=Environment.TickCount64,ui=start-40;
        int pid=-1,count=0,rate=0;
        bool matched=false;
        bool wasRadialSuppressed=false;
        try{
        while(!Restart && !stop.WaitOne(0) && ReferenceEquals(Desired,p)){
            int len=stream.Read(raw);
            var received=ObserveInput==null?default:DateTimeOffset.UtcNow;
            if(len==0)throw new IOException("连接已断开");
            if(Restart || stop.WaitOne(0) || !ReferenceEquals(Desired,p))break;
            if(!Frame.Parse(raw.AsSpan(0,len),out var frame)){
                if(!keys.Reset())throw new IOException("键盘松开失败");
                Report(null);continue;
            }
            long now=Environment.TickCount64;
            HandleRadialFrame(frame,now,out bool radialSuppressed,out var guarded,out _,out _);
            if(radialSuppressed){
                if(!wasRadialSuppressed){
                    wasRadialSuppressed=true;
                    if(!keys.Reset())throw new IOException("键盘松开失败");
                    Report(null);
                }
                count++;
                if(now-start>=1000){rate=(int)(count*1000L/(now-start));start=now;count=0;}
                if(now-ui>=32){
                    Current=new(model,"键盘 · 轮盘菜单",frame,Rate:rate,Name:p.Title,Warning:audioWarning,Mode:OutputMode.Keyboard);
                    ui=now;
                }
                continue;
            }
            if(wasRadialSuppressed){
                wasRadialSuppressed=false;
                if(!keys.Reset())throw new IOException("键盘松开失败");
            }
            int foreground=Native.ForegroundPid();
            if(pid!=foreground){
                if(!keys.Reset())throw new IOException("键盘松开失败");
                pid=foreground;
                matched=pid!=0 && (p.Exe=="" || p.Exe.Equals(Native.ImagePath(pid),StringComparison.OrdinalIgnoreCase));
            }
            bool allowed=matched && !GameBarFocused;
            bool ok=keys.Submit(guarded,p,allowed);
            Report(guarded,!allowed,received);
            if(!ok)throw new IOException("Windows 未接受键盘输入，请检查目标程序");
            count++;
            if(now-start>=1000){rate=(int)(count*1000L/(now-start));start=now;count=0;}
            if(now-ui>=32){
                Current=new(model,allowed?"键盘":"键盘 · 等待前台",guarded,Rate:rate,Name:p.Title,Warning:audioWarning,Mode:OutputMode.Keyboard);
                ui=now;
            }
        }
        }finally{
            keys.Reset();
            Report(null);
        }
    }

    void Session(HidDevice d,InputStream stream,bool request,GameBarInput rawReceiver)
    {
        var model=d.ProductID==0x0df2?"DualSense Edge":"DualSense";
        int size=d.GetMaxInputReportLength();
        var raw=new byte[size];
        var sanitizedRaw=new byte[size];
        bool bt=size>64;
        Profile? last=null;
        Profile effective=new();
        long checkFilter=0;
        string filterWarning="";
        ITarget? target=null;
        using var audio=new AudioGuard();
        var mapper=new Mapper();
        var guide=new GuideSwitch();
        var navigation=GuideSwitch.Navigation();
        var barMapper=new Mapper();
        rawReceiver.SetTargetPath(d.DevicePath);
        bool previousBar=false,rawInput=false,wasRadialSuppressed=false,pendingFeedback=false;
        long quietSince=-1;
        int seq=0,motors=0,rate=0,count=0,calN=0,invalid=0;
        double pitch=0,yaw=0;
        var clock=Stopwatch.StartNew();
        long start=0,ui=-100,feedback=-100,calEnd=0,prev=0;
        string warning="";
        bool lit=false,resist=false;
        void Write(Profile p,int next,bool led,bool triggers,bool vib)
        {
            try{
                var bytes=Reports.Make(bt,seq++,p,next,led,triggers,vib);
                stream.Write(bytes);
                motors=next;lit=p.Light!=0;resist=p.HasResistance;
            }catch(Exception e){
                if(!warning.StartsWith("手柄反馈"))Log.Write(e.Message);
                warning="手柄反馈写入失败："+e.Message;
            }
        }
        void Reset()
        {
            if(lit || resist || motors!=0)Write(new(),0,lit,resist,motors!=0);
            if(target!=null){
                try{target.Dispose();}catch(Exception e){Log.Write(e.Message);}
                target=null;
            }
        }
        try{
            while(!Restart && !stop.WaitOne(0)){
                // A foreground change can interrupt a pending HID read before the UI
                // receives IsInputRedirectedChanged. Keep the virtual slot across it.
                if(!Desired.Virtual)break;
                bool xbox=target is Xbox || Desired.Xbox;
                if(rawInput && (!xbox || !GameBarFocused)){
                    rawReceiver.Stop();
                    rawInput=false;
                    Log.Write("Game Bar · 恢复 HID 输入");
                }
                int len=0;
                bool fromOverlay=rawInput;
                if(fromOverlay)len=rawReceiver.Read(raw);
                if(len==0){
                    if(fromOverlay && !GameBarFocused)continue;
                    try{len=stream.Read(raw,xbox?48:450);}
                    catch(TimeoutException) when(xbox){
                        long tick=Environment.TickCount64;
                        if(quietSince<0){
                            quietSince=tick;
                            target?.Submit(default);
                        }
                        if(GameBarFocused && !rawInput && rawReceiver.Start()){
                            rawInput=true;
                            Log.Write("Game Bar · 切换至 Raw Input");
                        }
                        if(tick-quietSince>=450)throw;
                        continue;
                    }
                    fromOverlay=false;
                }
                quietSince=-1;
                var received=ObserveInput==null?default:DateTimeOffset.UtcNow;
                if(!Desired.Virtual || Restart || stop.WaitOne(0))break;
                if(fromOverlay && !GameBarFocused)continue;
                if(len==0)throw new IOException("连接已断开");
                if(!Frame.Parse(raw.AsSpan(0,len),out var f)){
                    if(++invalid>=3)target?.Submit(default);
                    if(invalid>45)throw new IOException("无法解析手柄报告");
                    continue;
                }
                invalid=0;error="";
                var now=clock.ElapsedMilliseconds;
                var wallNow=Environment.TickCount64;
                var desired=Desired;
                if(!desired.Virtual || request!=(desired.Exclusive && desired!=failedExclusive))break;
                bool change=desired!=last;
                if(change){
                    warning=request && !stream.Locked?"独占失败，已使用共享读取。其他程序可能正在使用手柄。":"";
                    bool keepXbox=desired.Xbox && target is Xbox;
                    if(!keepXbox && (last?.Mode!=desired.Mode || (target is Xbox && !desired.Managed)))Reset();
                    effective=desired;
                    if(desired.Virtual && target==null){
                        if(bt && !f.Full)stream.EnableMotion();
                        try{
                            target=desired.Mode switch {
                                OutputMode.XInput=>new Xbox(),
                                OutputMode.DS4=>new DualShock(),
                                OutputMode.DSE or OutputMode.DS5=>new VirtualSense(desired.Mode==OutputMode.DSE),
                                _=>throw new InvalidOperationException()
                            };
                        }catch(Exception e){
                            if(desired.Managed && !desired.Xbox){
                                Log.Write(desired.ModeName+" 回退 XInput："+e.Message);
                                target=new Xbox();
                            }else{
                                warning=e is IOException?e.Message:desired.ModeName+" 启动失败，请检查 "+
                                    (desired.Mode is OutputMode.DS4 or OutputMode.XInput?"ViGEmBus":"HIDMaestro")+" · "+e.GetType().Name;
                                Log.Write(e.ToString());
                                if(stream.Locked){failedExclusive=desired;return;}
                            }
                        }
                    }
                    if(target is Xbox && !desired.Xbox){
                        effective=desired with{Mode=OutputMode.XInput};
                        warning=desired.ModeName+" 不可用，已切至 XInput。请检查驱动与管理员权限。";
                    }
                    if(!desired.Managed || target==null){
                        filter.Release();
                        filterWarning="";
                    }
                    if(last==null || effective.Speaker!=last.Speaker || effective.MuteMic!=last.MuteMic){
                        audio.Dispose();
                        try{audio.Apply(effective);}catch(Exception e){warning+=" 音频："+e.Message;Log.Write(e.Message);}
                    }
                    mapper=new Mapper{PitchBias=mapper.PitchBias,YawBias=mapper.YawBias};
                    last=desired;
                    ui=-100;
                }
                var p=effective;
                if(Calibrate){
                    Calibrate=false;calEnd=now+1500;calN=0;pitch=yaw=0;
                }
                if(calEnd>0 && f.Full){
                    pitch+=f.Pitch;yaw+=f.Yaw;calN++;
                    if(now>=calEnd){
                        mapper.PitchBias=pitch/calN;mapper.YawBias=yaw/calN;calEnd=0;
                    }
                }
                HandleRadialFrame(f,wallNow,out bool radialSuppressed,out var guarded,out bool psSuppressed,out bool touchSuppressed);
                if(radialSuppressed){
                    if(change)pendingFeedback=true;
                    if(!wasRadialSuppressed){
                        wasRadialSuppressed=true;
                        target?.Submit(default);
                        Interlocked.Exchange(ref PulseUntil,0);
                        if(motors!=0){
                            bool led=pendingFeedback && (p.Light!=0 || lit),triggers=pendingFeedback && (p.HasResistance || resist || p.Adaptive!=null);
                            Write(p,0,led,triggers,true);
                            if(pendingFeedback){feedback=now;pendingFeedback=false;}
                        }
                    }
                    // Service bounded R1 rumble self-tests while the wheel is open (and guarantee 0 on expiry).
                    int desiredPulse = wallNow < Interlocked.Read(ref PulseUntil) && p.Rumble > 0 ? Volatile.Read(ref pulseMotors) : 0;
                    if (motors != desiredPulse && now - feedback >= 6)
                    {
                        Write(p, desiredPulse, false, false, true);
                        feedback = now;
                    }
                    guide.Rising(new Output(f.Held(16)?(ushort)0x400:(ushort)0,0,0,0,0,0,0));
                    prev=clock.ElapsedTicks;
                    count++;
                    if(now-start>=1000){rate=(int)Math.Round(count*1000d/(now-start));count=0;start=now;}
                    if(now-ui>=32){
                        string note=target==null?"转换未就绪":p.ModeName+" · 轮盘菜单";
                        Current=new(model,note,f,default,rate,target!=null && p.Xbox,p.Title,filterWarning!=""?filterWarning:warning,target==null?OutputMode.Direct:p.Mode,filter.Active,false){OverlayInput=fromOverlay};
                        ui=now;
                    }
                    continue;
                }
                if(wasRadialSuppressed){
                    wasRadialSuppressed=false;
                    Interlocked.Exchange(ref PulseUntil,0);
                    if(motors!=0)Write(p,0,false,false,true);
                    mapper=new Mapper{PitchBias=mapper.PitchBias,YawBias=mapper.YawBias};
                    barMapper=new Mapper();
                    prev=clock.ElapsedTicks;
                }
                var ticks=clock.ElapsedTicks;
                bool bar=p.Xbox && (fromOverlay || GameBarFocused);
                if(previousBar!=bar){
                    mapper=new Mapper{PitchBias=mapper.PitchBias,YawBias=mapper.YawBias};
                    barMapper=new Mapper();
                    previousBar=bar;
                }
                double elapsed=(ticks-prev)/(double)Stopwatch.Frequency;
                var mapped=bar?barMapper.Apply(guarded,navigation,elapsed):mapper.Apply(guarded,p,elapsed);
                prev=ticks;
                bool touch=false;
                if(target!=null){
                    bool pressed=guide.Pressed(p.Xbox?mapped:default,p.Guide);
                    if(pressed)Interlocked.Exchange(ref GuideUntil,Environment.TickCount64+1100);
                    bool open=pressed && GuideSwitch.NeedsShortcut(p.Guide,!UseGameBarShortcut);
                    touch=!p.Xbox && !touchSuppressed && guarded.Held(17) && p.Keys[17]==9 && p.Hold[17]<0 &&
                        !(p.Shift>0 && guarded.Held(p.Shift-1) && p.Alternate[17]>=0);
                    var sent=p.Xbox?GuideSwitch.Report(mapped,p.Guide):mapped;
                    ReadOnlySpan<byte> submitRaw = raw.AsSpan(0, len);
                    if ((psSuppressed || touchSuppressed) && !p.Xbox && len >= 12)
                    {
                        raw.AsSpan(0, len).CopyTo(sanitizedRaw);
                        int specialIdx = raw[0] == 0x31 ? 11 : 10;
                        if (specialIdx < len)
                        {
                            if (psSuppressed) sanitizedRaw[specialIdx] &= unchecked((byte)~1);
                            if (touchSuppressed) sanitizedRaw[specialIdx] &= unchecked((byte)~2);
                        }
                        submitRaw = sanitizedRaw.AsSpan(0, len);
                    }
                    target.Submit(sent,submitRaw,touch);
                    var submitted=ObserveInput==null?default:DateTimeOffset.UtcNow;
                    mapped=sent;
                    if(p.Managed && (change || now>=checkFilter)){
                        checkFilter=now+3000;
                        try{
                            if(!filter.Active)filter.Start(d.DevicePath);
                            if(!filter.Valid())throw new IOException("HidHide 规则发生变化，请重新连接。");
                            filterWarning="";
                        }catch(System.ComponentModel.Win32Exception e) when(filter.Active && e.NativeErrorCode==32){
                            filterWarning="HidHide 正忙，等待重新核验。";
                        }catch(Exception e){
                            filter.Release();
                            filterWarning="未接管 · "+e.Message;
                        }
                    }
                    if(open)GuideSwitch.Open();
                    if(mapped.DX!=0 || mapped.DY!=0)Native.Move(mapped.DX,mapped.DY);
                    ObserveInput?.Invoke(new(guarded,p.Mode,sent,touch,open,Received:received,
                        Submitted:open || mapped.DX!=0 || mapped.DY!=0?DateTimeOffset.UtcNow:submitted,
                        HoldStarted:bar?0:mapper.HoldStarted));
                    int next=wallNow<Interlocked.Read(ref PulseUntil)?Volatile.Read(ref pulseMotors):target.Motors;
                    if(p.Rumble==0)next=0;
                    bool fbChange=change || pendingFeedback;
                    if(fbChange || now-feedback>=6){
                        bool led=fbChange && (p.Light!=0 || lit),triggers=fbChange && (p.HasResistance || resist || p.Adaptive!=null);
                        bool vib=motors!=next || (next!=0 && (fbChange || now-feedback>200));
                        if((led || triggers || vib) && (!warning.StartsWith("手柄反馈") || now-feedback>1000)){
                            Write(p,next,led,triggers,vib);
                            feedback=now;
                            pendingFeedback=false;
                        }else if(!led && !triggers && !vib){
                            pendingFeedback=false;
                        }
                    }
                }else ObserveInput?.Invoke(new(guarded,Received:received));
                count++;
                if(now-start>=1000){rate=(int)Math.Round(count*1000d/(now-start));count=0;start=now;}
                if(now-ui>=32){
                    string note=target==null?"转换未就绪":
                        calEnd>0?"正在校准，请保持静止":p.ModeName+(bar?" · Game Bar":filter.Active?" · 全局接管":!f.Full?" · 基础报告":stream.Locked?" · 独占":" · 已连接");
                    Current=new(model,note,guarded,mapped,rate,target!=null && p.Xbox,p.Title,filterWarning!=""?filterWarning:warning,target==null?OutputMode.Direct:p.Mode,filter.Active,touch){OverlayInput=fromOverlay};
                    ui=now;
                }
            }
        }finally{Interlocked.Exchange(ref PulseUntil,0);Reset();}
    }
}
