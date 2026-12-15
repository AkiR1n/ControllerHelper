using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NAudio.Wave;
using NAudio.CoreAudioApi;

namespace ControllerHelper;

public partial class App
{
    static string TriggerFile=>Path.Combine(Settings.Folder,"adaptive-triggers.json");
    internal TriggerPair Triggers {get;private set;}=TriggerPair.Default;
    void LoadTriggers(){
        try{if(File.Exists(TriggerFile))Triggers=TriggerPair.Parse(File.ReadAllText(TriggerFile));}
        catch(Exception e){Log.Write("扳机设置："+e.Message);}
    }
    internal void SetTriggers(TriggerPair pair){
        if(!pair.Valid)throw new InvalidDataException("扳机设置无效");
        if(!Testing){
            Directory.CreateDirectory(Settings.Folder);
            File.WriteAllText(TriggerFile+".tmp",JsonSerializer.Serialize(pair));
            File.Move(TriggerFile+".tmp",TriggerFile,true);
        }
        Triggers=pair;Apply(true);
    }
}

static class SpeakerCheck
{
    internal static byte[] Chime(){
        const int rate=48000, length=rate/2;
        var pcm=new byte[length*4];
        for(int i=0;i<length;i++){
            double t=(i%(length/2))/(double)rate;
            double envelope=Math.Min(1,t*80)*Math.Min(1,(.25-t)*10);
            short sample=(short)(3000*envelope*Math.Sin(2*Math.PI*(i<length/2?523:659)*t));
            System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i*4),sample);
            System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i*4+2),sample);
        }
        return pcm;
    }
    internal static string Play(){
        using var devices=new MMDeviceEnumerator();
        MMDevice? speaker=null;
        try{
            foreach(var device in devices.EnumerateAudioEndPoints(DataFlow.Render,DeviceState.Active)){
                if(!device.FriendlyName.Contains("DualSense",StringComparison.OrdinalIgnoreCase)){device.Dispose();continue;}
                if(speaker!=null){device.Dispose();return "发现多个 DualSense 播放设备，请只连接一只手柄。";}
                speaker=device;
            }
            if(speaker==null)return "未找到 DualSense 播放设备，请用 USB 连接并检查 Windows 音频设置。";
            if(speaker.AudioEndpointVolume.Mute || speaker.AudioEndpointVolume.MasterVolumeLevelScalar<=0)return "手柄音频已静音或音量为零。";
            using var stream=new RawSourceWaveStream(new MemoryStream(Chime()),new WaveFormat(48000,16,2));
            using var output=new WasapiOut(speaker,AudioClientShareMode.Shared,false,60);
            var done=new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
            output.PlaybackStopped+=(_,e)=>done.TrySetResult(e.Exception);
            output.Init(stream);output.Play();
            if(!done.Task.Wait(3000)){output.Stop();return "播放超时，请检查手柄音频设备。";}
            var error=done.Task.Result;
            return error==null?"测试音已播放。":"播放出错 · "+error.Message;
        }finally{speaker?.Dispose();}
    }
}

public sealed partial class Dashboard
{
    bool testingSound;
    internal ToggleSwitch? AdaptiveSwitch,GlobalOverride;
    internal Button? ApplyEffects;
    internal PageComboBox? TriggerScope;
    internal PageComboBox[] EffectMode=new PageComboBox[2];
    void ControllerTests(){
        Header(Page,"手柄测试");
        var controls=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
        var message=new TextBlock{TextWrapping=TextWrapping.Wrap,Opacity=.8,FontSize=13,
            Text="测试音从手柄播放。每次震动 0.35 秒，强度取自当前方案。"};
        var tone=new Button{Content="播放测试音"};
        tone.Click+=async (_,_)=>{
            if(testingSound || App.Testing)return;
            if(app.engine?.Current is not {Raw:{BT:false},Released:false}){message.Text="请用 USB 连接手柄并退出直连或暂停。";return;}
            testingSound=true;tone.IsEnabled=false;message.Text="正在播放…";
            try{message.Text=await Task.Run(SpeakerCheck.Play);}
            catch(Exception ex){message.Text="试听失败 · "+ex.Message;}
            finally{testingSound=false;tone.IsEnabled=true;}
        };
        controls.Children.Add(tone);
        foreach(var (name,mask) in new[]{("左侧震动",0x7500),("右侧震动",0x0075),("双侧震动",0x6565)}){
            var test=new Button{Content=name};
            test.Click+=(_,_)=>{
                if(app.engine is not {Current:{Virtual:true,Raw:not null}} engine || app.Paused || !engine.Desired.Virtual){
                    message.Text="请连接手柄并启用虚拟输出后再测试震动。";return;
                }
                if(engine.Desired.Rumble==0){message.Text="当前生效方案的震动强度为零。";return;}
                engine.TestRumble(mask);message.Text=name+" "+engine.Desired.Rumble+"%";
            };
            controls.Children.Add(test);
        }
        Page.Children.Add(controls);Page.Children.Add(message);
    }

