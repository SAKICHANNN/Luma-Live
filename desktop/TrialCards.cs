using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Documents;

namespace Luma;

public partial class Shell {
    static Brush ColorOf(string hex){
        var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();return brush;
    }
    static readonly Brush[] trialColors=[ColorOf("#366AF2"),ColorOf("#8F61EF"),ColorOf("#18A9A7"),ColorOf("#F48BAC")];
    static readonly Brush slate=ColorOf("#485D82"),navy=ColorOf("#183362"),amber=ColorOf("#945211");

    static TextBlock Line(string text,double font=12,Brush color=null,bool bold=false)=>new(){
        Text=text,FontSize=font,Foreground=color??slate,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
        VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis
    };

    static Button SmallButton(string label,string hint,bool active=true){
        var b=new Button{Content=label,ToolTip=hint,IsEnabled=active,FontSize=12,
            Padding=new Thickness(12,5,12,5),VerticalAlignment=VerticalAlignment.Center};
        AutomationProperties.SetName(b,hint);
        return b;
    }

    static readonly string[] partsLabel={"主图","增益图","主视频","副视频"};
    void PaintLegend(){
        TrialLegend.Inlines.Clear();
        for(int k=0;k<2+trialPhoto.videos;k++){
            TrialLegend.Inlines.Add(new Run((k==0?"":"    ")+"●  "){Foreground=trialColors[k]});
            TrialLegend.Inlines.Add(new Run(partsLabel[k]));
        }
    }

    StackPanel PartsList(Outcome r){
        string Method(int q)=>q==0?"原码流":q<0?$"自适应 ≥ {-q}":$"JPEG {q}";
        var list=new StackPanel{Margin=new Thickness(0,8,0,0)};
        for(int k=0;k<2+trialPhoto.videos;k++){
            string method=k==0?Method(r.PhotoQ):k==1?Method(r.GainQ):r.FrameCounts[k-2]+" 帧";
            var line=new DockPanel{Margin=new Thickness(0,3,0,2)};
            var value=Line($"{trialPhoto.sizes[k]/1e6:0.00} → {r.Parts[k]/1e6:0.00} MB",12,navy,true);
            value.ToolTip=$"{trialPhoto.sizes[k]:N0} → {r.Parts[k]:N0} 字节";
            DockPanel.SetDock(value,Dock.Right);line.Children.Add(value);
            line.Children.Add(Line("●  ",12,trialColors[k]));
            var name=Line(partsLabel[k],12,navy);
            name.Width=48;line.Children.Add(name);
            line.Children.Add(Line(method));
            list.Children.Add(line);
        }
        var gain=Line($"增益图 {r.GainW} × {r.GainH}   ·   节省 {1-(double)r.Bytes/trialPhoto.size:P1}");
        gain.Margin=new Thickness(0,5,0,0);list.Children.Add(gain);
        var exact=Line($"完整文件 {r.Bytes:N0} 字节");
        exact.ToolTip="包含封装和保留的附加数据";
        list.Children.Add(exact);
        return list;
    }

