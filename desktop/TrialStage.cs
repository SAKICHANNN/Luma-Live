using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luma;

public partial class Shell {
    BitmapSource trialOriginal;
    int trialLeft=-1,trialRight=-1,displayEpoch;
    Outcome displayedLeft,displayedRight;
    readonly SemaphoreSlim imageDecode=new(1,1);
    double split=.5,zoomLevel=1,offsetX,offsetY,visibleX,visibleWidth,ruleX;
    bool movingDivider;
    Point previousPoint;

    bool Available(int index)=>index==-1 || index>=0 && index<choices.Length && choices[index].Result!=null;
    static string SideName(int index)=>index<0?"原片":"方案 "+Letter(index);

    void ClearTrialStage(){
        ++displayEpoch;
        if(TrialStage.IsMouseCaptured)TrialStage.ReleaseMouseCapture();
        StillA.Source=StillB.Source=trialOriginal=null;
        displayedLeft=displayedRight=null;
        Divider.Visibility=DividerHandle.Visibility=RightInfo.Visibility=Visibility.Collapsed;
        TrialLeft.Text=TrialRight.Text="";
        PickLeft.Children.Clear();PickRight.Children.Clear();
    }

    void PaintPairButtons(){
        void Paint(Panel host,bool left){
            if(host.Children.Count==0)for(int i=-1;i<3;i++){
                int n=i;
                var b=SmallButton(Letter(n),(left?"左侧":"右侧")+"显示"+SideName(n));
                b.Tag=n.ToString();b.Margin=new Thickness(1.5,0,1.5,0);b.Padding=new Thickness(0,8,0,8);
                b.Click+=async (_,_)=>await PickSide(left,n);
                host.Children.Add(b);
            }
            for(int i=-1;i<3;i++){
                var b=(Button)host.Children[i+1];
                b.IsEnabled=Available(i);
                b.ToolTip=!Available(i)?"试算通过后可用":SideName(i)+"  ·  "+(i<0?trialPhoto.Geometry(0):ResultSize(choices[i].Result.Bytes));
                ToolTipService.SetShowOnDisabled(b,true);
            }
            PaintChoices(host,left?trialLeft:trialRight);
        }
        Paint(PickLeft,true);Paint(PickRight,false);
    }

    Task PickSide(bool left,int n){
        if(!Available(n))return Task.CompletedTask;
        int a=left?n:trialLeft,b=left?trialRight:n;
        if(a==b){
            if(left)b=trialLeft;else a=trialRight;
        }
        return ShowTrialPair(a,b);
    }

    void RepairPair(){
        int a=Available(trialLeft)?trialLeft:-1,b=Available(trialRight)?trialRight:-1;
        if(a==b)b=Array.FindIndex(choices,c=>c.Result!=null);
        _=ShowTrialPair(a,b);
    }

    async Task ShowTrialPair(int left,int right){
        if(!Comparing || trialOriginal==null || !Available(left) || !Available(right))return;
        int epoch=++displayEpoch;
        Outcome a=left<0?null:choices[left].Result,b=right<0?null:choices[right].Result;
        int orientation=trialPhoto.orientation;
        trialLeft=left;trialRight=right;
        PaintPairButtons();
        BitmapSource Cached(Outcome row)=>row==null?trialOriginal:
            row==displayedLeft?StillA.Source as BitmapSource:row==displayedRight?StillB.Source as BitmapSource:null;
        async Task<BitmapSource> Decode(Outcome row){
            if(Cached(row) is {} cached)return cached;
            await imageDecode.WaitAsync();
            try{
                if(epoch!=displayEpoch)return null;
                return await Task.Run(()=>{
                    using var stream=new MemoryStream(row.Jpeg,false);
                    var still=ReadStill(stream,orientation);
                    bool rotated=orientation>=5;
                    if(still.PixelWidth!=(rotated?row.H:row.W)||still.PixelHeight!=(rotated?row.W:row.H))
                        throw new InvalidDataException("显示尺寸与编码记录不符");
                    return still;
                });
            }finally{imageDecode.Release();}
        }
        try{
            var onLeft=await Decode(a);
            if(epoch!=displayEpoch)return;
            var onRight=await Decode(b);
            if(epoch!=displayEpoch)return;
            string Details(int i,Outcome result,BitmapSource still)=>SideName(i)+"   ·   "+ResultSize(result?.Bytes??trialPhoto.size)+
                $"\n{still.PixelWidth} × {still.PixelHeight}";
            StillA.Source=onLeft;StillB.Source=onRight;
            displayedLeft=a;displayedRight=b;
            TrialLeft.Text=Details(left,a,onLeft);
            TrialRight.Text=Details(right,b,onRight);
            Divider.Visibility=DividerHandle.Visibility=RightInfo.Visibility=StillB.Visibility=
                left==right?Visibility.Collapsed:Visibility.Visible;
            LayoutPair();
        }catch(Exception ex){
            if(epoch!=displayEpoch)return;
            TrialStatus.Text="无法显示试算图  ·  "+ex.Message;
            if(left!=-1 || right!=-1)await ShowTrialPair(-1,-1);
        }
    }

