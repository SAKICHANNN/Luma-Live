using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luma;

public partial class Shell {
    Button sheetOwner;
    int imageEpoch;
    readonly SemaphoreSlim loadStill=new(1);
    static Visibility ShowIf(bool show)=>show?Visibility.Visible:Visibility.Collapsed;
    static string FriendlyBytes(long n)=>n>=1_000_000_000?$"{n/1e9:0.##} GB":$"{n/1e6:0.##} MB";
    static string BatchTitle(int count)=>$"{count} 张实况照片";
    void SizeSimple(object sender,SizeChangedEventArgs e)=>FitSimple(e.NewSize.Width,e.NewSize.Height);
    void FitSimple(double width,double height){
        if(width<=0||height<=0)return;
        bool small=width<910||height<570;
        bool low=height<490;
        EasySurface.Margin=small?new Thickness(21,10,21,12):new Thickness(36,25,36,32);
        EasyHome.Margin=new Thickness(0,0,0,small?17:44);
        WelcomeTitle.FontSize=width<900?33:width<1010?37:42;
        WelcomeSub.FontSize=small?15:16;
        WelcomeActions.Margin=new Thickness(0,small?28:38,0,0);
        HeroArt.Margin=small?new Thickness(6,10,28,10):new Thickness(14,16,34,16);
        EasyWork.Margin=low?new Thickness(0,8,0,0):new Thickness(0,22,0,14);
        EasyColumn.Width=new GridLength(small?335:372);
        EasyGap.Width=new GridLength(small?26:54);
        EasyFrame.MaxHeight=Math.Min(530,Math.Max(240,width*.49));
        EasyTitle.FontSize=small?26:32;
        BeforeSize.FontSize=AfterSize.FontSize=small?22:25;
        EasyTotals.Margin=new Thickness(1,low?10:23,0,0);
        EasyExtras.Margin=new Thickness(-4,low?6:14,0,0);
        EasyNotice.Margin=new Thickness(1,low?6:15,3,0);
        EasyNotice.LineHeight=low?19:21;
        EasyActions.Margin=new Thickness(0,low?9:21,0,0);
        EasyPrimary.Height=low?44:52;
        EasyLocation.Margin=new Thickness(1,low?1:9,0,0);
    }
    void EasyRound(object sender,SizeChangedEventArgs e)=>EasyStage.Clip=new RectangleGeometry(new Rect(e.NewSize),20,20);
    void GoHome(object sender,RoutedEventArgs e){
        if(CanChange)ShowHome();
    }
    void ShowHome(){
        ClearCompare();
        StopInline();
        ForgetSelection();step=SimpleStep.Home;
        EasyWork.Visibility=BackHome.Visibility=Visibility.Collapsed;
        EasyHome.Visibility=More.Visibility=Visibility.Visible;
        imageEpoch++;EasyChoose.Focus();
    }
    void WorkPage(string heading){
        ClearCompare();
        StopInline();
        EasyHome.Visibility=Visibility.Collapsed;EasyWork.Visibility=Visibility.Visible;
        BackHome.Visibility=More.Visibility=ShowIf(!EasyWorking);
        EasyTitle.Text=heading;
        EasyProgress.Visibility=ShowIf(EasyWorking);
        EasyTotals.Visibility=EasyLocation.Visibility=EasyTarget.Visibility=EasyExtras.Visibility=
            EasyDetails.Visibility=EasyAgain.Visibility=Visibility.Collapsed;
        EasyNotice.Text="";
        EasyPrimary.IsEnabled=true;
        EasyPrimary.Style=(Style)EasyRoot.FindResource(EasyWorking?"Quiet":"MainAction");
        EasyScroll.ScrollToTop();
    }
    void ShowProgress(int index,int total,Photo p){
        if(index==0){
            WorkPage(step==SimpleStep.Checking?"正在检查照片":"正在保存副本");
            EasyPrimary.Content=step==SimpleStep.Checking?"停止检查":"停止保存";
            EasyPrimary.Focus();
            EasyNotice.Text="原片保持不变。";
        }
        ProgressLabel.Text=$"第 {Math.Max(1,index)} 张，共 {total} 张";
        ProgressAmount.IsIndeterminate=index<=1;
        ProgressAmount.Maximum=total;
        ProgressAmount.Value=Math.Max(0,index-1);
        if(index!=1 || step==SimpleStep.Checking)ShowImage(p,false);
    }
    void DisplayPath(){
        EasyLocation.Visibility=Visibility.Visible;
        var label=SimpleDefault==simpleFolder?
            "图片 / Luma":simpleFolder;
        EasyPath.Text="保存到  "+label;EasyPath.ToolTip=simpleFolder;
    }
    void SetTotals(Photo[] group,bool actual){
        long before=group.Sum(p=>(long)p.size);
        long after=actual?group.Sum(p=>(long)p.bytes):group.LongLength*simpleTarget;
        EasyTotals.Visibility=Visibility.Visible;
        BeforeSize.Text=FriendlyBytes(before);AfterSize.Text=FriendlyBytes(after);
        AfterLabel.Text=actual?"副本另占":"预计另占";
        BeforeSize.ToolTip=$"{before:N0} 字节";AfterSize.ToolTip=$"{after:N0} 字节";
    }
    static string SavingsNote(Photo[] group){
        long before=group.Sum(p=>(long)p.size),after=group.Sum(p=>(long)p.bytes);
        if(before<=0 || after>=before)return "";
        return before-after>=before*.01?$"副本小了 {Math.Min(99L,100L*(before-after)/before)}%。":"副本小了不到 1%。";
    }
    void ShowDetailsLink(string label){
        EasyExtras.Visibility=EasyDetails.Visibility=Visibility.Visible;
        EasyDetails.Content=(label.Length>22?"查看处理详情":label)+"  ›";
        EasyDetails.ToolTip=label;
        AutomationProperties.SetName(EasyDetails,label=="查看详情"?label:label+"，查看详情");
    }
    void ReviewSelection(){
        step=SimpleStep.Ready;
        var previous=SimplePhoto;
        toSave=Eligible();
        int skipped=omitted.Count+simplePhotos.Count-toSave.Length;
        bool canSave=toSave.Length>0;
        var held=simplePhotos.FirstOrDefault(NeedsAttention);
        int prior=simplePhotos.Count(AlreadySaved);
        bool allSaved=prior>0 && prior==simplePhotos.Count;
        int other=skipped-prior;
        bool unavailable=allSaved && simplePhotos.Any(p=>p.copyUnavailable);
        string title=notChecked>0?$"还有 {notChecked} 张未检查":skipped>0?$"可压缩 {toSave.Length} 张照片":BatchTitle(toSave.Length);
        WorkPage(canSave?title:held!=null?"先核对上次保存的结果":
            unavailable?"请核对保存位置":allSaved?$"本次已存过 {prior} 张":
            simplePhotos.Count>0?"暂时不用处理":notChecked>0?"已停止检查":"没有可处理的照片");
        if(canSave){
            SetTotals(toSave,false);
            EasyPrimary.Content=notChecked>0?$"只保存这 {toSave.Length} 张":toSave.Length==1?"保存副本":$"保存 {toSave.Length} 张副本";
            EasyAgain.Visibility=Visibility.Visible;EasyAgain.Content="重新选择";
            EasyNotice.Text=notChecked>0?"只保存已检查的照片副本，原片不变。":"只保存新副本，原片不变。";
            DisplayPath();
        }else{
            EasyPrimary.Content=held!=null?"查看文件夹":unavailable?"核对保存位置":allSaved?"打开副本文件夹":"重新选择照片";
            if(held!=null||allSaved){EasyAgain.Visibility=Visibility.Visible;EasyAgain.Content="重新选择";}
            EasyNotice.Text=held!=null?"有副本可能已经写入。请查看文件夹，需要重试时在专业模式核对。":
                unavailable?"之前的副本可能已移动、删除或修改。为避免重复，未再次保存。":allSaved?
                    "这次不会重复保存。重新打开 Luma 后，请先检查已有的副本。":
                simplePhotos.Any(p=>p.size<=simpleTarget)?(simpleTarget>2_000_000?"照片已经够小了。可以调小目标，或换一批照片。":"照片已经够小了。可以换一批照片。"):
                "请选择本机上的 OPPO 实况照片，普通照片或不完整的文件无法处理。";
        }
        if(simplePhotos.Any(p=>!NeedsAttention(p)&&!AlreadySaved(p))){
            EasyExtras.Visibility=EasyTarget.Visibility=Visibility.Visible;
            EasyTarget.Content=$"每张约 {simpleTarget/1_000_000} MB  ⌄";
            AutomationProperties.SetName(EasyTarget,$"每张约 {simpleTarget/1_000_000} MB，更改目标");
        }
        if(skipped>0 || notChecked>0){
            string label=string.Join(" · ",new[]{
                prior>0 && (!allSaved || unavailable || held!=null)?$"本次已存过 {prior} 张":"",
                other>0?$"跳过 {other} 张":"",notChecked>0 && !canSave?$"未检查 {notChecked} 张":""
            }.Where(s=>s!=""));
            ShowDetailsLink(label==""?"查看详情":label);
        }
        onStage=canSave?toSave:simplePhotos.ToArray();
        selectedSimple=Math.Max(0,Array.IndexOf(onStage,previous));
        ShowImage(SimplePhoto,false);
        EasyPrimary.Focus();
    }
    void ShowCompletion(){
        step=SimpleStep.Finished;
        var successful=toSave.Where(p=>p.result!="").ToArray();
        var review=toSave.FirstOrDefault(p=>p.NeedsReview);
        bool any=successful.Length>0;
        bool unavailable=successful.Any(p=>p.copyUnavailable);
        WorkPage(any?$"已保存 {successful.Length} 张副本":review!=null?"请核对保存结果":
            stopSimple?"已停止保存":"没有保存副本");
        if(any)SetTotals(successful,true);
        int skipped=omitted.Count+simplePhotos.Count-toSave.Length;
        var status=new[]{stopSimple?"已停止":"",failures.Count>0?$"失败 {failures.Count} 张":"",
            skipped>0?$"跳过 {skipped} 张":"",remaining+notChecked>0?$"未处理 {remaining+notChecked} 张":"",
            review!=null?"1 张待核对":""};
        string summary=string.Join(" · ",status.Where(s=>s!=""));
        ShowDetailsLink(summary.Length>0?summary:"查看详情");
        EasyNotice.Text=simpleIssue!=""?simpleIssue:unavailable?"部分副本无法核对，请检查原保存位置。":
            failures.Count>0?"有照片没能保存。请查看详情，检查原片和可用空间。":
            CanContinueBatch?(any?"先核对已存副本。":"还没有保存。")+"检查剩余照片不会自动保存。":
            any?SavingsNote(successful)+"原片保留。传回手机后，请在 OPPO 相册检查播放。":
            "原片未改变。请检查文件和可用空间，再重新选择。";
        bool reveal=any||review!=null;
        EasyPrimary.Content=review!=null?"查看文件夹":unavailable?"核对保存位置":any?"打开副本文件夹":simpleOutput==""?"更换保存位置":"重新选择照片";
        EasyAgain.Visibility=ShowIf(reveal||simpleOutput==""||CanContinueBatch);
        EasyAgain.Content=CanContinueBatch?"检查剩余照片":"再选照片";
        onStage=successful.Where(p=>!p.copyUnavailable).ToArray();selectedSimple=0;
        ShowImage(SimplePhoto,true);
        EasyPrimary.Focus();
    }
    async void ShowImage(Photo p,bool saved){
        ClearCompare();
        StopInline();
        int epoch=++imageEpoch;
        EasyImage.Source=null;
        EasyPlaceholder.Visibility=ShowIf(p==null);
        NoPreview.Visibility=Visibility.Collapsed;
        EasyPrev.Visibility=EasyNext.Visibility=ShowIf(!EasyWorking && onStage.Length>1);
        EasyPlay.Visibility=ShowIf(!EasyWorking && p?.videos>0);
        EasyCompare.Visibility=ShowIf(saved && CanCompareSaved(p));
        PhotoTag.Visibility=ShowIf(p!=null);
        if(p==null)return;
        PhotoPosition.Text=(saved?"副本":"原片")+(!EasyWorking && onStage.Length>1?$"   {selectedSimple+1} / {onStage.Length}":"");
        PhotoTag.ToolTip=saved?Path.GetFileName(p.result):p.FileName;
        string source=saved?p.result:p.path;
        int bytes=saved?p.resultPrimary:p.sizes[0];
        await loadStill.WaitAsync();
        try{
            if(epoch!=imageEpoch)return;
            BitmapSource image=await Task.Run(()=>{
                using var file=saved?p.copy.OpenVerified():File.OpenRead(source);
                using var raw=DisplayPayload(file,bytes);
                return ReadStill(raw,p.orientation,1250);
            });
            if(imageEpoch==epoch)EasyImage.Source=image;
        }catch(Exception){if(imageEpoch==epoch)NoPreview.Visibility=Visibility.Visible;}
        finally{loadStill.Release();}
    }
    void EasyNavigate(object sender,RoutedEventArgs e){
        if(!CanChange || onStage.Length<2)return;
        selectedSimple=(selectedSimple+onStage.Length+(sender==EasyPrev?-1:1))%onStage.Length;
        ShowImage(SimplePhoto,step==SimpleStep.Finished);
    }
    // The same physical button changes from Save to Stop. Consume the second
    // mouse press and rapid routed activations, while Escape remains immediate.
    void GuardSecondPress(object sender,MouseButtonEventArgs e){
        if(e.ClickCount>1)e.Handled=true;
    }
    long savePressUntil;
    async void PrimaryClick(object sender,RoutedEventArgs e){
        if(!SimpleMode || SheetOpen || DetailOpen || verifyingCopies || Environment.TickCount64<savePressUntil)return;
        StopInline();
        if(EasyWorking){RequestEasyStop();return;}
        if(step==SimpleStep.Ready && toSave.Length>0){
            savePressUntil=Environment.TickCount64+400;
            await SaveSimple(WriteSimple);return;
        }
        if(step==SimpleStep.Finished && simpleOutput==""){ReviewSelection();EasyOutput(null,null);return;}
        var held=step==SimpleStep.Ready?simplePhotos.FirstOrDefault(NeedsAttention):toSave.FirstOrDefault(NeedsAttention);
        if(held!=null){
            string dir=held.reviewDirectory;
            try{OpenFolder(dir);}
            catch(Exception){Explain("无法打开文件夹","文件夹可能已移动。保存时的位置为\n"+dir,EasyPrimary);}
            return;
        }
        var ready=step==SimpleStep.Finished?toSave.Where(p=>p.result!="").ToArray():
            simplePhotos.All(AlreadySaved)?simplePhotos.ToArray():[];
        if(ready.Length==0){ChooseEasy(null,null);return;}
        await RevealCopies(ready,OpenFolder);
    }