    void AdaptiveControls(Profile profile){
        Header(Page,"自适应扳机");
        var scope=TriggerScope=new PageComboBox{ItemsSource=new[]{"当前方案","全局覆盖"},
            SelectedIndex=app.Triggers.Enabled?1:0,HorizontalAlignment=HorizontalAlignment.Stretch};
        Row(Page,"设置范围",130,scope);
        var host=new StackPanel{Spacing=8};
        Page.Children.Add(host);
        void Show(){
            host.Children.Clear();
            bool global=scope.SelectedIndex==1;
            var pair=global?app.Triggers:profile.TriggerEffects??TriggerPair.Default;
            if(!global && app.Triggers.Enabled)Hint(host,"全局覆盖已开启。关闭后，此方案的设置才会生效。");
            GlobalOverride=null;
            if(global){
                GlobalOverride=new ToggleSwitch{IsOn=pair.Enabled,OnContent="",OffContent=""};
                Describe(GlobalOverride,"覆盖所有方案");
                Row(host,"覆盖所有方案",164,GlobalOverride);
            }
            Effects(host,profile,global,pair,GlobalOverride);
        }
        scope.SelectionChanged+=(_,_)=>Show();
        Show();
        Hint(Page,profile.Virtual?"仅支持 DualSense 和 Edge。起点每档 10%，阻力分 8 级。":"切到虚拟手柄后，扳机设置才会生效。");
    }
    void Effects(StackPanel host,Profile profile,bool global,TriggerPair initial,ToggleSwitch? enabled){
        var options=new StackPanel{Spacing=8};
        host.Children.Add(options);
        const string syncLabel="两侧同步自适应扳机";
        var sync=AdaptiveSwitch=new ToggleSwitch{IsOn=initial.Synchronized || (!global && !initial.Enabled),OnContent="",OffContent=""};
        Describe(sync,syncLabel);
        Row(options,syncLabel,164,sync);
        // Keep the old fixed-resistance report until the user applies new settings.
        bool legacy=!global && !initial.Enabled && profile.Resistance>0;
        if(legacy)Hint(options,"当前使用旧版固定阻力。点「应用到当前方案」后切换到下方设置。");
        var legacyHint=legacy?options.Children.Last():null;
        var sides=new Grid{ColumnSpacing=16};
        sides.ColumnDefinitions.Add(new());sides.ColumnDefinitions.Add(new());
        var sideHost=new ContentControl{Content=sides,HorizontalContentAlignment=HorizontalAlignment.Stretch};
        options.Children.Add(sideHost);
        var apply=ApplyEffects=new Button{Content=global?"应用到所有方案":"应用到当前方案"};
        var state=new TextBlock{VerticalAlignment=VerticalAlignment.Center,Opacity=.8,TextWrapping=TextWrapping.Wrap};
        options.Children.Add(new StackPanel{Orientation=Orientation.Horizontal,Spacing=10,Children={apply,state}});
        var values=new[]{initial.Left,initial.Right};
        if(legacy)values[0]=values[1]=new(TriggerStyle.Constant,20,profile.Resistance*25);
        bool restoring=false;
        void Updated(){state.Text="尚未应用";}
        void Save(TriggerPair pair){
            try{
                if(global)app.SetTriggers(pair);
                else{profile.TriggerEffects=pair;app.Change();}
                initial=pair;
                if(legacyHint!=null)legacyHint.Visibility=Visibility.Collapsed;
                if(pair.Synchronized && values[1]!=pair.Right){
                    values[1]=pair.Right;
                    sides.Children.RemoveAt(1);
                    Side(1,"R2  右扳机");
                    Layout();
                }
                state.Text=pair.Enabled?(!global && app.Triggers.Enabled?"已保存，全局覆盖中":"已应用"):"已恢复各方案的设置";
            }catch(Exception e){
                if(enabled!=null){restoring=true;enabled.IsOn=initial.Enabled;restoring=false;}
                state.Text="保存失败";Log.Write(e.Message);
            }
        }
        void Visible(){
            options.Visibility=enabled?.IsOn==false?Visibility.Collapsed:Visibility.Visible;
        }
        if(enabled!=null)enabled.Toggled+=(_,_)=>{
            Visible();
            if(restoring)return;
            if(!enabled.IsOn)Save(initial with{Enabled=false});else Updated();
        };
        apply.Click+=(_,_)=>Save(new(true,values[0],sync.IsOn?values[0]:values[1]){Synchronized=sync.IsOn});
        Visible();
        void Side(int i,string label){
            var panel=new StackPanel{Spacing=4};
            Grid.SetColumn(panel,i);sides.Children.Add(panel);
            Header(panel,label);
            var choice=EffectMode[i]=new PageComboBox{ItemsSource=new[]{"关闭","固定阻力","渐进阻力","脉冲振动"},
                SelectedIndex=(int)values[i].Style,HorizontalAlignment=HorizontalAlignment.Stretch};
            Describe(choice,label+"效果");panel.Children.Add(choice);
            var parameters=new StackPanel{Spacing=2};
            var parameterHost=new ContentControl{Content=parameters,HorizontalContentAlignment=HorizontalAlignment.Stretch};
            panel.Children.Add(parameterHost);
            Grid Range(string name,int min,int max,int step,int value,string unit,Action<int> change){
                var slider=new PageSlider{Minimum=min,Maximum=max,StepFrequency=step,Value=value};
                Describe(slider,label+name);
                var row=Row(parameters,name,38,slider);
                var number=new TextBlock{Text=value+unit,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
                row.ColumnDefinitions.Add(new(){Width=new(44)});Grid.SetColumn(number,2);row.Children.Add(number);
                slider.ValueChanged+=(_,e)=>{int n=(int)e.NewValue;number.Text=n+unit;change(n);Updated();};
                return row;
            }
            Range("起点",0,90,10,values[i].Start,"%",n=>values[i]=values[i] with{Start=n});
            Range("强度",1,100,1,values[i].Strength,"%",n=>values[i]=values[i] with{Strength=n});
            var rate=Range("频率",1,40,1,values[i].Frequency," Hz",n=>values[i]=values[i] with{Frequency=n});
            void Sync(){
                parameterHost.IsEnabled=choice.SelectedIndex>0;
                rate.Visibility=choice.SelectedIndex==3?Visibility.Visible:Visibility.Collapsed;
            }
            choice.SelectionChanged+=(_,_)=>{
                if(choice.SelectedIndex<0)return;
                values[i]=values[i] with{Style=(TriggerStyle)choice.SelectedIndex};
                Sync();Updated();
            };
            Sync();
        }
        Side(0,"L2  左扳机");Side(1,"R2  右扳机");
        void Layout(){
            var first=(StackPanel)sides.Children[0];
            ((TextBlock)first.Children[0]).Text=sync.IsOn?"L2 + R2":"L2  左扳机";
            Describe(EffectMode[0],sync.IsOn?"L2 和 R2 效果":"L2 左扳机效果");
            Grid.SetColumnSpan(first,sync.IsOn?2:1);
            sides.Children[1].Visibility=sync.IsOn?Visibility.Collapsed:Visibility.Visible;
        }
        sync.Toggled+=(_,_)=>{Layout();Updated();};
        Layout();
    }
}
