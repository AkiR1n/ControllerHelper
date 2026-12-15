using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ControllerHelper;

public sealed partial class OperationLog : UserControl
{
    long revision=-1;
    internal bool Aligned=>LeftRows.ActualWidth>0 && Math.Abs(LeftRows.ActualWidth-RightRows.ActualWidth)<1 &&
        LeftRows.ActualHeight==RightRows.ActualHeight && Arrows.ActualHeight==LeftRows.ActualHeight && Times.ActualHeight==LeftRows.ActualHeight && LatestArrow=="→";
    internal string LatestTime=>((TextBlock)Times.Children[newest]).Text;
    int newest;
    internal string LatestArrow=>((TextBlock)Arrows.Children[newest]).Text;
    internal string Latest(bool output)=>((TextBlock)(output?RightRows:LeftRows).Children[newest]).Text;
    public OperationLog(){InitializeComponent();}
    internal void SetInk(Brush ink){Foreground=ink;}
    internal void Setup(bool large){
        foreach(var panel in new[]{LeftRows,Arrows,RightRows,Times})
            for(int i=0;i<(large?6:3);i++)
                panel.Children.Add(new TextBlock{FontSize=panel==Times?12:13,Height=21,TextTrimming=TextTrimming.CharacterEllipsis});
    }
    internal void Render(InputEvents events,Status status){
        var entries=events.Entries;
        if(entries.Count==0)Empty.Text=status.Released?"已停止采集":status.Raw==null?"等待连接手柄":"等待手柄输入";
        if(revision==events.Revision)return;
        revision=events.Revision;
        bool empty=entries.Count==0;
        Empty.Visibility=empty?Visibility.Visible:Visibility.Collapsed;
        int n=LeftRows.Children.Count;
        int start=Math.Max(0,entries.Count-n);
        newest=Math.Max(0,entries.Count-start-1);
        for(int i=0;i<n;i++){
            int index=start+i;
            var entry=index<entries.Count?entries[index]:null;
            void Set(StackPanel panel,string? value){
                var cell=(TextBlock)panel.Children[i];
                cell.Text=value??"";
                cell.Opacity=value=="—"?.46:index==entries.Count-1?1:.81;
            }
            Set(LeftRows,entry?.Raw);Set(Arrows,entry==null?"":"→");Set(RightRows,entry?.Mapped);Set(Times,entry?.Time);
        }
    }
}
