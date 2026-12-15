using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

namespace ControllerHelper;

// Let unhandled wheel input bubble to the surrounding ScrollViewer. The open
// popup owns its own ScrollViewer, so long lists can still scroll.
public sealed class PageComboBox : ComboBox
{
    public PageComboBox(){
        DefaultStyleKey=typeof(ComboBox);
        CornerRadius=new(8);
        MinHeight=32;
        VerticalContentAlignment=VerticalAlignment.Center;
        DropDownOpened+=(_,_)=>{
            if(GetTemplateChild("PopupBorder") is Border border)border.CornerRadius=new(8);
        };
    }
    protected override void OnPointerWheelChanged(PointerRoutedEventArgs e) { }
}
public sealed class PageSlider : Slider
{
    public PageSlider(){DefaultStyleKey=typeof(Slider);}
    protected override void OnPointerWheelChanged(PointerRoutedEventArgs e) { }
}

public sealed class KeyVisual
{
    public string Name { get; }
    readonly string path;
    internal Microsoft.UI.Xaml.Shapes.Path CreatePath()=>(Microsoft.UI.Xaml.Shapes.Path)XamlReader.Load(
        $"<Path xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Width='20' Height='20' StrokeThickness='1.8' StrokeLineJoin='Round' StrokeStartLineCap='Round' StrokeEndLineCap='Round' Data='{path}'/>");
    public Brush? Color { get; }
    public KeyVisual(string name){
        Name=name;
        const string circle="M10,2 A8,8 0 1 1 10,18 A8,8 0 1 1 10,2 Z";
        path=(name.StartsWith("Fn ")?name:name.Split(' ')[0]) switch {
            "□"=>"M3,3 H17 V17 H3 Z",
            "×"=>"M3,3 L17,17 M17,3 L3,17",
            "○"=>circle,
            "△"=>"M10,2 L18,17 H2 Z",
            "↑"=>"M3,10 L10,3 L17,10 M10,3 V18",
            "↓"=>"M3,10 L10,17 L17,10 M10,17 V2",
            "←"=>"M10,3 L3,10 L10,17 M3,10 H18",
            "→"=>"M10,3 L17,10 L10,17 M17,10 H2",
            "A"=>circle+" M6.5,14 L10,6 L13.5,14 M8,11 H12",
            "B"=>circle+" M8,6 V14 H11 A2,2 0 0 0 11,10 H8 H11 A2,2 0 0 0 11,6 Z",
            "X"=>circle+" M7,6 L13,14 M7,14 L13,6",
            "Y"=>circle+" M7,6 L10,10 L13,6 M10,10 V14",
            "L1" or "LB"=>"M2,15 V11 Q2,5 10,5 H18 V15 Z",
            "R1" or "RB"=>"M18,15 V11 Q18,5 10,5 H2 V15 Z",
            "L2" or "LT"=>"M3,17 L4,7 Q5,2 13,2 L16,17 Z",
            "R2" or "RT"=>"M17,17 L16,7 Q15,2 7,2 L4,17 Z",
            "LS" or "L3"=>circle+" M10,6 A4,4 0 1 1 10,14 A4,4 0 1 1 10,6 Z M3,10 H6",
            "RS" or "R3"=>circle+" M10,6 A4,4 0 1 1 10,14 A4,4 0 1 1 10,6 Z M14,10 H17",
            "静音键"=>"M4,9 Q4,16 10,16 H12 M10,16 V19 M7,6 V5 A3,3 0 0 1 13,5 V9 M2,2 L18,18",
            "触板左按"=>"M1,4 H19 L17,16 H3 Z M6,7 V13",
            "触板右按"=>"M1,4 H19 L17,16 H3 Z M14,7 V13",
            "触板按下"=>"M1,4 H19 L17,16 H3 Z M8,10 H12",
            "创建" or "Share"=>"M4,11 V17 H16 V11 M10,13 V2 M6,6 L10,2 L14,6",
            "选项" or "Start"=>"M3,5 H17 M3,10 H17 M3,15 H17",
            "Back"=>"M7,7 H17 V17 H7 Z M4,13 H2 V2 H13 V4",
            "PS" or "Guide"=>"M2,9 L10,2 L18,9 V17 H12 V12 H8 V17 H2 Z",
            "左背键"=>"M5,3 Q16,4 12,17 L6,14 Z",
            "右背键"=>"M15,3 Q4,4 8,17 L14,14 Z",
            "Fn 左"=>"M2,13 V6 Q2,3 5,3 H15 Q18,3 18,6 V13 Q10,21 2,13 Z M11,7 L8,10 L11,13",
            "Fn 右"=>"M2,13 V6 Q2,3 5,3 H15 Q18,3 18,6 V13 Q10,21 2,13 Z M9,7 L12,10 L9,13",
            "无长按"=>"M5,5 A7,7 0 1 0 16,6 M10,1 V3 M10,7 V11 L13,13 M2,2 L18,18",
            "关闭组合层"=>"M2,7 L10,2 L18,7 L10,12 Z M2,12 L10,17 L18,12 M2,2 L18,18",
            "沿用普通"=>"M3,9 H13 A4,4 0 0 1 13,17 H9 M8,4 L3,9 L8,14",
            _=>circle+" M5,15 L15,5"
        };

        uint rgb=name.Split(' ')[0] switch {
            "□"=>0xe163a9,"×" or "X"=>0x428cee,"○" or "B"=>0xf05c5c,
            "△" or "A"=>0x15ab87,"Y"=>0xd79b15,_=>0u
        };
        if(rgb!=0)Color=new SolidColorBrush(Windows.UI.Color.FromArgb(255,(byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb));
    }
    // Use the actual path bounds so asymmetric symbols also sit on the tile centre.
    internal Canvas Icon(){
        var canvas=new Canvas{Width=22,Height=22,IsHitTestVisible=false};
        var shape=CreatePath();
        var bounds=shape.Data.Bounds;
        Canvas.SetLeft(shape,11-bounds.X-bounds.Width/2);
        Canvas.SetTop(shape,11-bounds.Y-bounds.Height/2);
        canvas.Children.Add(shape);
        void Paint()=>shape.Stroke=Color??new SolidColorBrush(canvas.ActualTheme==ElementTheme.Dark?Microsoft.UI.Colors.White:Microsoft.UI.Colors.Black);
        canvas.ActualThemeChanged+=(_,_)=>Paint();
        Paint();
        return canvas;
    }
    public override string ToString()=>Name;
}