    CancellationTokenSource detailSession;
    bool DetailOpen=>detailSession!=null;
    bool CanCompareSaved(Photo p)=>SimpleMode && step==SimpleStep.Finished && p==SimplePhoto &&
        p?.copy is {} receipt && !p.copyUnavailable && !NeedsAttention(p) && p.result!="" &&
        p.result==receipt.FileName && p.bytes==receipt.Bytes && p.resultPrimary>0 && p.sizes.Length>0;

    async void CompareSaved(object sender,RoutedEventArgs e)=>await OpenDetail();
    async Task OpenDetail(){
        var p=SimplePhoto;
        if(!CanChange || !CanCompareSaved(p))return;
        StopInline();
        // Snapshot the displayed pair. Never substitute another session receipt
        // or use either page's cached thumbnail as the source for a comparison.
        var source=SimpleSource(p);
        var receipt=p.copy;
        int primary=p.resultPrimary,epoch=imageEpoch;
        var session=detailSession=new CancellationTokenSource();
        var token=session.Token;
        bool CurrentPair()=>epoch==imageEpoch && CanCompareSaved(p) && p.copy==receipt &&
            p.resultPrimary==primary && p.hash==source.hash && p.path==source.path &&
            p.size==source.size && p.sizes[0]==source.sizes[0] && p.orientation==source.orientation;
        Closed+=DetailClosed;
        EasySurface.IsEnabled=false;
        DetailLayer.Visibility=Visibility.Visible;
        DetailDone.Focus();
        try{
            await loadStill.WaitAsync(token);
            try{
                var pair=await Task.Run(()=>{
                    token.ThrowIfCancellationRequested();
                    using var verified=receipt.OpenVerified();
                    token.ThrowIfCancellationRequested();
                    // ReadOriginal checks length and the full digest on its own
                    // read-locked handle before decoding that handle's JPEG.
                    var original=ReadOriginal(source);
                    token.ThrowIfCancellationRequested();
                    using var jpeg=DisplayPayload(verified,primary);
                    return (original,copy:ReadStill(jpeg,source.orientation));
                },token);
                if(session!=detailSession)return;
                if(!CurrentPair()){CloseDetail();return;}
                DetailOriginal.Source=pair.original;DetailCopy.Source=pair.copy;
                DetailLoading.Visibility=Visibility.Collapsed;
                DetailPair.Visibility=DetailControls.Visibility=Visibility.Visible;
                ResetDetail();
                if(DetailDone.IsKeyboardFocused)DetailSplit.Focus();
            }finally{loadStill.Release();}
        }catch(Exception){
            if(session!=detailSession)return;
            bool current=CurrentPair();
            CloseDetail();
            if(current)Explain("暂时无法对比","无法核对或显示这两张照片。请检查原片和副本是否仍在原位置、内容是否有变化。",EasyCompare);
        }
    }
    void ClearCompare(){
        CloseDetail(false);
        EasyCompare.Visibility=Visibility.Collapsed;
    }
    void DetailClosed(object sender,EventArgs e)=>CloseDetail(false);
    void FinishDetail(object sender,RoutedEventArgs e)=>CloseDetail();
    void CloseDetail(bool focus=true){
        var session=detailSession;
        if(session==null)return;
        detailSession=null;
        Closed-=DetailClosed;
        session.Cancel();session.Dispose();
        if(DetailSplit.IsMouseCaptured)DetailSplit.ReleaseMouseCapture();
        DetailLayer.Visibility=DetailPair.Visibility=Visibility.Collapsed;
        DetailLoading.Visibility=Visibility.Visible;
        DetailControls.Visibility=Visibility.Hidden;
        DetailOriginal.Source=DetailCopy.Source=null;
        EasySurface.IsEnabled=true;
        if(focus)EasyCompare.Focus();
    }

