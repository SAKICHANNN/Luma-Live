using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Luma;

public partial class Shell {
    Photo trialPhoto;
    Recipe trialBase;
    Group trialGroup;
    Choice[] choices=[];
    int trialEdit=-1;
    bool trialWorking,trialStop;
    bool Comparing=>TrialView?.Visibility==Visibility.Visible;

    static string Letter(int i)=>i<0?"原片":((char)('A'+i)).ToString();
    static string WeightText(Recipe r)=>r.mode==2?$"主图 {r.photo_q}   HDR {r.gain_q}   CRF {r.video_q}":
        (r.ratio==0?Exact(r.target)+" MB":r.ratio+"%")+(r.mode==1?" 上限":" 目标");
    static string ResultSize(int bytes)=>$"{bytes/1e6:0.000} MB";
    static string ResultNote(Outcome r)=>$"{r.W} × {r.H}   ·   {r.Frames} 帧\n"+
        $"主图 {MB(r.Parts[0])}  ·  增益图 {MB(r.Parts[1])}\n"+
        $"主视频 {MB(r.Parts[2])}"+(r.Parts[3]>0?$"  ·  副视频 {MB(r.Parts[3])}":"");
    static string Summary(Outcome r,Photo p,Recipe plan)=>$"试算 {ResultSize(r.Bytes)}  ·  减少 {1-(double)r.Bytes/p.size:P1}"+
        (r.Over?$"  ·  超出目标 {r.Bytes-plan.Limit(p.size):N0} 字节":"")+$"\n试算副本 {r.Bytes:N0} 字节\n"+ResultNote(r);

    async void EnterTrials(object s,RoutedEventArgs e)=>await BeginTrials();

    async Task BeginTrials(){
        if(busy || Comparing || Curtain.IsVisible || Current is not {Pending:true} p)return;
        MainArea.IsEnabled=false;
        MainArea.Effect=new System.Windows.Media.Effects.BlurEffect{Radius=12};
        trialPhoto=p;trialBase=Effective;
        trialWorking=true;trialStop=false;
        TrialName.Text=p.FileName;TrialName.ToolTip=p.FileName;
        TrialView.Visibility=Visibility.Visible;
        TrialLegend.Text="";
        TrialHint.Text="核对原片并读取主图…";
        TrialStatus.Text="正在准备原片";
        UpdateTrialButtons();
        try{
            trialOriginal=await Task.Run(()=>ReadOriginal(p));
            if(trialStop){trialWorking=false;LeaveTrials();Say("已取消试算");return;}
            ResetDivider();
            trialLeft=trialRight=-1;
            trialWorking=false;
            OfferGroup(Group.Size);
            TrialStage.Focus();
        }catch(Exception ex){
            trialWorking=false;
            LeaveTrials();
            Say("暂时无法试算  ·  "+ex.Message);
        }
    }

    void UpdateTrialButtons(){
        TrialTabs.IsEnabled=ResetTrials.IsEnabled=!trialWorking;
        int selected=choices.Count(c=>c.Enabled&&c.Result==null);
        RunTrials.IsEnabled=trialWorking?!trialStop:selected>0;
        RunTrials.Content=trialWorking?(trialStop?"正在停止…":"当前完成后停止"):
            selected>0?$"试算 {selected} 档":choices.All(c=>c.Result!=null)?"试算完成":"请勾选方案";
        CloseTrials.IsEnabled=!trialWorking;
    }

    void StopTrials(){
        if(!trialWorking)return;
        trialStop=true;
        TrialStatus.Text="当前操作完成后停止，保留已试算的结果";
        UpdateTrialButtons();
    }

    void ExitTrials(object s,RoutedEventArgs e){
        if(trialWorking){StopTrials();return;}
        if(trialEdit>=0 || !Comparing)return;
        LeaveTrials();
        Say("已关闭试算  ·  本张设置不变，未保存照片");
    }

    void LeaveTrials(){
        TrialView.Visibility=Visibility.Collapsed;
        ClearTrialStage();
        TrialRows.Children.Clear();
        choices=[];trialPhoto=null;trialBase=null;
        MainArea.Effect=null;
        MainArea.IsEnabled=true;
        OpenTrials.Focus();
    }

