using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using Windows.ApplicationModel.DataTransfer;

namespace ControllerHelper;

public sealed partial class Dashboard
{
    internal DebugReport Snapshot(bool bundle,bool operations){
        var profile=app.active??app.Config.Profiles[0];
        var history=operations && bundle?app.Events.Snapshot():default;
        return new(app.engine?.Current??new Status(),profile.Copy() with{Exe=""},
            app.Config.Profiles.IndexOf(profile),app.index,app.Paused,app.Manage,app.Config.Auto,
            app.Config.KeepRunning,app.AlwaysAdmin,app.engine?.GameBarFocused==true,app.Triggers,
            ActualTheme.ToString(),XamlRoot?.RasterizationScale??1,
            bundle?DebugReport.SettingsSnapshot(app):null,history.Rows,history.Dropped);
    }
    internal Task<string> ExportDebug(string folder,bool operations=true,bool original=false){
        var snapshot=Snapshot(true,operations);
        return Task.Run(()=>snapshot.Export(folder,App.Testing?null:Settings.Folder,original));
    }
    internal FolderPicker DebugFolder()=>new(window.AppWindow.Id);
    internal Button? DebugExport;
    internal const string Slug="ExusiaiSkraCovenant/ControllerHelper";
    internal const string Repository="https://github.com/"+Slug;
    internal const string NewIssue=Repository+"/issues/new";
    static HyperlinkButton ProjectLink(string caption,string address){
        var link=new HyperlinkButton{NavigateUri=new Uri(address),Padding=new(9,0,9,0),MinHeight=32,
            VerticalContentAlignment=VerticalAlignment.Center,CornerRadius=new(8),
            Content=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6,Children={
                new TextBlock{Text=caption,VerticalAlignment=VerticalAlignment.Center},
                new FontIcon{Glyph="\uE8A7",FontSize=11,VerticalAlignment=VerticalAlignment.Center}}}};
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(link,caption);
        ToolTipService.SetToolTip(link,address);
        return link;
    }
    StackPanel SupportGroup(string title,string glyph,FrameworkElement? trailing=null){
        var group=new StackPanel{Spacing=7};
        var titleLeft=new StackPanel{Orientation=Orientation.Horizontal,Spacing=9,Children={
            new FontIcon{Glyph=glyph,FontSize=16,VerticalAlignment=VerticalAlignment.Center},
            new TextBlock{Text=title,FontSize=16,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center}}};
        if(trailing==null){
            group.Children.Add(titleLeft);
        }else{
            var head=new Grid{ColumnSpacing=8};
            head.ColumnDefinitions.Add(new());
            head.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            head.Children.Add(titleLeft);
            Grid.SetColumn(trailing,1);
            head.Children.Add(trailing);
            group.Children.Add(head);
        }
        Page.Children.Add(new Border{Style=(Style)Resources["Card"],Child=group});
        return group;
    }
    void SupportPage(){
        ThemePage();
        UpdateControls();
        var feedback=SupportGroup("反馈与调试","\uE8F2");
        var copy=new Button{Content="复制环境信息",Style=(Style)Application.Current.Resources["AccentButtonStyle"]};
        var copied=new TextBlock{VerticalAlignment=VerticalAlignment.Center,FontSize=12,Opacity=.8,Visibility=Visibility.Collapsed};
        feedback.Children.Add(new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,Children={
            copy,ProjectLink("提交问题",NewIssue),ProjectLink("项目主页",Repository)}});
        feedback.Children.Add(copied);
        copy.Click+=async (_,_)=>await Guard(async ()=>{
            copy.IsEnabled=false;
            copied.Visibility=Visibility.Visible;copied.Text="正在读取…";
            try{
                var report=Snapshot(false,false);
                var summary=await Task.Run(()=>report.Summary(Components.Read()));
                var data=new DataPackage();
                data.SetText(summary);
                Clipboard.SetContent(data);
                Clipboard.Flush();
                copied.Text="已复制，不含路径与按键记录";
            }catch{copied.Text="无法复制，请重试。";}
            finally{copy.IsEnabled=true;}
        });

        var bundle=new StackPanel{Spacing=6};
        var events=new CheckBox{Content="附带手柄按键记录",IsChecked=true,HorizontalAlignment=HorizontalAlignment.Left};
        var original=new CheckBox{Content="保留日志原文（含路径与设备标识）",HorizontalAlignment=HorizontalAlignment.Left};
        bundle.Children.Add(events);
        bundle.Children.Add(original);
        var note=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=12,Opacity=.76};
        void Privacy()=>note.Text=original.IsChecked==true?
            "原文含用户名与路径，请勿直接发到公开页面。":
            "默认遮盖常见路径与设备标识，仅保存到本机。";
        Privacy();original.Click+=(_,_)=>Privacy();
        bundle.Children.Add(note);
        var export=DebugExport=new Button{Content="导出调试包（ZIP）…"};
        var result=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=12,IsTextSelectionEnabled=true,Visibility=Visibility.Collapsed};
        export.Click+=async (_,_)=>await Guard(async ()=>{
            export.IsEnabled=events.IsEnabled=original.IsEnabled=false;
            result.Visibility=Visibility.Collapsed;result.Text="";
            try{
                var folder=await DebugFolder().PickSingleFolderAsync();
                if(string.IsNullOrEmpty(folder?.Path))return;
                result.Text="正在打包…";
                result.Text="已保存到 "+await ExportDebug(folder.Path,events.IsChecked==true,original.IsChecked==true);
            }catch(Exception e){result.Text="导出失败："+e.Message;}
            finally{result.Visibility=result.Text.Length==0?Visibility.Collapsed:Visibility.Visible;export.IsEnabled=events.IsEnabled=original.IsEnabled=true;}
        });
        bundle.Children.Add(export);bundle.Children.Add(result);
        feedback.Children.Add(new Expander{
            Header="导出调试包",
            HorizontalAlignment=HorizontalAlignment.Stretch,
            HorizontalContentAlignment=HorizontalAlignment.Stretch,
            Content=bundle
        });
    }
}