    void ResetDivider(){zoomLevel=1;offsetX=offsetY=0;split=.5;LayoutPair();}

    void ResizeTrials(object s,SizeChangedEventArgs e){
        TrialStage.Clip=new RectangleGeometry(new Rect(e.NewSize),18,18);LayoutPair();
    }

    // Match normalized photo coordinates, including when the long edges
    // differ. Odd input dimensions can change aspect by one rounded pixel.
    void LayoutPair(){
        if(trialOriginal==null || !Comparing)return;
        double w=TrialStage.ActualWidth,h=TrialStage.ActualHeight;
        if(w<1 || h<1)return;
        double factor=Math.Min(w/trialOriginal.PixelWidth,h/trialOriginal.PixelHeight)*zoomLevel;
        double ww=trialOriginal.PixelWidth*factor,hh=trialOriginal.PixelHeight*factor;
        double mx=Math.Max(0,(ww-w)/2),my=Math.Max(0,(hh-h)/2);
        offsetX=Math.Clamp(offsetX,-mx,mx);offsetY=Math.Clamp(offsetY,-my,my);
        double x=(w-ww)/2+offsetX,y=(h-hh)/2+offsetY;
        foreach(var photo in new[]{StillA,StillB}){
            photo.Width=ww;photo.Height=hh;Canvas.SetLeft(photo,x);Canvas.SetTop(photo,y);
        }
        visibleX=Math.Max(0,x);visibleWidth=Math.Max(0,Math.Min(w,x+ww)-visibleX);
        ruleX=visibleX+visibleWidth*split;
        double edge=Math.Clamp(ruleX-x,0,ww);
        StillB.Clip=new RectangleGeometry(new Rect(edge,0,ww-edge,hh));
        Divider.Height=Math.Min(h,hh);
        Canvas.SetLeft(Divider,ruleX-1);Canvas.SetTop(Divider,Math.Max(0,y));
        Canvas.SetLeft(DividerHandle,ruleX-17);Canvas.SetTop(DividerHandle,h/2-17);
        ZoomTrials.Content=zoomLevel==1?"适合":$"{zoomLevel:0.#}×";
        TrialStage.Cursor=zoomLevel>1?Cursors.Hand:Cursors.SizeWE;
    }

    void ZoomPair(double multiplier,Point? center=null){
        if(trialOriginal==null)return;
        double level=Math.Clamp(zoomLevel*multiplier,1,12);
        double dx=(center?.X??TrialStage.ActualWidth/2)-TrialStage.ActualWidth/2;
        double dy=(center?.Y??TrialStage.ActualHeight/2)-TrialStage.ActualHeight/2;
        offsetX=dx+(offsetX-dx)*level/zoomLevel;offsetY=dy+(offsetY-dy)*level/zoomLevel;
        zoomLevel=level;
        LayoutPair();
    }

    void TrialStep(object s,RoutedEventArgs e){
        int step=int.Parse((string)((Button)s).Tag);
        if(step==0)ResetDivider();else ZoomPair(Math.Pow(1.5,step));
    }

    void TrialWheel(object s,MouseWheelEventArgs e){
        ZoomPair(Math.Pow(1.25,Math.Sign(e.Delta)),e.GetPosition(TrialStage));e.Handled=true;
    }

    void TrialDown(object s,MouseButtonEventArgs e){
        TrialStage.Focus();e.Handled=true;
        previousPoint=e.GetPosition(TrialStage);
        if(e.ClickCount==2){
            if(zoomLevel!=1)ResetDivider();else ZoomPair(3,previousPoint);
            return;
        }
        movingDivider=Divider.IsVisible && (zoomLevel==1 || Math.Abs(previousPoint.X-ruleX)<24);
        if(!movingDivider && zoomLevel==1)return;
        TrialStage.CaptureMouse();
        if(movingDivider)MoveDivider(previousPoint.X);
    }

    void MoveDivider(double x){
        split=Math.Clamp((x-visibleX)/Math.Max(1,visibleWidth),.025,.975);
        LayoutPair();
    }

    void TrialMove(object s,MouseEventArgs e){
        if(!TrialStage.IsMouseCaptured || e.LeftButton!=MouseButtonState.Pressed)return;
        var point=e.GetPosition(TrialStage);
        if(movingDivider)MoveDivider(point.X);
        else{
            offsetX+=point.X-previousPoint.X;offsetY+=point.Y-previousPoint.Y;
            LayoutPair();
        }
        previousPoint=point;e.Handled=true;
    }

    void TrialUp(object s,MouseButtonEventArgs e){
        if(TrialStage.IsMouseCaptured)TrialStage.ReleaseMouseCapture();
    }

    void TrialKeys(object s,KeyEventArgs e){
        switch(e.Key){
            case Key.Left:case Key.Right:
                MoveDivider(ruleX+visibleWidth*(e.Key==Key.Left?-.04:.04));break;
            case Key.Up:case Key.Add:case Key.OemPlus:ZoomPair(1.25);break;
            case Key.Down:case Key.Subtract:case Key.OemMinus:ZoomPair(.8);break;
            case Key.Home:case Key.D0:ResetDivider();break;
            default:return;
        }
        e.Handled=true;
    }
}