    bool CanReset()=>!choices.Any(c=>c.Result!=null || c.Custom) ||
        MessageBox.Show(this,"将清除当前三档的试算结果和自定参数。队列和原片不受影响。","重新选择三档",
            MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;

    void SelectTrialGroup(object s,RoutedEventArgs e){
        var next=(Group)int.Parse((string)((Button)s).Tag);
        if(!trialWorking && next!=trialGroup && CanReset())OfferGroup(next);
    }
    void RestartTrials(object s,RoutedEventArgs e){
        if(!trialWorking && CanReset())OfferGroup(trialGroup);
    }

    static string EncodingUnavailable(Recipe plan)=>plan.mode==2?
        "按画质模式不能比较编码，请先选择体积目标。":"请先解锁主图或增益图。";

    void OfferGroup(Group group){
        int longest=Math.Max(trialPhoto.width,trialPhoto.height);
        bool fixedQ=trialBase.mode==2;
        TrialTabs.IsEnabled=!trialWorking;
        var tabs=TrialTabs.Children.Cast<Button>().ToArray();
        tabs[0].Content=fixedQ?"比画质":"比大小";
        tabs[1].IsEnabled=!fixedQ;
        tabs[1].ToolTip=fixedQ?"按画质模式不分配体积":null;
        bool unlocked=(trialBase.locked&3)==0;
        tabs[2].IsEnabled=unlocked && longest is >=1283 and <=8192;
        tabs[2].ToolTip=!unlocked?"需先解锁主图和增益图":!tabs[2].IsEnabled?"当前原片不适合三档像素对比":null;
        tabs[3].IsEnabled=trialBase.CanCompareEncoding();
        tabs[3].ToolTip=tabs[3].IsEnabled?"只改变照片编码，视频设置不变。":EncodingUnavailable(trialBase);
        foreach(var b in tabs)ToolTipService.SetShowOnDisabled(b,true);
        if(!tabs[(int)group].IsEnabled)return;
        try{
            Recipe local=group==Group.Pixels?trialBase.ForFile(trialPhoto.width,trialPhoto.height):trialBase;
            Recipe KeepIntent(Recipe r){
                if(r==local)return trialBase;
                if(group==Group.Pixels&&r.edge>0&&r.edge<longest)
                    return r with {adaptive=trialBase.adaptive};
                return r;
            }
            choices=StartingPlans(local,group,longest).Select(r=>new Choice(KeepIntent(r))).ToArray();
        }catch(ArgumentException e){TrialHint.Text=e.Message;return;}
        trialGroup=group;
        PaintChoices(TrialTabs,(int)group);
        TrialHint.Text=group switch{
            Group.Encoding=>"三档默认只改变照片编码。余量精修可能不触发，也可能更耗时，效果以试算为准。",
            Group.Pixels=>"缩小照片时，增益图同步缩放。视频分辨率不变。",
            Group.Shares=>"同一大小目标，分别侧重照片、均衡或实况。",
            _=>fixedQ?"比较不同画质。已锁定的部分保持不变。":"每档都能调整，均从同一张原片开始压缩。"
        };
        PaintLegend();
        TrialStatus.Text="试算会完整编码并复核结果，不写入照片";
        TrialScroll.ScrollToTop();
        trialLeft=trialRight=-1;
        DrawTrialRows();
        _=ShowTrialPair(-1,-1);
    }

    void EditChoice(int index){
        if(trialWorking || trialEdit>=0 || !Comparing)return;
        trialEdit=index;
        TrialView.IsEnabled=false;
        Edit(null,null);
    }

    void UpdateChoice(Recipe r){
        var row=choices[trialEdit];
        if(row.Plan==r)return;
        choices[trialEdit]=new Choice(r){Custom=true};
        TrialStatus.Text="已更新 "+Letter(trialEdit)+"  ·  队列设置未改变";
        DrawTrialRows();
        RepairPair();
    }

    async void StartTrials(object s,RoutedEventArgs e){
        if(trialWorking){StopTrials();return;}
        await RunTrialSet();
    }

    async Task RunTrialSet(){
        if(trialWorking || trialEdit>=0 || !Comparing)return;
        var pending=Enumerable.Range(0,choices.Length).Where(i=>choices[i].Enabled && choices[i].Result==null).ToList();
        if(pending.Count==0)return;
        trialWorking=true;trialStop=false;
        try{
            int count=0;
            foreach(int i in pending){
                if(trialStop)break;
                var c=choices[i];c.Error="";
                TrialStatus.Text=$"试算 {Letter(i)}   ·   {++count} / {pending.Count}   ·   仅在本机处理";
                DrawTrialRows(i);
                try{
                    // Share a result only within the same source and the same trial.
                    var match=choices.FirstOrDefault(other=>other.Result!=null && other.Plan==c.Plan);
                    if(match!=null){
                        if(!await Task.Run(()=>OriginalMatches(trialPhoto)))throw new IOException("原片已变化，请重新添加");
                        c.Result=match.Result;
                    }else c.Result=await Task.Run(()=>MeasureOne(trialPhoto,c.Plan));
                    if(trialLeft==trialRight)await ShowTrialPair(-1,i);
                    else PaintPairButtons();
                }catch(Exception ex){c.Error=ex.Message;}
            }
            int ok=choices.Count(c=>c.Result!=null),fail=choices.Count(c=>c.Error.Length>0);
            TrialStatus.Text=(trialStop?"已停止  ·  ":"")+$"可比较 {ok} 档"+
                (fail>0?$"  ·  未通过 {fail} 档":"")+(ok>0?"  ·  拖动分隔线，滚轮放大细节":"  ·  可修改后重试");
        }finally{
            trialWorking=false;
            DrawTrialRows();
        }
    }

    async Task Adopt(int i){
        if(trialWorking || trialEdit>=0 || !Comparing || choices[i].Result is not {} result)return;
        var p=trialPhoto;
        var plan=choices[i].Plan;
        trialWorking=true;trialStop=false;
        DrawTrialRows();
        TrialStatus.Text="正在核对原片…";
        try{
            if(!await Task.Run(()=>OriginalMatches(p)) || Current!=p || !p.Pending || Effective!=trialBase)
                throw new IOException("原片或队列已变化，请重新添加后试算");
            if(trialStop){TrialStatus.Text="已取消，未应用设置";return;}
            LeaveTrials();
            p.error="";
            p.proof=new TrialProof(p.hash,plan,result.Bytes,result.Hash);
            p.tested=plan;p.measured=result.Bytes;p.oversize=result.Over;p.measurement=Summary(result,p,plan);
            SetRecipe(plan,true);
            Say($"已为本张采用 {Letter(i)}  ·  {ResultSize(result.Bytes)}  ·  尚未保存副本");
        }catch(Exception ex){
            if(Comparing)TrialStatus.Text=ex.Message;
            else Say(ex.Message);
        }finally{
            trialWorking=false;
            if(Comparing)DrawTrialRows();
        }
    }
}
