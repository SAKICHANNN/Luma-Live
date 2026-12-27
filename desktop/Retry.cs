using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Luma;

public partial class Shell {
    // These proposals never enter the export queue before explicit adoption.
    sealed record RetrySource(Photo Item,string Path,string Hash,int Bytes,int W,int H,int Tracks,
        Recipe Override,Recipe Tested,int Measured,string Note,bool Pending,bool? Profile,TrialProof Proof) {
        public static RetrySource Capture(Photo p)=>new(p,p.path,p.hash,p.size,p.width,p.height,p.videos,
            p.individual,p.tested,p.measured,p.measurement,p.Pending,p.profile,p.proof);
    }
    sealed record RetryResult(int Bytes,string Detail,TrialProof Proof);
    sealed class Proposal(Photo item):System.ComponentModel.INotifyPropertyChanged {
        public readonly Photo Item=item;
        public Recipe Plan;
        public List<Recipe> Steps=new();
        public int Attempts;
        public RetryResult Result;
        public readonly List<RetryStep> History=[];
        public bool Reviewed {get;set;}
        public bool CanPick=>Reviewed && Result!=null;
        public bool HasRecord=>Reviewed || (Plan==null && History.Count>0);
        public string PickLabel=>"采用 "+Name+" 的达标方案";
        public string LogLabel=>"查看 "+Name+" 的重试记录";
        public Action<Proposal,bool> RequestChoice;
        // A two-way binding also handles Toggle invoked through UI Automation.
        public bool UserChoice {get=>Chosen;set=>RequestChoice?.Invoke(this,value);}
        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
        public bool Chosen {
            get;
            set {
                if(field==value || !CanPick)return;
                field=value;
                PropertyChanged?.Invoke(this,new(nameof(UserChoice)));
            }
        }
        public string Name=>Item.FileName;
        public string Excess=>$"{Item.Excess:N0} B";
        public string Geometry {get;set;}="—";
        public string State {get;set;}="待试算";
        public string Detail {get;set;}=item.Tip;
        public Brush Tint {get;set;}=slate;
        public void Skip(string reason,string detail=null){
            State=reason;Tint=amber;Detail=detail??reason;
        }
        public override string ToString()=>Name+"  "+State;
    }
    RetrySource[] retrySources=[];
    Recipe retryBase;
    Proposal[] proposals=[];
    bool retryWorking,retryStop,retryEditing;
    bool Retrying=>RetryLayer?.Visibility==Visibility.Visible;
    int retryKind;
    string[] retryFields;
    (int Kind,string Input,bool Highlight) retryOptions;
    bool IsOverTarget(Photo p){
        var selected=p.individual??recipe;
        return p.Pending && !unconfirmed.ContainsKey(p.hash) && selected.mode==0 &&
            Passed(p,selected) && p.measured>selected.Limit(p.size);
    }
    bool SameQueue()=>Retrying && retryBase==recipe && retrySources.Length==photos.Count &&
        retrySources.SequenceEqual(photos.Select(RetrySource.Capture)) &&
        proposals.All(r=>IsOverTarget(r.Item)) && retryOptions==ReadRetry();