    double detailZoom=1,detailX,detailY,detailLeft,detailWidth,detailRule,detailGrip;
    bool dragPhoto;
    Point dragFrom;
    void DetailSized(object sender,SizeChangedEventArgs e){
        DetailCanvas.Clip=new RectangleGeometry(new Rect(e.NewSize),17,17);
        LayoutDetail();
    }
    void DetailChanged(object sender,RoutedPropertyChangedEventArgs<double> e)=>LayoutDetail();
    void LayoutDetail(){
        if(!DetailOpen || DetailOriginal.Source is not BitmapSource original)return;
        double w=DetailCanvas.ActualWidth,h=DetailCanvas.ActualHeight;
        if(w<1 || h<1)return;
        // Use a single transform even if encoding rounded an edge by one pixel.
        double fit=Math.Min(w/original.PixelWidth,h/original.PixelHeight)*detailZoom;
        double ww=original.PixelWidth*fit,hh=original.PixelHeight*fit;
        double maxX=Math.Max(0,(ww-w)/2),maxY=Math.Max(0,(hh-h)/2);
        detailX=Math.Clamp(detailX,-maxX,maxX);detailY=Math.Clamp(detailY,-maxY,maxY);
        double x=(w-ww)/2+detailX,y=(h-hh)/2+detailY;
        foreach(var image in new[]{DetailOriginal,DetailCopy}){
            image.Width=ww;image.Height=hh;Canvas.SetLeft(image,x);Canvas.SetTop(image,y);
        }
        detailLeft=Math.Max(0,x);detailWidth=Math.Min(w,ww);
        detailRule=detailLeft+detailWidth*DetailSplit.Value/100;
        DetailBeforeLabel.Visibility=ShowIf(DetailSplit.Value>0 && detailRule>76);
        DetailAfterLabel.Visibility=ShowIf(DetailSplit.Value<100 && w-detailRule>76);
        double edge=Math.Clamp(detailRule-x,0,ww);
        DetailCopy.Clip=new RectangleGeometry(new Rect(edge,0,ww-edge,hh));
        DetailLine.Height=Math.Min(h,hh);
        Canvas.SetLeft(DetailLine,detailRule-1);Canvas.SetTop(DetailLine,Math.Max(0,y));
        Canvas.SetLeft(DetailHandle,Math.Clamp(detailRule-18,0,Math.Max(0,w-36)));
        Canvas.SetTop(DetailHandle,h/2-18);
    }
    void ResetDetail(){
        detailX=detailY=detailGrip=0;DetailSplit.Value=50;ZoomDetail(0);
    }
    void ZoomDetail(double factor,Point? at=null){
        double next=Math.Clamp(detailZoom*factor,1,12);
        var center=new Point(DetailCanvas.ActualWidth/2,DetailCanvas.ActualHeight/2);
        Vector shift=(at??center)-center;
        detailX=shift.X+(detailX-shift.X)*next/detailZoom;
        detailY=shift.Y+(detailY-shift.Y)*next/detailZoom;
        detailZoom=next;LayoutDetail();
        DetailSplit.Cursor=detailZoom>1?Cursors.Hand:Cursors.SizeWE;
        DetailFit.Content=detailZoom==1?"适合窗口":$"{detailZoom:0.#}×";
        AutomationProperties.SetName(DetailFit,$"当前 {detailZoom:0.#} 倍，恢复适合窗口并居中分隔线");
        DetailHint.Text=detailZoom==1?"拖动分隔线对比，滚轮放大":"拖动照片查看细节";
    }
    void DetailStep(object sender,RoutedEventArgs e){
        if(sender==DetailFit)ResetDetail();else ZoomDetail(sender==DetailPlus?1.5:1/1.5);
    }
    void DetailWheel(object sender,MouseWheelEventArgs e){
        e.Handled=true;ZoomDetail(e.Delta>0?1.25:.8,e.GetPosition(DetailCanvas));
    }
    bool AtDivider(Point at)=>Math.Abs(at.X-detailRule)<=22 ||
        (Math.Abs(at.X-Canvas.GetLeft(DetailHandle)-18)<=20 && Math.Abs(at.Y-DetailCanvas.ActualHeight/2)<=20);
    void DetailDown(object sender,MouseButtonEventArgs e){
        e.Handled=true;DetailSplit.Focus();
        dragFrom=e.GetPosition(DetailCanvas);
        bool grip=AtDivider(dragFrom);
        detailGrip=grip?dragFrom.X-detailRule:0;
        dragPhoto=detailZoom>1 && !grip;
        if(DetailSplit.CaptureMouse())DragDetail(dragFrom);
    }
    void DragDetail(Point point){
        if(dragPhoto){
            detailX+=point.X-dragFrom.X;detailY+=point.Y-dragFrom.Y;dragFrom=point;LayoutDetail();
        }else if(detailWidth>0)DetailSplit.Value=Math.Clamp(100*(point.X-detailGrip-detailLeft)/detailWidth,0,100);
    }
    void DetailMove(object sender,MouseEventArgs e){
        if(!DetailSplit.IsMouseCaptured){
            DetailSplit.Cursor=detailZoom==1 || AtDivider(e.GetPosition(DetailCanvas))?Cursors.SizeWE:Cursors.Hand;
            return;
        }
        if(e.LeftButton==MouseButtonState.Pressed)DragDetail(e.GetPosition(DetailCanvas));
        else DetailSplit.ReleaseMouseCapture();
    }
    void DetailUp(object sender,MouseButtonEventArgs e){
        e.Handled=true;
        if(DetailSplit.IsMouseCaptured)DetailSplit.ReleaseMouseCapture();
    }
    bool DetailKey(Key key,ModifierKeys mods,bool repeat){
        if(key==Key.Escape){if(!repeat)CloseDetail();return true;}
        if(key==Key.O && mods==ModifierKeys.Control)return true;
        if(DetailOriginal.Source==null)return false;
        if(mods==ModifierKeys.Shift && key is Key.Left or Key.Right or Key.Up or Key.Down){
            detailX+=key==Key.Left?48:key==Key.Right?-48:0;
            detailY+=key==Key.Up?48:key==Key.Down?-48:0;
            LayoutDetail();return true;
        }
        if(mods!=ModifierKeys.None && mods!=ModifierKeys.Shift)return false;
        switch(key){
            case Key.Left:DetailSplit.Value=Math.Max(0,DetailSplit.Value-4);break;
            case Key.Right:DetailSplit.Value=Math.Min(100,DetailSplit.Value+4);break;
            case Key.Add:case Key.OemPlus:ZoomDetail(1.5);break;
            case Key.Subtract:case Key.OemMinus:ZoomDetail(1/1.5);break;
            case Key.D0:case Key.NumPad0:ResetDetail();break;
            default:return false;
        }
        return true;
    }
}
