using System;
using System.Numerics;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media.Imaging;
namespace ControllerHelper;

public partial class App
{
    bool switching;
    internal async Task SwitchTheme(bool value){
        if(switching || value==dark)return;
        switching=true;
        try{
            if(!Testing && !new Windows.UI.ViewManagement.UISettings().AnimationsEnabled){
                SetTheme(value);return;
            }
            await Task.WhenAll(compact.SnapshotTheme(),full.SnapshotTheme());
            if(quitting)return;
            var a=compact.RevealTheme();
            var b=full.RevealTheme();
            SetTheme(value);
            await Task.WhenAll(a,b);
        }catch(Exception e){
            if(!quitting && value!=dark)SetTheme(value);
            if(Testing)throw;
            Log.Write("切换动画："+e.Message);
        }finally{
            compact.EndReveal();full.EndReveal();switching=false;
        }
    }
}
public sealed partial class Dashboard
{
    internal bool Revealing=>OldTheme.Source!=null;
    internal async Task SnapshotTheme(){
        if(!window.AppWindow.IsVisible || !Root.IsLoaded || Root.ActualWidth<1)return;
        var image=new RenderTargetBitmap();
        await image.RenderAsync(Root);
        OldTheme.Source=image;
    }
    internal async Task RevealTheme(){
        if(!Revealing)return;
        var visual=ElementCompositionPreview.GetElementVisual(Root);
        var compositor=visual.Compositor;
        var p=ThemeGlyph.TransformToVisual(Root).TransformPoint(new(ThemeGlyph.ActualWidth/2,ThemeGlyph.ActualHeight/2));
        double x=Math.Max(p.X,Root.ActualWidth-p.X),y=Math.Max(p.Y,Root.ActualHeight-p.Y);
        var circle=compositor.CreateEllipseGeometry();
        circle.Center=new Vector2((float)p.X,(float)p.Y);
        circle.Radius=new Vector2(1);
        visual.Clip=compositor.CreateGeometricClip(circle);
        var animation=compositor.CreateVector2KeyFrameAnimation();
        animation.InsertKeyFrame(0,new Vector2(1));
        animation.InsertKeyFrame(1,new Vector2((float)Math.Sqrt(x*x+y*y)+3),
            compositor.CreateCubicBezierEasingFunction(new(.22f,.06f),new(.18f,1)));
        animation.Duration=TimeSpan.FromMilliseconds(460);
        circle.StartAnimation("Radius",animation);
        await Task.Delay(495);
    }
    internal void EndReveal(){
        if(!Revealing)return;
        ElementCompositionPreview.GetElementVisual(Root).Clip=null;
        OldTheme.Source=null;
    }
}