    static Recipe Smaller(Photo p,Recipe old,int kind,int value,bool highlight,RetryStep trace){
        if(!p.Pending || old is not {mode:0} || !old.Valid() || (old.locked&3)!=0 ||
           !Passed(p,old) || p.measured<=old.Limit(p.size) || kind is not (0 or 2 or 3 or 4) || value<=0)
            throw new ArgumentException("设置不适用");
        var next=old with{edge=kind==0?value:0,rule=kind,first=kind==0?0:value,second=0,
                          adaptive=(old.adaptive&~2)|(highlight?2:0)};
        if(!next.Valid())throw new ArgumentException("请检查尺寸");
        int longest=Math.Max(p.width,p.height);
        int Fit(Recipe plan){
            int e=plan.EdgeFor(p.width,p.height);
            return e==0 || e>=longest?longest:e&~1;
        }
        int edge=Fit(next);
        trace.Size=p.Geometry(next.EdgeFor(p.width,p.height));
        if(edge>=Fit(old))throw new ArgumentException("无法再缩小");
        if(Math.Min(p.width,p.height)<32 || longest>8192 || ((p.width|p.height)&1)!=0 ||
           p.width*(long)p.height>27000000 ||
           2*((Math.Min(p.width,p.height)*edge+longest)/(longest*2))<32)
            throw new ArgumentException("尺寸不支持");
        if(highlight && p.profile==false)throw new ArgumentException("高光参数不匹配");
        return next;
    }
    void OpenRetry(object sender,RoutedEventArgs e){
        if(busy || Comparing || Retrying || Curtain.Visibility==Visibility.Visible || !photos.Any(IsOverTarget))return;
        retryBase=recipe;retrySources=photos.Select(RetrySource.Capture).ToArray();
        busy=true;retryStop=false;
        MainArea.IsEnabled=false;
        MainArea.Effect=new BlurEffect{Radius=10};
        RetryLayer.Visibility=Visibility.Visible;
        retryEditing=true;
        retryFields=["2560","","1536","75","4","","95 85 75"];retryKind=2;
        RetryValue.Text=retryFields[retryKind];RetryHighlight.IsChecked=false;
        retryEditing=false;
        UpdateRetry(null,null);
        RetryValue.Focus();RetryValue.SelectAll();
    }
    void PickRetry(object sender,RoutedEventArgs e){
        if(!Retrying || retryWorking || TraceOpen)return;
        int kind=int.Parse((string)((Button)sender).Tag);
        if(kind==retryKind)return;
        retryFields[retryKind]=RetryValue.Text;
        retryKind=kind;
        retryEditing=true;RetryValue.Text=retryFields[kind];retryEditing=false;
        UpdateRetry(null,null);
        RetryValue.Focus();RetryValue.SelectAll();
    }
    (int Kind,string Input,bool Highlight) ReadRetry()=>
        (retryKind,RetryValue.Text,RetryHighlight.IsChecked==true);

    void PasteRetry(object sender,DataObjectPastingEventArgs e){
        if(retryKind!=StepDown)return;
        // A single-line TextBox would otherwise truncate multi-line pastes.
        if(e.DataObject.GetData(DataFormats.UnicodeText) is not string input){e.CancelCommand();return;}
        var clean=new string(input.Select(c=>c is >= '\t' and <= '\r'?' ':c).ToArray());
        e.DataObject=new DataObject(DataFormats.UnicodeText,clean);
        e.FormatToApply=DataFormats.UnicodeText;
    }

    void PrepareProposal(Proposal row,int[] values,bool highlight){
        var p=row.Item;
        var old=p.individual??recipe;
        var edges=new HashSet<int>();
        string reason="无法再缩小";
        foreach(int value in values){
            var trace=new RetryStep(RetryStepLabel(retryKind,value));
            row.History.Add(trace);
            if((old.locked&3)!=0){trace.Skip("图层已锁定");continue;}
            try{
                var plan=Smaller(p,old,retryKind==StepDown?3:retryKind,value,highlight,trace);
                int edge=plan.EdgeFor(p.width,p.height);
                if(!edges.Add(edge)){trace.Skip("像素尺寸重复");continue;}
                row.Steps.Add(plan);
                trace.Plan=plan;
            }catch(ArgumentException ex){
                reason=ex.Message;
                trace.Skip(reason.Length<=9?reason:"尺寸不支持",reason);
            }
        }
        if((old.locked&3)!=0){row.Skip("图层已锁定","主图或 HDR 增益图已锁定");return;}
        if(row.Steps.Count==0){row.Skip(reason.Length<=9?reason:"尺寸不支持",reason);return;}
        row.Plan=row.Steps[0];
        row.Geometry=retryKind==StepDown?$"可试 {row.Steps.Count} 档":p.Geometry(row.Plan.EdgeFor(p.width,p.height));
        if(retryKind==StepDown)row.Detail=string.Join("\n",row.Steps.Select(r=>
            $"{Recipe.Fraction(r.first)}%  ·  {p.Geometry(r.EdgeFor(p.width,p.height))}"));
    }

