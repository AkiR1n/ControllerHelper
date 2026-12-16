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
        var feedback=SupportGroup("GitHub 反馈","\uE8F2");
        var copy=new Button{Content="复制环境信息",Style=(Style)Application.Current.Resources["AccentButtonStyle"]};
        var copied=new TextBlock{VerticalAlignment=VerticalAlignment.Center,Opacity=.8};
        Hint(feedback,"提交问题时，请粘贴环境信息并说明复现步骤。环境信息不含应用名、路径和操作记录。");
        feedback.Children.Add(new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,Children={
            copy,ProjectLink("提交问题",NewIssue),ProjectLink("项目主页",Repository)}});
        copied.Visibility=Visibility.Collapsed;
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
                copied.Text="已复制，可粘贴到 Issue";
            }catch{copied.Text="无法复制，请重试。";}
            finally{copy.IsEnabled=true;}
        });
        var bundle=SupportGroup("导出调试包","\uE8B7");
        Hint(bundle,"ZIP 包含环境、设备和驱动信息、运行状态、全部方案设置，以及程序和安装日志。");
        var events=new CheckBox{Content="附带手柄操作和映射输出",IsChecked=true,HorizontalAlignment=HorizontalAlignment.Left};
        var original=new CheckBox{Content="保留日志原文（含个人信息）",HorizontalAlignment=HorizontalAlignment.Left};
        bundle.Children.Add(events);
        bundle.Children.Add(new TextBlock{Margin=new(28,-6,0,0),FontSize=12,Opacity=.75,TextWrapping=TextWrapping.Wrap,
            Text="最多 10,000 条，含精确时间与映射的键盘按键。清空日志或收起所有面板后删除。"});
        bundle.Children.Add(original);
        var note=new TextBlock{Margin=new(28,-6,0,2),TextWrapping=TextWrapping.Wrap,FontSize=12,Opacity=.8};
        void Privacy()=>note.Text=original.IsChecked==true?
            "原文可能包含用户名、文件路径和设备标识。请勿直接上传到公开 Issue。":
            "默认遮盖日志中的常见路径和设备标识。文件只保存在本机，请检查后再分享。";
        Privacy();original.Click+=(_,_)=>Privacy();
        bundle.Children.Add(note);
        var export=DebugExport=new Button{Content="选择文件夹并导出…"};
        var result=new TextBlock{TextWrapping=TextWrapping.Wrap,IsTextSelectionEnabled=true,Visibility=Visibility.Collapsed};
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
    }
}
