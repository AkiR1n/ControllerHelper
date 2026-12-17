using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;
namespace ControllerHelper;

public partial class App
{
    readonly UISettings systemColors=new();
    internal bool SystemDark=>systemColors.GetColorValue(UIColorType.Background).R<128;
    Color? desktopColor,pictureColor;
    string desktopKey="";
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern bool SystemParametersInfo(uint action,uint size,StringBuilder data,uint flags);
    internal static Color Extract(Wallpaper image){
        var pixels=image.Pixels;
        long r=0,g=0,b=0,total=0;
        int stride=4*Math.Max(1,pixels.Length/4/30000);
        for(int i=0;i<pixels.Length;i+=stride){
            if(pixels[i+3]<200)continue;
            int red=pixels[i+2],green=pixels[i+1],blue=pixels[i];
            int range=Math.Max(red,Math.Max(green,blue))-Math.Min(red,Math.Min(green,blue));
            int weight=12+range*range;
            total+=weight;r+=red*weight;g+=green*weight;b+=blue*weight;
        }
        return total==0?Microsoft.UI.Colors.SlateBlue:Color.FromArgb(255,(byte)(r/total),(byte)(g/total),(byte)(b/total));
    }
    internal Color Accent=>Look.Palette switch{
        1 when desktopColor!=null=>desktopColor.Value,
        2 when pictureColor!=null=>pictureColor.Value,
        3=>Color.FromArgb(255,(byte)(Look.Custom>>16),(byte)(Look.Custom>>8),(byte)Look.Custom),
        _=>systemColors.GetColorValue(dark?UIColorType.AccentLight2:UIColorType.AccentDark1)
    };
    internal async System.Threading.Tasks.Task RefreshPalette(){
        if(Look.FollowSystem && SystemDark!=dark)await SwitchTheme(SystemDark);
        if(Look.Palette==1){
            try{
                var buffer=new StringBuilder(1024);
                SystemParametersInfo(0x73,1024,buffer,0);
                var path=buffer.ToString();
                string key=string.IsNullOrEmpty(path)?"":path+File.GetLastWriteTimeUtc(path).Ticks;
                if(key!=desktopKey){
                    desktopKey=key;desktopColor=null;
                    if(File.Exists(path)){
                        var image=await Wallpaper.Read(path);
                        if(key==desktopKey)desktopColor=Extract(image);
                    }
                }
            }catch{desktopKey="";desktopColor=null;}
        }
        if(!quitting && (companion.appliedColor!=Accent)){
            companion.ApplyAccent();
        }
    }
}
public sealed partial class Dashboard
{
    internal Color? appliedColor;
    static readonly string[] PaletteKeys=["SliderTrackValueFill",
        "SliderTrackValueFillPointerOver",
        "SliderTrackValueFillPressed",
        "SliderThumbBackground",
        "ToggleSwitchFillOn",
        "ToggleSwitchFillOnPointerOver",
        "ToggleSwitchFillOnPressed",
        "ToggleSwitchStrokeOn",
        "ToggleSwitchStrokeOnPointerOver",
        "ToggleSwitchStrokeOnPressed",
        "SelectorBarItemSelectedBorderBrush",
        "AccentButtonBackground",
        "AccentButtonBackgroundPointerOver",
        "AccentButtonBackgroundPressed",
        "ToggleSwitchKnobFillOn",
        "ToggleSwitchKnobFillOnPointerOver",
        "ToggleSwitchKnobFillOnPressed",
        "AccentButtonForeground",
        "AccentButtonForegroundPointerOver",
        "AccentButtonForegroundPressed"];
    Border? swatch;
    internal static Color AccentInk(Color color){
        static double Linear(byte channel){
            double c=channel/255d;
            return c<=.04045?c/12.92:Math.Pow((c+.055)/1.055,2.4);
        }
        double l=.2126*Linear(color.R)+.7152*Linear(color.G)+.0722*Linear(color.B);
        return (l+.05)*(l+.05)>.0525?Microsoft.UI.Colors.Black:Microsoft.UI.Colors.White;
    }
    internal void ApplyAccent(){
        var color=app.Accent;
        bool isDark=RequestedTheme==ElementTheme.Dark;
        Color hover=ProtocolTheme.Mix(color,isDark?Microsoft.UI.Colors.White:Microsoft.UI.Colors.Black,0.10);
        Color pressed=ProtocolTheme.Mix(color,isDark?Microsoft.UI.Colors.Black:Microsoft.UI.Colors.White,0.14);
        var accent=new SolidColorBrush(color);
        var ink=AccentInk(color);
        var pressedInk=Color.FromArgb(204,ink.R,ink.G,ink.B);
        if(appliedColor!=color){
            foreach(string key in PaletteKeys){
                Color c;
                if(key.StartsWith("ToggleSwitchKnob") || key.StartsWith("AccentButtonForeground"))
                    c=key.EndsWith("Pressed")?pressedInk:ink;
                else if(key.EndsWith("PointerOver"))
                    c=hover;
                else if(key.EndsWith("Pressed"))
                    c=pressed;
                else
                    c=color;
                ((SolidColorBrush)Resources[key]).Color=c;
            }
            appliedColor=color;
        }
        if(swatch!=null)swatch.Background=accent;
    }
    void PaletteControls(Panel? host=null){
        var target=host??Page;
        var look=app.Look;
        var panel=new Grid{ColumnSpacing=8};
        panel.ColumnDefinitions.Add(new());panel.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        var choice=new PageComboBox{ItemsSource=new[]{"Windows 主题色","桌面壁纸取色","软件背景图取色","自选颜色"},SelectedIndex=look.Palette,HorizontalAlignment=HorizontalAlignment.Stretch};
        swatch=new Border{Width=28,Height=18,CornerRadius=new(4),Background=new SolidColorBrush(app.Accent)};
        var custom=new Button{Content=swatch};
        ToolTipService.SetToolTip(custom,"选择自定义主题色");
        Grid.SetColumn(custom,1);panel.Children.Add(choice);panel.Children.Add(custom);
        Row(target,"交互主题色",128,panel);
        choice.SelectionChanged+=async (_,_)=>{
            if(choice.SelectedIndex<0)return;
            look.Palette=choice.SelectedIndex;app.ApplyAppearance();await app.RefreshPalette();
        };
        custom.Click+=async (_,_)=>await Guard(async ()=>{
            var picker=new ColorPicker{Color=app.Accent,IsAlphaEnabled=false,IsAlphaSliderVisible=false,IsAlphaTextInputVisible=false};
            var dialog=new ContentDialog{Title="选择主题色",XamlRoot=XamlRoot,RequestedTheme=RequestedTheme,Content=picker,PrimaryButtonText="应用",CloseButtonText="取消"};
            if(await dialog.ShowAsync()!=ContentDialogResult.Primary)return;
            var c=picker.Color;look.Custom=(uint)(c.R<<16|c.G<<8|c.B);
            look.Palette=3;choice.SelectedIndex=3;app.ApplyAppearance();
        });
        Hint(target,"交互主题色仅用于滑块与选中焦点，不改变双圆协议语义色。");
    }
}