    void UpdateRetry(object sender,RoutedEventArgs e){
        if(!Retrying || retryWorking || retryEditing || TraceOpen)return;
        ResetRetryReview();
        retryOptions=ReadRetry();
        var (kind,input,highlight)=retryOptions;
        PaintChoices(RetryModes,kind);
        bool stepped=kind==StepDown;
        RetryValue.Width=stepped?229:78;
        RetryValue.MaxLength=stepped?0:9;
        RetryUnit.Text=kind switch{StepDown=>"",3=>"%",4=>"MP",_=>"px"};
        StepsGuide.Visibility=stepped?Visibility.Visible:Visibility.Collapsed;
        RetryGeometryTitle.Text=stepped?"长边比例与尺寸":"重试尺寸";
        RetryHelp.Text=kind switch{
            StepDown=>"大到小试，达标即停，可能更慢",
            0=>"长边 1,280–8,192 像素，向下取偶数",
            2=>"短边 1–99,999 像素，不放大",
            3=>"相对原片边长，最多三位小数",
            _=>"1 MP 为一百万像素，最多三位小数"
        };
        System.Windows.Automation.AutomationProperties.SetName(RetryValue,
            (kind switch{StepDown=>"逐档缩小，原片长边百分比，递减的二至六档",0=>"长边上限",2=>"短边上限",3=>"边长比例",_=>"总像素"})+" "+RetryUnit.Text);
        int value=stepped?0:Recipe.Quantity(input,kind>=3);
        int[] values=stepped?ParseRetrySteps(input):[value];
        bool valid=kind switch{StepDown=>values.Length>=2,0=>value is >=1280 and <=8192,3=>value is >0 and <=100000,_=>value>0};
        proposals=photos.Where(IsOverTarget).Select(p=>new Proposal(p)).ToArray();
        foreach(var row in proposals){
            if(!valid){row.Skip("请检查输入");continue;}
            PrepareProposal(row,values,highlight);
        }
        RetryRows.ItemsSource=proposals;
        RetryCount.Text=$"全队列超标 {proposals.Length} 张";
        int count=proposals.Count(r=>r.Plan!=null);
        RetryAction.Content=count>0?$"重新试算 {count} 张":"暂无可重试项";
        RetryAction.IsEnabled=count>0;
        RetryNotice.Text=!valid&&stepped?"请按严格降序输入 2–6 档，每档为 0.001% 至 100%，最多三位小数。":
            !valid?"请检查尺寸和单位。比例不可超过 100%，总像素上限为 999.999 MP。":
            count==0?"没有可继续缩小的项。请检查尺寸、图层锁定或高光选项。":
            $"可重试 {count} 张，跳过 {proposals.Length-count} 张。确认采用后才会更新单张设置。";
    }
    void CancelRetry(object sender,RoutedEventArgs e){
        if(!Retrying)return;
        if(retryWorking){
            retryStop=true;RetryCancel.IsEnabled=false;
            RetryNotice.Text="正在结束当前操作。取消后不会采用任何结果。";
            return;
        }
        LeaveRetry();
    }
    void LeaveRetry(){
        retryStop=retryWorking=busy=false;
        ResetRetryReview();
        RetryLayer.Visibility=Visibility.Collapsed;
        RetryForm.IsEnabled=RetryCancel.IsEnabled=true;RetryCancel.Content="关闭";
        RetryRows.ItemsSource=null;proposals=[];retrySources=[];retryBase=null;
        MainArea.IsEnabled=true;MainArea.Effect=null;
        UpdateTotals();
        if(RetryEntry.Visibility==Visibility.Visible)RetryEntry.Focus();else Queue.Focus();
    }

