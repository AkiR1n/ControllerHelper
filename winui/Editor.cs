using System;
using System.Linq;
using System.IO;
using System.Threading;
using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
namespace ControllerHelper;
public sealed partial class Dashboard
{
    TextBlock? diag,readings,managedState;
    static void Hint(Panel page,string label)=>page.Children.Add(new TextBlock{
        Text=label,TextWrapping=TextWrapping.Wrap,FontSize=13,Opacity=.72,LineHeight=20});
    static void Header(Panel page,string label)=>page.Children.Add(new TextBlock{
        Text=label,Tag="section",FontSize=16,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,Margin=new(0,4,0,0)});
    void ButtonRow(Panel page,string label,Action action){
        var button=new Button{Content=label,HorizontalAlignment=HorizontalAlignment.Stretch};
        button.Click+=(_,_)=>{try{action();}catch(Exception e){Shell.MessageBox(App.Handle(window),e.Message,"ControllerHelper",48);}};
        page.Children.Add(button);
    }
    Grid Row(Panel page,string text,int width,FrameworkElement control){
        var row=new Grid{ColumnSpacing=8};
        row.ColumnDefinitions.Add(new(){Width=new(width)});
        row.ColumnDefinitions.Add(new());
        var label=new TextBlock{Text=text,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
        row.Children.Add(label);
        if(control is Control)Microsoft.UI.Xaml.Automation.AutomationProperties.SetLabeledBy(control,label);
        Grid.SetColumn(control,1);
        row.Children.Add(control);page.Children.Add(row);return row;
    }
    readonly System.Collections.Generic.Dictionary<string,KeyVisual> icons=new();
    KeyVisual Key(string name)=>icons.TryGetValue(name,out var icon)?icon:icons[name]=new(name);
    internal Grid? MappingTiles;
    internal PageComboBox? MappingLayer;
    static void Describe(FrameworkElement view,string text){
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(view,text);
        ToolTipService.SetToolTip(view,text);
    }
    Button KeyPicker(string label,string[] values,int index,Action<int> update){
        var button=new Button{Height=38,MinWidth=0,Padding=new(0),CornerRadius=new(8),
            HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Center,
            VerticalContentAlignment=VerticalAlignment.Center};
        bool xbox=Edited.Xbox && label!="修饰键";
        void Display(int selected){
            index=selected;
            button.Content=Key(values[index]).Icon(xbox);
            Describe(button,label+" → "+values[index]);
        }
        Display(index);
        var panel=new Grid{ColumnSpacing=6,RowSpacing=6,Padding=new(10),CornerRadius=new(8)};
        var flyout=new Flyout{Content=panel,FlyoutPresenterStyle=new Style(typeof(FlyoutPresenter)){
            Setters={new Setter(Control.CornerRadiusProperty,new CornerRadius(8)),new Setter(Control.PaddingProperty,new Thickness(0))}}};
        button.Flyout=flyout;
        flyout.Opening+=(_,_)=>{
            panel.RequestedTheme=ActualTheme;
            byte tone=ActualTheme==ElementTheme.Dark?(byte)42:(byte)246;
            panel.Background=new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255,tone,tone,tone));
            if(panel.Children.Count==0){
                const int columns=5;
                for(int i=0;i<columns;i++)panel.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
                for(int i=0;i<values.Length;i++){
                    int item=i;
                    if(i%columns==0)panel.RowDefinitions.Add(new(){Height=GridLength.Auto});
                    var tile=new Button{Width=40,Height=40,Padding=new(0),CornerRadius=new(8),Content=Key(values[i]).Icon(xbox)};
                    Describe(tile,values[i]);
                    tile.Click+=(_,_)=>{
                        flyout.Hide();
                        if(syncing || item==index)return;
                        Display(item);update(item);app.Change();
                    };
                    Grid.SetRow(tile,i/columns);Grid.SetColumn(tile,i%columns);
                    panel.Children.Add(tile);
                }
            }
            for(int i=0;i<values.Length;i++){
                var tile=(Button)panel.Children[i];
                tile.BorderThickness=new(i==index?2:1);
                if(i==index)tile.BorderBrush=new Microsoft.UI.Xaml.Media.SolidColorBrush(app.Accent);
                else tile.ClearValue(Control.BorderBrushProperty);
            }
        };
        return button;
    }
    void MapRow(Panel page,string label,Button target){
            var row=new Grid{ColumnSpacing=3};
            row.ColumnDefinitions.Add(new(){Width=new(38)});
            row.ColumnDefinitions.Add(new(){Width=new(16)});
            row.ColumnDefinitions.Add(new());
            var source=new Border{Height=38,CornerRadius=new(8),Child=Key(label).Icon(),
                Background=(Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["CardBackgroundFillColorSecondaryBrush"]};
            Describe(source,label);
            var arrow=new FontIcon{Glyph="\uE72A",FontSize=11,Opacity=.58,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            Grid.SetColumn(arrow,1);Grid.SetColumn(target,2);
            row.Children.Add(source);row.Children.Add(arrow);row.Children.Add(target);
            page.Children.Add(row);
    }
    void Choice(Panel page,string label,string[] values,int index,Action<int> update,int width=134){
        if(Array.IndexOf(Profile.Sources,label)>=0){
            MapRow(page,label,KeyPicker(label,values,index,update));
            return;
        }
        if(label=="修饰键"){
            var modifier=KeyPicker(label,values,index,update);
            modifier.Width=96;modifier.HorizontalAlignment=HorizontalAlignment.Left;
            Row(page,label,width,modifier);
            return;
        }
        var box=new PageComboBox{HorizontalAlignment=HorizontalAlignment.Stretch,MinWidth=0,ItemsSource=values};
        box.SelectedIndex=index;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box,label);
        box.SelectionChanged+=(_,_)=>{if(box.SelectedIndex>=0 && !syncing){update(box.SelectedIndex);app.Change();}};
        Row(page,label,width,box);
    }
    void Toggle(Panel page,string label,bool value,Action<bool> update){
        var box=new ToggleSwitch{OffContent=label,OnContent=label,IsOn=value};
        box.Toggled+=(_,_)=>{update(box.IsOn);app.Change();};
        page.Children.Add(box);
    }
    void SliderRow(Panel page,string label,int min,int max,int value,Action<int> update){
        string Caption(int n)=>n<0?"保持":n+"%";
        var slider=new PageSlider{Minimum=min,Maximum=max,StepFrequency=1,Value=value};
        var row=Row(page,label,130,slider);
        var number=new TextBlock{Text=Caption(value),HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
        row.ColumnDefinitions.Add(new(){Width=new(54)});Grid.SetColumn(number,2);row.Children.Add(number);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(slider,label);
        if(label=="震动强度")motor=slider;
        slider.ValueChanged+=(_,e)=>{
            int n=(int)e.NewValue;number.Text=Caption(n);
            if(!syncing){update(n);AxisView?.Refresh();app.Change();}
        };
    }
    static void ArrangeTiles(Grid grid,double width,int min=126){
        int count=Math.Clamp((int)((width+16)/min),2,5);
        if(grid.ColumnDefinitions.Count==count)return;
        grid.ColumnDefinitions.Clear();grid.RowDefinitions.Clear();
        for(int i=0;i<count;i++)grid.ColumnDefinitions.Add(new());
        for(int k=0;k<grid.Children.Count;k++){
            if(k%count==0)grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
            Grid.SetRow((FrameworkElement)grid.Children[k],k/count);Grid.SetColumn((FrameworkElement)grid.Children[k],k%count);
        }
    }
    void KeyboardPage(Profile p){
        Header(Page,"键盘映射");
        Hint(Page,"点右侧键帽改键，选「未绑定」清除。");
        var grid=MappingTiles=new Grid{ColumnSpacing=16,RowSpacing=9};
        Page.Children.Add(grid);
        for(int i=0;i<Profile.Sources.Length;i++){
            int source=i;
            string label=Profile.Sources[i];
            var button=new Button{Height=38,Padding=new(0),MinWidth=0,CornerRadius=new(8),HorizontalAlignment=HorizontalAlignment.Stretch};
            void Display(){
                int code=p.KeyboardKeys[source];
                button.Content=new TextBlock{Text=KeyboardOutput.Labels[code],FontSize=13,Opacity=code==0?.62:1};
                Describe(button,label+" → "+KeyboardOutput.Labels[code]);
            }
            Display();
            var choices=new Grid{RowSpacing=4,ColumnSpacing=4,Padding=new(8),CornerRadius=new(8)};
            var flyout=new Flyout{Content=choices,FlyoutPresenterStyle=new Style(typeof(FlyoutPresenter)){
                Setters={new Setter(Control.CornerRadiusProperty,new CornerRadius(8)),new Setter(Control.PaddingProperty,new Thickness(0))}}};
            button.Flyout=flyout;
            flyout.Opening+=(_,_)=>{
                choices.RequestedTheme=ActualTheme;
                byte tone=ActualTheme==ElementTheme.Dark?(byte)42:(byte)246;
                choices.Background=new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255,tone,tone,tone));
                const int cols=8;
                if(choices.Children.Count==0){
                    for(int col=0;col<cols;col++)choices.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
                    foreach(var entry in KeyboardOutput.Labels){
                        int key=entry.Key,n=choices.Children.Count;
                        if(n%cols==0)choices.RowDefinitions.Add(new(){Height=GridLength.Auto});
                        var tile=new Button{Content=entry.Value,Tag=key,Width=46,Height=31,Padding=new(0),FontSize=12,CornerRadius=new(6)};
                        tile.Click+=(_,_)=>{
                            flyout.Hide();
                            if(syncing || p!=Edited || p.KeyboardKeys[source]==key)return;
                            p.KeyboardKeys[source]=key;Display();app.Change();
                        };
                        Grid.SetRow(tile,n/cols);Grid.SetColumn(tile,n%cols);choices.Children.Add(tile);
                    }
                }
                foreach(Button tile in choices.Children){
                    bool selected=(int)tile.Tag==p.KeyboardKeys[source];
                    tile.BorderThickness=new(selected?2:1);
                    if(selected)tile.BorderBrush=new Microsoft.UI.Xaml.Media.SolidColorBrush(app.Accent);
                    else tile.ClearValue(Control.BorderBrushProperty);
                }
            };
            MapRow(grid,label,button);
        }
        ArrangeTiles(grid,Page.ActualWidth>0?Page.ActualWidth:640,135);
        grid.SizeChanged+=(_,args)=>ArrangeTiles(grid,args.NewSize.Width,135);
        Hint(Page,p.Exe==""?"全局方案会向前台窗口发送按键。":"切出应用时自动松键。");
        Hint(Page,"游戏可能同时收到手柄和键盘输入。");
    }
    // Keep each heading with its controls. The About page already supplies its own cards.
    void GroupSettings(){
        var items=Page.Children.ToArray();
        Page.Children.Clear();
        StackPanel? group=null;
        foreach(var item in items){
            if(item is TextBlock{Tag:"section"} heading){
                Page.Children.Add(heading);
                group=null;
                continue;
            }
            if(group==null){
                group=new StackPanel{Spacing=8};
                Page.Children.Add(new Border{Style=(Style)Resources["Card"],Child=group});
            }
            group.Children.Add(item);
        }
    }

    internal void BuildEditor(){
        if(!editor)return;
        if(!window.AppWindow.IsVisible){
            EditorPending=true;
            return;
        }
        EditorPending=false;
        HideLight();
        var p=Edited;
        motor=null;componentRows=null;diag=null;readings=null;managedState=null;
        CheckUpdate=null;InstallUpdate=null;updateText=null;AutoUpdate=null;UpdateChannel=null;DebugExport=null;
        LoginToggle=null;SilentToggle=null;AdminToggle=null;swatch=null;
        Array.Clear(BindingButtons);
        MappingTiles=null;MappingLayer=null;AxisView=null;
        AdaptiveSwitch=GlobalOverride=null;ApplyEffects=null;TriggerScope=null;EffectMode=new PageComboBox[2];
        Page.Children.Clear();
        Heading();
        if(Tab==8)ControllerTests();
        if(Tab==7)GeneralPage();
        if(Tab==6)SupportPage();
        ProfileActions.Visibility=Tab>=4?Visibility.Collapsed:Visibility.Visible;
        if(Tab==5)ThemePage();
        if(p.Mode==OutputMode.Keyboard && Tab<4){
            if(Tab==0)KeyboardPage(p);
            else if(Tab==1){
                Header(Page,"扳机");
                SliderRow(Page,"扳机死区",0,90,p.Trigger,v=>p.Trigger=v);
                AddPreview(p);
                Hint(Page,"预览仅显示扳机状态，不会发送键盘按键。");
                AdaptiveControls(p);
            }else Hint(Page,"键盘模式下，体感、触控鼠标、反馈和音频设置不生效。");
            Scroll.ChangeView(null,0,null,true);Rise(Page);return;
        }
        if(Tab==0){
        if(p.Xbox){
            GuideMethod[] methods=[GuideMethod.Disabled,GuideMethod.Auto,GuideMethod.Native,GuideMethod.GameBar];
            Choice(Page,"PS / Guide 键",["不呼出任何功能（默认）","自动 · 优先原生 Xbox Guide","原生 Xbox Guide","兼容方式呼出 Game Bar"],
                Array.IndexOf(methods,p.Guide),v=>p.Guide=methods[v]);
        }
        if(!p.Virtual)Hint(Page,"直连时不接管手柄，映射和日志已停用。");
        var targets=p.Mode is OutputMode.DSE or OutputMode.DS5 or OutputMode.DS4
            ? new[]{"不输出","× 叉","○ 圆圈","□ 方块","△ 三角","↑","↓","←","→",p.Mode==OutputMode.DS4?"Share":"创建",p.Mode==OutputMode.DS4?"Options":"选项","L1","R1","L3","R3","L2","R2","PS"}
            : Profile.Targets;

        var mappingGrid=new StackPanel{Spacing=9};
        var mappingMode=MappingLayer=new PageComboBox{ItemsSource=new[]{"普通映射","组合层映射","长按映射"},SelectedIndex=0};
        Describe(mappingMode,"映射方式");
        var toolbar=new Grid{ColumnSpacing=8};
        toolbar.ColumnDefinitions.Add(new(){Width=GridLength.Auto});toolbar.ColumnDefinitions.Add(new());
        var instruction=new TextBlock{Text="点击右侧图标改键，悬停查看名称",Opacity=.68,FontSize=12,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
        Grid.SetColumn(instruction,1);toolbar.Children.Add(mappingMode);toolbar.Children.Add(instruction);
        Page.Children.Add(toolbar);
        Page.Children.Add(mappingGrid);
        void ShowMappings(){
        mappingGrid.Children.Clear();
        int mode=mappingMode.SelectedIndex;
        if(mode==1){
            Choice(mappingGrid,"修饰键",new[]{"关闭组合层"}.Concat(Profile.Sources).ToArray(),p.Shift,v=>p.Shift=v);
            Hint(mappingGrid,"不想单独触发修饰键，可将它的普通映射设为「不输出」。");
        }
        if(mode==2){
            Choice(mappingGrid,"长按阈值",new[]{"200 ms","300 ms","400 ms","600 ms","800 ms","1000 ms"},Array.IndexOf(new[]{200,300,400,600,800,1000},p.HoldMs),v=>p.HoldMs=new[]{200,300,400,600,800,1000}[v]);
        }
        var grid=MappingTiles=new Grid{ColumnSpacing=16,RowSpacing=9};
        mappingGrid.Children.Add(grid);
        for(int i=0;i<Profile.Sources.Length;i++){
            int key=i;

            if(mode==0)Choice(grid,Profile.Sources[i],i==17 && p.Virtual && !p.Xbox?
                targets.Select((t,n)=>n==9?"触板按下":t).ToArray():targets,p.Keys[i],v=>p.Keys[key]=v,84);
            else{
                var map=mode==1?p.Alternate:p.Hold;
                var list=new[]{mode==1?"沿用普通":"无长按"}.Concat(targets).ToArray();
                Choice(grid,Profile.Sources[i],list,map[i]+1,v=>map[key]=v-1,84);
            }
        }
        ArrangeTiles(grid,Page.ActualWidth>0?Page.ActualWidth:640);
        grid.SizeChanged+=(_,args)=>ArrangeTiles(grid,args.NewSize.Width);
        if(mode==2)Hint(mappingGrid,"配置长按后，短按在松开时触发。");
        Hint(mappingGrid,"只用左右分区时，请关闭整板映射。");
        }
        mappingMode.SelectionChanged+=(_,_)=>ShowMappings();
        ShowMappings();
        Hint(Page,"Fn 与背键需要 Edge 报告独立按键。板载配置可能同时发送原按键。");
        }
        if(Tab==1){
        SliderRow(Page,"左摇杆死区",0,50,p.Left,v=>p.Left=v);
        SliderRow(Page,"右摇杆死区",0,50,p.Right,v=>p.Right=v);
        SliderRow(Page,"扳机死区",0,90,p.Trigger,v=>p.Trigger=v);
        SliderRow(Page,"响应曲线",50,250,p.Curve,v=>p.Curve=v);
        AddPreview(p);
        Page.Children.Add(new TextBlock{Text="100% 为线性。预览按当前方案计算，不含改键、轴交换、反转或体感。",
            TextWrapping=TextWrapping.Wrap,FontSize=13,Opacity=.72,LineHeight=20,Margin=new(0,0,0,14)});
        Toggle(Page,"反转右摇杆 Y 轴",p.Flip,v=>p.Flip=v);
        Toggle(Page,"交换左右摇杆",p.Swap,v=>p.Swap=v);
        AdaptiveControls(p);
        }
        if(Tab==2){
        Header(Page,"陀螺仪");
        Choice(Page,"输出方式",["关闭","按住 L2 → 右摇杆","始终 → 右摇杆","按住 L2 → 鼠标","始终 → 鼠标"],p.Gyro,v=>p.Gyro=v);
        SliderRow(Page,"灵敏度",1,400,p.Gain,v=>p.Gain=v);
        SliderRow(Page,"平滑",0,95,p.Smooth,v=>p.Smooth=v);
        Toggle(Page,"反转陀螺仪 Y 轴",p.InvertGyro,v=>p.InvertGyro=v);
        ButtonRow(Page,"静置校准  ·  1.5 秒",()=>{
            if(app.engine?.Current.Raw is {Full:true})app.engine.Calibrate=true;
            else Shell.MessageBox(App.Handle(window),"请连接支持完整报告的手柄。","ControllerHelper",64);
        });
        Hint(Page,"校准保留到下次重新连接。使用前请将手柄平放。");
        Header(Page,"触摸板");
        Toggle(Page,"单指滑动控制鼠标",p.TouchMouse,v=>p.TouchMouse=v);
        SliderRow(Page,"滑动惯性",0,100,p.TouchInertia,v=>p.TouchInertia=v);
        Hint(Page,"抬手后继续滑动，再触碰即停。设为 0% 可关闭。");
        Hint(Page,"仅虚拟手柄模式可用。鼠标映射会移动系统光标。");
        }
        if(Tab==3){
        Header(Page,"震动与灯条");
        SliderRow(Page,"震动强度",0,100,p.Rumble,v=>p.Rumble=v);
        Choice(Page,"灯条",["不接管","蓝色","青绿","紫色","橙色","熄灭"],p.Light,v=>p.Light=v);
        ButtonRow(Page,"测试震动  ·  0.35 秒",()=>{
            if(app.engine?.Current.Virtual==true && Edited==app.active)app.engine.TestRumble(0x6565);
            else Shell.MessageBox(App.Handle(window),"请先让当前方案以虚拟输出模式生效。","ControllerHelper",64);
        });
        Hint(Page,"使用游戏原生触觉反馈时，请选直连。");
        Header(Page,"手柄音频（USB）");
        SliderRow(Page,"扬声器音量",-1,100,p.Speaker,v=>p.Speaker=v);
        Toggle(Page,"方案生效期间静音手柄麦克风",p.MuteMic,v=>p.MuteMic=v);
        Hint(Page,"滑到最左端可保留原音量。切换方案或退出时会尝试还原。");
        }
        if(Tab==4){
        diag=new(){TextWrapping=TextWrapping.Wrap};readings=new(){TextWrapping=TextWrapping.Wrap};
        ComponentPanel();
        Header(Page,"全局接管");
        managedState=new(){TextWrapping=TextWrapping.Wrap};
        Page.Children.Add(managedState);
        Hint(Page,"虚拟手柄连接后隐藏实体手柄。连接失败时尝试 XInput。直连、键盘、暂停或退出时恢复。");
        ButtonRow(Page,app.Manage?"关闭全局接管":"开启全局接管",()=>{
            if(!app.Manage && !App.Testing){
                if(!Takeover.Available())throw new IOException("请先安装 HidHide，关闭其配置器并确认没有开启反向名单。");
                if(Shell.MessageBox(App.Handle(window),"允许 ControllerHelper 调整 HidHide 规则，隐藏当前实体手柄并允许本程序访问？已有白名单程序仍可访问。已连接的游戏可能需要重启。","全局接管",0x134)!=6)return;
            }
            app.SetManage(!app.Manage);
        });
        ButtonRow(Page,"获取 HidHide 官方安装程序 ↗",()=>{
            if(!App.Testing)Process.Start(new ProcessStartInfo("https://github.com/nefarius/HidHide/releases/latest"){UseShellExecute=true});
        });
        Header(Page,"DSE / DS5 虚拟手柄");
        Hint(Page,"DSE 和 DS5 需要管理员权限。安装 HIDMaestro 会添加受信任的签名证书。");
        ButtonRow(Page,"安装 HIDMaestro 驱动…",()=>{
            if(App.Testing)return;
            if(Shell.MessageBox(App.Handle(window),"继续将请求管理员权限。确认后安装 HIDMaestro 驱动和本机签名证书。","安装虚拟手柄驱动",0x134)!=6)return;
            using var setup=Process.Start(new ProcessStartInfo(Environment.ProcessPath!,"--install-sony"){UseShellExecute=true,Verb="runas"});
        });
        if(!app.Manage){
        Header(Page,"输入与兼容性");
        Toggle(Page,"虚拟输出时尝试独占实体手柄",p.Exclusive,v=>{p.Exclusive=v;app.RefreshInfo();});
        Hint(Page,"独占可减少重复输入。已被占用时自动退回共享读取，暂停或退出会释放独占。");
        }
        Header(Page,"设备状态");
        Page.Children.Add(diag);
        Header(Page,"输入与映射预览");
        Page.Children.Add(readings);
        Hint(Page,"游戏仍收到重复输入时，检查 HidHide 和 Steam Input，再重启游戏。");
        ButtonRow(Page,"打开配置与日志目录",()=>{
            Directory.CreateDirectory(Settings.Folder);
            Process.Start(new ProcessStartInfo(Settings.Folder){UseShellExecute=true});
        });
        ButtonRow(Page,"打开 HidHide 配置或官方说明",()=>{
            string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"Nefarius Software Solutions\HidHide\x64\HidHideClient.exe");
            Process.Start(new ProcessStartInfo(File.Exists(path)?path:"https://docs.nefarius.at/projects/HidHide/Simple-Setup-Guide/"){UseShellExecute=true});
        });
        }
        if(preferences && Tab!=6)GroupSettings();
        if(Tab==4)app.RefreshInfo();
        Scroll.ChangeView(null,0,null,true);
        Rise(Page);
    }
}