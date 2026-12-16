using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace ControllerHelper;

public sealed partial class Dashboard
{
    const double Reach=108;
    sealed class LightTile
    {
        internal readonly Border Tile=new(){BorderThickness=new(1)};
        internal readonly RadialGradientBrush Face=new(),Edge=new();
        internal LightTile(bool dark){
            var color=dark?Color.FromArgb(255,218,239,255):Color.FromArgb(255,24,105,201);
            void Stops(RadialGradientBrush brush,byte alpha){
                brush.GradientStops.Add(new(){Color=Color.FromArgb(alpha,color.R,color.G,color.B),Offset=0});
                brush.GradientStops.Add(new(){Color=Color.FromArgb(0,color.R,color.G,color.B),Offset=1});
            }
            Stops(Face,dark?(byte)32:(byte)22);
            Stops(Edge,dark?(byte)146:(byte)112);
            Tile.BorderBrush=Edge;
        }
        internal void Position(Rect r,Point p,CornerRadius radius,bool fill){
            Canvas.SetLeft(Tile,r.X);Canvas.SetTop(Tile,r.Y);
            Tile.Width=r.Width;Tile.Height=r.Height;Tile.CornerRadius=radius;
            Tile.Background=fill?Face:null;
            void Move(RadialGradientBrush brush,double distance){
                brush.Center=brush.GradientOrigin=new((p.X-r.X)/r.Width,(p.Y-r.Y)/r.Height);
                brush.RadiusX=distance/r.Width;brush.RadiusY=distance/r.Height;
            }
            Move(Edge,Reach);
            if(fill)Move(Face,80);
            Tile.Visibility=Visibility.Visible;
        }
    }
    readonly List<LightTile> lights=new();
    readonly Windows.UI.ViewManagement.AccessibilitySettings access=new();
    bool litDark,allowLight,queuedLight;
    Point? pointer;
    void ConnectLight(){
        Root.AddHandler(PointerMovedEvent,new PointerEventHandler((_,e)=>{
            if(!allowLight || e.Pointer.PointerDeviceType!=Microsoft.UI.Input.PointerDeviceType.Mouse)return;
            pointer=e.GetCurrentPoint(Root).Position;
            if(queuedLight)return;
            queuedLight=DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>{
                queuedLight=false;
                if(pointer is Point p && IsLoaded)ShowLight(p);
            });
        }),true);
        Root.PointerExited+=(_,_)=>HideLight();
        Root.SizeChanged+=(_,_)=>HideLight();
        Scroll.ViewChanged+=(_,_)=>HideLight();
        DeviceScroll.ViewChanged+=(_,_)=>HideLight();
        Page.SizeChanged+=(_,_)=>HideLight();
        Root.AddHandler(PointerWheelChangedEvent,new PointerEventHandler((_,_)=>HideLight()),true);
        window.Activated+=(_,e)=>{if(e.WindowActivationState==WindowActivationState.Deactivated)HideLight();};
    }
    void ConfigureLight(bool enabled,bool dark){
        allowLight=enabled && !access.HighContrast;
        if(!allowLight || dark!=litDark){
            HideLight();lights.Clear();Glow.Children.Clear();litDark=dark;
        }
    }
    internal void HideLight(){pointer=null;Glow.Opacity=0;}
    // Only outline controls whose visible surface fills their hit rectangle.
    internal static bool LightSurface(DependencyObject item)=>
        item is Button or ComboBox || item is ToggleButton and not (CheckBox or RadioButton);
    // Walk only application-owned layout containers. Native rectangle hit tests against
    // rounded borders can crash inside WinUI. Never inspect templates, popups or Glow.
    readonly List<FrameworkElement> nearby=new();
    void CollectLightSurfaces(FrameworkElement element,Rect area){
        if(element==Glow || element==Art || !element.IsLoaded || element.Visibility!=Visibility.Visible ||
            !element.IsHitTestVisible || element.ActualWidth<1 || element.ActualHeight<1)return;
        bool card=element==DeviceCard || element==ProfileCard || element==Editor;
        if(!card && !LightSurface(element) && element is not (Panel or ScrollViewer or Border))return;
        var rect=element.TransformToVisual(Root).TransformBounds(new(0,0,element.ActualWidth,element.ActualHeight));
        if(rect.Right<area.Left || rect.Left>area.Right || rect.Bottom<area.Top || rect.Top>area.Bottom)return;
        if(card || LightSurface(element))nearby.Add(element);
        if(element is Panel panel){
            foreach(var child in panel.Children)
                if(child is FrameworkElement target)CollectLightSurfaces(target,area);
        }else if(element is Border {Child:FrameworkElement inner})CollectLightSurfaces(inner,area);
        else if(element is ScrollViewer {Content:FrameworkElement content})CollectLightSurfaces(content,area);
    }
    internal int ShowLight(Point p){
        if(!allowLight || access.HighContrast || app.Busy){HideLight();return 0;}
        int count=0;
        Rect Viewport(FrameworkElement view)=>view.TransformToVisual(Root).TransformBounds(new(0,0,view.ActualWidth,view.ActualHeight));
        var left=Viewport(DeviceScroll);
        var right=editor?Viewport(Scroll):default;
        var near=new Rect(p.X-Reach,p.Y-Reach,Reach*2,Reach*2);
        nearby.Clear();
        CollectLightSurfaces(Root,near);
        foreach(var el in nearby){
            bool card=el is Border;
            if(el is Control {IsEnabled:false} || el.ActualWidth<12 || el.ActualHeight<12)continue;
            var rect=el.TransformToVisual(Root).TransformBounds(new(0,0,el.ActualWidth,el.ActualHeight));
            if(rect.Width<1 || rect.Height<1 || rect.X>Root.ActualWidth || rect.Y>Root.ActualHeight)continue;
            if(!card && el!=Quick && rect.Y<CaptionRow.ActualHeight && rect.Bottom>CaptionRow.ActualHeight)continue;
            // Glow is above both scroll viewers. Don't redraw a clipped control over a tab or footer.
            if(rect.X>=left.X-1 && rect.Right<=left.Right+1 && rect.Y<left.Bottom && rect.Bottom>left.Top &&
                (rect.Y<left.Top-1 || rect.Bottom>left.Bottom+1))continue;
            if(editor && !card && rect.Right>right.Left && rect.Left<right.Right && rect.Y<right.Bottom && rect.Bottom>right.Top &&
                (rect.Y<right.Top-1 || rect.Bottom>right.Bottom+1))continue;
            if(count==lights.Count){
                var next=new LightTile(litDark);
                lights.Add(next);Glow.Children.Add(next.Tile);
            }
            var corner=el is Control c?c.CornerRadius:((Border)el).CornerRadius;
            lights[count++].Position(rect,p,corner,!card && rect.Contains(p));
        }
        nearby.Clear();
        for(int i=count;i<lights.Count;i++)lights[i].Tile.Visibility=Visibility.Collapsed;
        Glow.Opacity=count>0?1:0;
        return count;
    }
    internal int LightDemo(){
        var anchor=Preferences;
        var point=anchor.TransformToVisual(Root).TransformPoint(new(anchor.ActualWidth-3,anchor.ActualHeight*.5));
        return ShowLight(point);
    }
}