    static RetryResult ParseRetry(JsonElement reply,Photo p,Recipe plan){
        CheckSize(reply,p,plan);
        int N(string key)=>reply.GetProperty(key).GetInt32();
        string S(string key)=>reply.GetProperty(key).GetString();
        int bytes=N("output"),limit=plan.Limit(p.size);
        int main=N("main"),sub=N("sub"),photo=N("primary"),gain=N("gain");
        if(S("file")!="" || N("original")!=p.size || !p.hash.Equals(S("source_sha256"),StringComparison.OrdinalIgnoreCase)
            || S("output_sha256") is not {Length:64} hash || !hash.All(Uri.IsHexDigit)
            || N("target")!=limit || N("ratio")!=plan.ratio || N("mode")!=0 || N("locked")!=plan.locked ||
            bytes<=0 || bytes>=p.size || photo<=0 || gain<=0 || main<=0 || sub<0 ||
            (sub>0)!=(p.videos==2) || (long)photo+gain+main+sub>bytes ||
            N("main_frames") is <1 or >2048 || N("sub_frames") is <0 or >2048 || (N("sub_frames")>0)!=(p.videos==2) ||
            N("quality") is <0 or >100 || N("gain_quality") is <0 or >100 ||
            N("adaptive_photo") is <0 or >1 || N("adaptive_gain") is <0 or >1)
            throw new InvalidDataException("试算回执与原片或设置不符");
        string detail=$"试算 {ResultSize(bytes)}  ·  减少 {1-(double)bytes/p.size:P1}\n试算副本 {bytes:N0} 字节\n"+
            $"{N("width")} × {N("height")}  ·  {plan.GeometryLabel()}"+(plan.EnhanceHighlights()?"  ·  高光优化":"")+
            (plan.Refine()?"  ·  余量精修":"")+$"\n主图 {MB(photo)}  ·  增益图 {MB(gain)}\n主视频 {MB(main)}"+
            (sub>0?$"  ·  副视频 {MB(sub)}":"");
        return new(bytes,detail,TrialProof.Bound(p,plan,bytes,reply));
    }
    async void RunRetry(object sender,RoutedEventArgs e){
        if(!Retrying || retryWorking || TraceOpen)return;
        if(ReviewingRetry)await AdoptRetry();
        else await MeasureRetry((p,plan)=>Engine("trial",p.path,"-",plan.EngineJson(p.width,p.height),p.hash));
    }
    void StartRetryWork(){
        retryWorking=true;retryStop=false;
        RetrySelection.IsEnabled=RetryRows.IsEnabled=false;
        RetryAction.IsEnabled=RetryForm.IsEnabled=false;
        RetryCancel.Content="取消";RetryCancel.Focus();
    }
    void RetryInvalid(string note){
        LeaveRetry();Say(note+"，未采用任何结果。请重新试算。");
    }
    async Task MeasureRetry(Func<Photo,Recipe,Task<JsonElement>> engine){
        if(!Retrying || retryWorking || ReviewingRetry || TraceOpen)return;
        var candidates=proposals.Where(r=>r.Plan!=null).ToArray();
        if(candidates.Length==0)return;
        if(!SameQueue()){RetryInvalid("队列或设置已变化");return;}
        StartRetryWork();
        int over=0,failed=0;
        bool stepped=retryKind==StepDown;
        try{
            for(int i=0;i<candidates.Length && !retryStop;i++){
                var row=candidates[i];
                var p=row.Item;
                RetryStep active=null;
                try{
                    foreach(var trace in row.History){
                        if(retryStop)break;
                        if(trace.Plan==null)continue;
                        var plan=trace.Plan;
                        active=trace;
                        row.Plan=plan;row.Attempts++;
                        trace.Attempt=row.Attempts;
                        string fraction=stepped?Recipe.Fraction(plan.first)+"%":"";
                        var geometry=p.Geometry(plan.EdgeFor(p.width,p.height));
                        if(stepped)row.Geometry=$"{fraction}  ·  第 {row.Attempts} 次\n{geometry}";
                        RetryNotice.Text=$"正在重新试算 {i+1} / {candidates.Length}  ·  "+
                            (stepped?$"{fraction}  ·  第 {row.Attempts} 次":"不保存照片");
                        row.State="试算中…";RetryRows.Items.Refresh();RetryRows.ScrollIntoView(row);
                        var reply=await engine(p,plan);
                        if(retryStop)break;
                        var result=ParseRetry(reply,p,plan);
                        if(stepped)result=result with{Detail=result.Detail+$"\n逐档缩小  ·  {fraction}  ·  尝试 {row.Attempts} 次"};
                        int excess=result.Bytes-plan.Limit(p.size);
                        trace.Record(result.Bytes,excess);
                        if(excess>0){
                            // Only a valid measured overshoot permits a smaller attempt.
                            if(row.Attempts<row.Steps.Count)continue;
                            row.Skip($"仍超 {excess:N0} B"+(stepped?$"\n{result.Bytes:N0} B":""),result.Detail);over++;
                        }else{
                            row.Result=result;row.Detail=result.Detail;
                            row.State=$"达标  {result.Bytes:N0} B";row.Tint=Brushes.Teal;
                        }
                        break;
                    }
                }catch(Exception ex){
                    active?.Fail(ex.Message);
                    row.Skip("试算失败",ex.Message);failed++;
                }
                foreach(var step in row.History.Where(x=>x.Plan!=null && x.Attempt==0))
                    step.Skip(row.Result!=null?"已达标，停止":"前档失败，停止");
            }
            if(retryStop){LeaveRetry();return;}
            if(!SameQueue()){RetryInvalid("队列或设置已变化");return;}
            retryWorking=false;
            RetryForm.IsEnabled=true;RetryCancel.Content="关闭";
            BeginRetryReview(over,failed,proposals.Length-candidates.Length);
        }catch(Exception){RetryInvalid("重试中断");}
    }
    async Task AdoptRetry(){
        if(!CanReviewRetry)return;
        var ready=ChosenRetries();
        if(ready.Length==0)return;
        StartRetryWork();
        var held=new List<FileStream>();
        try{
            if(!SameQueue()){RetryInvalid("队列或设置已变化");return;}
            // Keep read handles until the UI-thread commit, so an earlier
            // source cannot be changed while later digests are checked.
            foreach(var row in ready){
                var p=row.Item;
                RetryNotice.Text=$"重新核对原片 {held.Count+1} / {ready.Length}…";
                var file=await Task.Run(()=>{
                    var f=File.OpenRead(p.path);
                    try{
                        if(!OriginalMatches(p))throw new IOException();
                        return f;
                    }catch{f.Dispose();throw;}
                });
                held.Add(file);
                if(retryStop){LeaveRetry();return;}
            }
            if(!SameQueue() || !ready.SequenceEqual(ChosenRetries())){RetryInvalid("队列或设置已变化");return;}
            foreach(var row in ready){
                var p=row.Item;
                p.individual=p.tested=row.Plan;
                p.measured=row.Result.Bytes;p.measurement=row.Result.Detail;p.proof=row.Result.Proof;
                p.error="";p.oversize=false;
            }
        }catch(Exception){RetryInvalid("原片已变化或无法核对");return;}
        finally{foreach(var stream in held)stream.Dispose();}
        LeaveRetry();
        Queue.Items.Refresh();ShowChoices();RefreshPhoto();
        if(Current!=null)Queue.ScrollIntoView(Current);
        Say($"已采用 {ready.Length} 张达标结果  ·  仅更新单张设置和试算，未保存照片");
    }
}
