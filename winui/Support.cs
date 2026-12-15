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
        var link=new HyperlinkButton{Content=caption,NavigateUri=new Uri(address),Padding=new Thickness(0,4,0,4)};
        ToolTipService.SetToolTip(link,address);
        return link;
    }
    void SupportPage(){
        UpdateControls();
        Header(Page,"GitHub");
        Page.Children.Add(new StackPanel{Orientation=Orientation.Horizontal,Spacing=24,Children={
            ProjectLink("项目主页 ↗",Repository),ProjectLink("提交问题 ↗",NewIssue)
        }});
        Hint(Page,"复制环境信息，点「提交问题」，粘贴后补充复现步骤、预期结果和实际表现。");
        var copy=new Button{Content="复制环境信息",Style=(Style)Application.Current.Resources["AccentButtonStyle"]};
        var copied=new TextBlock{VerticalAlignment=VerticalAlignment.Center,Opacity=.8};
        Page.Children.Add(new StackPanel{Orientation=Orientation.Horizontal,Spacing=12,Children={copy,copied}});
        Hint(Page,"包含系统、版本、手柄、驱动和当前输出，不含应用名、路径或操作记录。");
        copy.Click+=async (_,_)=>await Guard(async ()=>{
            copy.IsEnabled=false;
            copied.Text="正在读取…";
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
        Header(Page,"导出调试包");
        Hint(Page,"ZIP 包含环境信息、设备和驱动、运行状态、全部方案设置，以及现有的程序和安装日志。");
        var events=new CheckBox{Content="附带手柄操作和映射输出",IsChecked=true};
        var original=new CheckBox{Content="保留程序和安装日志原文（不遮盖个人信息）"};
        Page.Children.Add(events);
        Hint(Page,"记录最近 10,000 条变化，含精确时间和映射的键盘按键。清空日志或收起所有面板后删除。");
        Page.Children.Add(original);
        var note=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=13,Opacity=.85};
        void Privacy()=>note.Text=original.IsChecked==true?
            "原文可能包含用户名、文件路径和设备标识。请勿直接上传到公开 Issue。":
            "默认遮盖日志中的常见路径和设备标识。文件只保存在本机，请检查后再分享。";
        Privacy();original.Click+=(_,_)=>Privacy();
        Page.Children.Add(note);
        var export=DebugExport=new Button{Content="选择文件夹并导出…"};
        var result=new TextBlock{TextWrapping=TextWrapping.Wrap,IsTextSelectionEnabled=true};
        export.Click+=async (_,_)=>await Guard(async ()=>{
            export.IsEnabled=events.IsEnabled=original.IsEnabled=false;
            result.Text="";
            try{
                var folder=await DebugFolder().PickSingleFolderAsync();
                if(string.IsNullOrEmpty(folder?.Path))return;
                result.Text="正在打包…";
                result.Text="已保存到 "+await ExportDebug(folder.Path,events.IsChecked==true,original.IsChecked==true);
            }catch(Exception e){result.Text="导出失败："+e.Message;}
            finally{export.IsEnabled=events.IsEnabled=original.IsEnabled=true;}
        });
        Page.Children.Add(export);Page.Children.Add(result);
        Hint(Page,"Windows x64   ·   WinUI 3");
    }
}