    static Grid Distribution(Outcome r){
        var bar=new Grid{Height=7,Margin=new Thickness(0,8,0,0),ToolTip=ResultNote(r)};
        string[] names={"主图","HDR 增益图","主视频","副视频"};
        for(int k=0;k<4;k++){
            if(r.Parts[k]==0)continue;
            bar.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(r.Parts[k],GridUnitType.Star)});
            var part=new Border{
                Background=trialColors[k],CornerRadius=new CornerRadius(4),Margin=new Thickness(0,0,1,0),
                ToolTip=$"{names[k]}  {ResultSize(r.Parts[k])}"
            };
            Grid.SetColumn(part,k);
            bar.Children.Add(part);
        }
        AutomationProperties.SetName(bar,ResultNote(r));
        return bar;
    }

    void DrawTrialRows(int running=-1){
        TrialRows.Children.Clear();
        for(int i=0;i<choices.Length;i++)TrialRows.Children.Add(TrialCard(i,i==running));
        UpdateTrialButtons();
    }

    Border TrialCard(int i,bool running){
        var row=choices[i];
        var o=row.Plan;
        var r=row.Result;
        string letter=Letter(i);
        string name=row.Custom?"自定":trialGroup switch{
            Group.Encoding=>EncodingName(o),
            Group.Shares=>new[]{"照片优先","均衡","实况优先"}[i],
            Group.Pixels=>o.rule!=0?o.GeometryLabel():o.edge==0?"原始像素":o.edge+" px",
            _=>WeightText(o)
        };
        var panel=new StackPanel();
        var box=new Border{CornerRadius=new CornerRadius(18),BorderThickness=new Thickness(1.3),
            Background=ColorOf(running?"#F0FFFFFF":"#A4FFFFFF"),BorderBrush=running?Brushes.RoyalBlue:Brushes.White,
            Margin=new Thickness(1,1,4,8),Padding=new Thickness(13,10,13,11),Child=panel};
        var header=new DockPanel();
        panel.Children.Add(header);
        var edit=SmallButton("调整","调整方案 "+letter,!trialWorking);
        edit.Click+=(_,_)=>EditChoice(i);
        DockPanel.SetDock(edit,Dock.Right);
        header.Children.Add(edit);
        if(r!=null){
            var more=SmallButton(row.Expanded?"收起":"明细","方案 "+letter+" 的保留明细",!trialWorking);
            more.Margin=new Thickness(0,0,5,0);
            DockPanel.SetDock(more,Dock.Right);header.Children.Add(more);
            more.Click+=(_,_)=>{
                row.Expanded=!row.Expanded;
                var fresh=TrialCard(i,false);
                TrialRows.Children.RemoveAt(i);TrialRows.Children.Insert(i,fresh);
                TrialRows.UpdateLayout();
                fresh.BringIntoView();
            };
        }
        if(r==null){
            var select=new CheckBox{IsChecked=row.Enabled,IsEnabled=!trialWorking,VerticalAlignment=VerticalAlignment.Center,
                Margin=new Thickness(1,0,9,0),ToolTip="勾选要试算的方案"};
            AutomationProperties.SetName(select,"试算方案 "+letter);
            select.Click+=(_,_)=>{row.Enabled=select.IsChecked==true;UpdateTrialButtons();};
            header.Children.Add(select);
        }
        var badge=Line(letter,13,Brushes.White,true);
        badge.HorizontalAlignment=HorizontalAlignment.Center;
        header.Children.Add(new Border{Width=25,Height=25,Background=(Brush)FindResource("Blue"),
            CornerRadius=new CornerRadius(10),Child=badge,Margin=new Thickness(0,0,8,0)});
        var title=Line(name,14,navy,true);title.ToolTip=name;header.Children.Add(title);
        string geometry;
        int cap=-1;
        try{cap=o.EdgeFor(trialPhoto.width,trialPhoto.height);geometry=trialPhoto.Geometry(cap);}
        catch(ArgumentException){geometry="尺寸不适用";}
        string detail=geometry+"   ·   "+(trialGroup==Group.Size&&!row.Custom?
             o.mode==2?"按指定画质":$"视频 {o.motion}%   照片中 HDR {o.hdr}%":WeightText(o));
        if(o.EnhanceHighlights()&&cap>0&&cap<Math.Max(trialPhoto.width,trialPhoto.height))detail+="   ·   高光优化";
        if(trialGroup==Group.Encoding&&row.Custom)detail+="   ·   "+EncodingName(o);
        else if(trialGroup!=Group.Encoding&&o.Refine())detail+="   ·   余量精修";
        if(o.locked!=0)detail+="   ·   有锁定项";
        var label=Line(detail);label.ToolTip=detail+"\n"+o.Share();
        if(o.Refine()||trialGroup==Group.Encoding)label.TextWrapping=TextWrapping.Wrap;
        label.Margin=new Thickness(1,5,0,0);
        panel.Children.Add(label);
        if(r!=null){
            panel.Children.Add(Distribution(r));
            if(row.Expanded)panel.Children.Add(PartsList(r));
            var bottom=new DockPanel{Margin=new Thickness(0,7,0,0)};
            var adopt=SmallButton("采用 "+letter,"采用 "+letter+"，仅本张",!trialWorking);
            adopt.Background=(Brush)FindResource("Blue");adopt.Foreground=Brushes.White;
            adopt.Click+=async (_,_)=>await Adopt(i);
            DockPanel.SetDock(adopt,Dock.Right);bottom.Children.Add(adopt);
            var amount=Line(ResultSize(r.Bytes),16,r.Over?amber:navy,true);
            amount.Margin=new Thickness(0,0,7,0);
            bottom.Children.Add(amount);
            bottom.Children.Add(Line(r.Over?"超目标":r.Frames+" 帧",12,r.Over?amber:slate));
            bottom.ToolTip=Summary(r,trialPhoto,row.Plan);
            panel.Children.Add(bottom);
        }else{
            var hint=Line(running?"编码并复核中…":row.Error!=""?row.Error:"待试算  ·  修改此档不会影响其他方案",
                12,row.Error!=""?Brushes.Firebrick:running?Brushes.RoyalBlue:slate);
            hint.ToolTip=hint.Text;hint.Margin=new Thickness(1,5,0,0);
            if(row.Error.Length>0){hint.MaxHeight=56;hint.TextWrapping=TextWrapping.Wrap;}
            panel.Children.Add(hint);
        }
        return box;
    }
    static string EncodingName(Recipe r)=>r.Refine()?"余量精修":r.mode!=2&&(r.adaptive&1)!=0?"自适应":"标准";
}
