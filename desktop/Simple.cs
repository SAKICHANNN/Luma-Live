using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace Luma;

public partial class Shell {
    enum SimpleStep { Home, Checking, Ready, Saving, Finished }
    sealed record NoteLine(string Name,string Reason);
    SimpleStep step;
    readonly List<Photo> simplePhotos=new();
    readonly List<NoteLine> omitted=new();
    readonly List<NoteLine> failures=new();
    int simpleTarget=3_000_000,notChecked,remaining,selectedSimple;
    string simpleFolder="",simpleOutput="",simpleIssue="";
    bool stopSimple;
    bool SimpleMode=>EasyRoot?.Visibility==Visibility.Visible;
    bool EasyWorking=>step is SimpleStep.Checking or SimpleStep.Saving;
    bool SheetOpen=>EasyOverlay.Visibility==Visibility.Visible;
    bool CanChange=>SimpleMode && !EasyWorking && !SheetOpen && !DetailOpen && !verifyingCopies;
    Photo[] toSave=[],onStage=[];
    Photo SimplePhoto=>selectedSimple>=0&&selectedSimple<onStage.Length?onStage[selectedSimple]:null;
    // Unknown writes require the existing folder review. For a previously
    // confirmed but now missing file the simple UI offers a fresh check.
    bool UnknownWrite(Photo p)=>unconfirmed.TryGetValue(p.hash,out var hold)&&!hold.Unavailable;
    bool NeedsAttention(Photo photo)=>photo.NeedsReview||UnknownWrite(photo);
    string OmitWhy(Photo p)=>NeedsAttention(p)?"请先核对上次的副本":
        AlreadySaved(p)?p.copyUnavailable?"之前的副本暂时无法核对":"本次已保存过副本":
        p.size<=simpleTarget?"原片已经不超过目标大小":"";
    Photo[] Eligible()=>simplePhotos.Where(p=>p.Pending && OmitWhy(p)=="").ToArray();

    static string SimpleDefault=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures,
        Environment.SpecialFolderOption.DoNotVerify),"Luma");
    void ShowSimple(){
        if(busy || Comparing || Retrying || Picking || Curtain.Visibility==Visibility.Visible)return;
        if(simpleFolder=="")simpleFolder=SimpleDefault;
        Professional.Visibility=Visibility.Collapsed;
        EasyRoot.Visibility=Visibility.Visible;
        EasySurface.IsEnabled=true;
        EasyOverlay.Visibility=Visibility.Collapsed;
        FitSimple(Surface.ActualWidth,Surface.ActualHeight);
        if(step==SimpleStep.Ready)ReviewSelection();
        else if(step==SimpleStep.Finished)ShowCompletion();
        else ShowHome();
    }
    static Photo SimpleSource(Photo p)=>new(p.path){hash=p.hash,size=p.size,width=p.width,height=p.height,
        orientation=p.orientation,videos=p.videos,sizes=p.sizes.ToArray(),profile=p.profile};
    static void AttachSimpleResult(Photo queued,Photo saved){
        queued.result=saved.result;queued.bytes=saved.bytes;queued.resultPrimary=saved.resultPrimary;
        queued.resultWidth=saved.resultWidth;queued.resultHeight=saved.resultHeight;queued.error="";
        queued.publishedLimit=saved.publishedLimit;queued.copy=saved.copy;
    }
    // Explicit hand-off only. Do not copy options or trial data across modes.
    void OpenProfessional(){
        StopInline();
        if(!CanChange)return;
        var known=photos.Where(p=>p.hash!="").GroupBy(p=>p.hash,StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g=>g.Key,g=>g.First(),StringComparer.OrdinalIgnoreCase);
        Photo focus=null,firstHeld=null;
        foreach(var p in simplePhotos){
            if(!known.TryGetValue(p.hash,out var other)){
                other=SimpleSource(p);
                if(p.result!="")AttachSimpleResult(other,p);
                photos.Add(other);Queue.Items.Add(other);known[p.hash]=other;
            }
            if(unconfirmed.ContainsKey(p.hash))CheckReceipt(other);
            if(other.NeedsReview)firstHeld??=other;
            if(focus==null || p==SimplePhoto)focus=other;
        }
        EasyRoot.Visibility=Visibility.Collapsed;
        Professional.Visibility=Visibility.Visible;
        focus=firstHeld??focus;
        if(focus!=null)Queue.SelectedItem=focus;
        Queue.Items.Refresh();ShowChoices();RefreshPhoto();UpdateTotals();
        if(Queue.SelectedItem!=null)Queue.ScrollIntoView(Queue.SelectedItem);
        Say("专业模式  ·  使用你的专业设置，单独调整不会改变简洁模式的选项。");
        LeavePro.Focus();
    }
    void ReturnEasy(object sender,RoutedEventArgs e){
        if(!SimpleMode)StopInline();
        if(SimpleMode || busy || Comparing || Retrying || Picking || Curtain.Visibility==Visibility.Visible)return;
        if(step==SimpleStep.Home && photos.Any(p=>p.Pending || p.NeedsReview)){
            foreach(var item in photos.Where(p=>p.Pending || p.NeedsReview)){
                if(LocalPath(item.path))simplePhotos.Add(SimpleSource(item));
                else omitted.Add(new(item.FileName,"请先复制到本机再选择"));
            }
            step=SimpleStep.Ready;
        }
        if(step is SimpleStep.Ready or SimpleStep.Finished){
            bool resolved=false;
            foreach(var p in simplePhotos){
                if(p.NeedsReview&&!unconfirmed.ContainsKey(p.hash)){
                    p.reviewDirectory=p.reviewName=p.error="";
                    resolved=true;
                }
                if(UnknownWrite(p))CheckReceipt(p);
                else if(unconfirmed.ContainsKey(p.hash))p.copyUnavailable=true;
            }
            if(resolved && step==SimpleStep.Finished){
                // The professional review explicitly returned the item to the
                // queue. Rebuild the selection, never submit it automatically.
                step=SimpleStep.Ready;simpleIssue="";remaining=0;
            }
        }
        ShowSimple();
    }
    void ForgetSelection(){
        StopInline();
        simplePhotos.Clear();omitted.Clear();failures.Clear();
        simpleIssue=simpleOutput="";remaining=notChecked=selectedSimple=0;
        toSave=onStage=[];EasyImage.Source=null;
    }
    async void ChooseEasy(object sender,RoutedEventArgs e){
        StopInline();
        if(!CanChange)return;
        var pick=new OpenFileDialog{Title="选择 OPPO 实况照片",Multiselect=true,Filter="实况照片|*.jpg;*.jpeg"};
        if(pick.ShowDialog(this)==true)await InspectEasy(pick.FileNames);
    }
    static bool LocalPath(string value){
        try{return Path.IsPathFullyQualified(value) && !value.StartsWith(@"\\") &&
        new DriveInfo(Path.GetPathRoot(value)!).DriveType!=DriveType.Network;}
        catch(Exception){return false;}
    }

    const string ComponentHelp="请完整解压 Luma，保留 Luma.exe 旁的 luma-engine 文件夹及其中的文件，然后重试。";
    bool EngineReady(){
        if(File.Exists(EnginePath))return true;
        Explain("缺少处理组件",ComponentHelp,step==SimpleStep.Home?EasyChoose:EasyPrimary);
        return false;
    }
    bool CanContinueBatch=>step==SimpleStep.Finished && stopSimple && remaining>0 &&
        !toSave.Any(NeedsAttention);
    async void AnotherClick(object sender,RoutedEventArgs e){
        if(!CanChange)return;
        if(!CanContinueBatch){ChooseEasy(sender,e);return;}
        var rest=toSave.TakeLast(remaining).ToArray();
        await InspectEasy(rest.Select(p=>p.path).ToArray(),
            rest.ToDictionary(p=>p.path,p=>p.hash,StringComparer.OrdinalIgnoreCase));
    }
    async Task InspectEasy(string[] paths,Dictionary<string,string> remainingSources=null){
        if(!CanChange||paths.Length==0)return;
        if(!EngineReady())return;
        ForgetSelection();
        step=SimpleStep.Checking;stopSimple=false;
        ShowProgress(0,paths.Length,null);
        var pathsSeen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var digests=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int completed=0;
        foreach(var raw in paths){
            if(stopSimple)break;
            ShowProgress(++completed,paths.Length,null);
            string label="所选文件";
            try{
                string source=Path.GetFullPath(raw);
                label=Path.GetFileName(source);
                if(!LocalPath(source)){omitted.Add(new(label,"请先复制到本机再选择"));continue;}
                if(!pathsSeen.Add(source)){omitted.Add(new(label,"重复的照片"));continue;}
                if(!File.Exists(source)){omitted.Add(new(label,"找不到照片或文件无法读取"));continue;}
                var j=await Engine("inspect",source);
                var p=new Photo(source){
                    hash=j.GetProperty("digest").GetString(),size=j.GetProperty("size").GetInt32(),
                    width=j.GetProperty("width").GetInt32(),height=j.GetProperty("height").GetInt32(),
                    videos=j.GetProperty("videos").GetInt32(),orientation=j.GetProperty("orientation").GetInt32(),
                    sizes=j.GetProperty("sizes").EnumerateArray().Select(x=>x.GetInt32()).ToArray()
                };
                if(p.hash is not {Length:64}||!p.hash.All(Uri.IsHexDigit)||p.sizes.Length!=4||
                    p.size<=0||p.sizes[0]<=0||p.videos is not (1 or 2))throw new InvalidDataException();
                if(remainingSources!=null && (!remainingSources.TryGetValue(source,out var original) ||
                    !p.hash.Equals(original,StringComparison.OrdinalIgnoreCase))){
                    omitted.Add(new(label,"原片已变动，请重新选择"));continue;
                }
                if(!digests.Add(p.hash)){omitted.Add(new(label,"内容相同，只保留一张"));continue;}
                p.profile=await Task.Run(()=>FitProfile(source,p.sizes[0]));
                if(savedThisSession.TryGetValue(p.hash,out var copy))
                    RecordAvailability(p,await Task.Run(copy.Matches));
                if(UnknownWrite(p))CheckReceipt(p);
                simplePhotos.Add(p);
            }catch(System.ComponentModel.Win32Exception){
                notChecked=paths.Length-completed+1;
                ReviewSelection();
                Explain("无法启动处理组件",ComponentHelp,EasyPrimary);
                return;
            }catch(Exception){
                omitted.Add(new(label,"无法读取，或不是支持的 OPPO 实况照片"));
            }
        }
        notChecked=paths.Length-completed;
        ReviewSelection();
    }
    void EasyOutput(object sender,RoutedEventArgs e){
        StopInline();
        if(!CanChange || step!=SimpleStep.Ready)return;
        var pick=new OpenFolderDialog{Title="选择副本保存位置"};
        if(pick.ShowDialog(this)!=true)return;
        try{
            if(!LocalPath(pick.FolderName))throw new IOException();
            simpleFolder=pick.FolderName;
            DisplayPath();
        }catch(Exception){Explain("请选择本机文件夹","网络位置可能无法安全保存副本，请选择本机上的其他文件夹。",ChangeFolder);}
    }
    void RequestEasyStop(){
        if(!EasyWorking||stopSimple)return;
        stopSimple=true;EasyPrimary.IsEnabled=false;
        ProgressLabel.Text=step==SimpleStep.Saving?"完成当前照片后停止，已保存的副本会保留。":"检查完当前照片后停止。";
    }
    // The everyday flow has no pre-approved trial. It uses the regular
    // encode operation with its own immutable recipe and the inspected digest.
    static Task<JsonElement> WriteSimple(Photo p,string dir,Recipe plan)=>
        Engine("encode",p.path,dir,plan.EngineJson(p.width,p.height),p.hash);
    async Task SaveSimple(Func<Photo,string,Recipe,Task<JsonElement>> encode){
        StopInline();
        if(!CanChange || step!=SimpleStep.Ready || toSave.Length==0)return;
        if(!EngineReady())return;
        if(!toSave.SequenceEqual(Eligible())){ReviewSelection();return;}
        var batch=toSave;
        simpleIssue=simpleOutput="";
        var plan=new Recipe(target:simpleTarget);
        step=SimpleStep.Saving;stopSimple=false;
        remaining=batch.Length;
        ShowProgress(0,batch.Length,batch[0]);
        var confirmed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try{
            if(!LocalPath(simpleFolder))throw new IOException();
            string dir=Path.Combine(simpleFolder,"Luma-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..10]);
            if(Directory.Exists(dir))throw new IOException();
            Directory.CreateDirectory(dir);simpleOutput=dir;
            foreach(var p in batch){
                if(stopSimple)break;
                ShowProgress(batch.Length-remaining+1,batch.Length,p);
                bool received=false;
                remaining--;
                try{
                    var j=await encode(p,dir,plan);received=true;
                    CheckSize(j,p,plan);
                    string name=PublishedName(j),path=Path.Combine(dir,name);
                    int bytes=j.GetProperty("output").GetInt32();
                    if(bytes<=0 || bytes>=p.size || confirmed.Contains(name) ||
                        j.GetProperty("target").GetInt32()!=plan.target || j.GetProperty("mode").GetInt32()!=plan.mode)
                        throw new InvalidDataException();
                    var copy=await Task.Run(()=>CheckPublished(p,j,path,bytes));
                    p.resultWidth=j.GetProperty("width").GetInt32();p.resultHeight=j.GetProperty("height").GetInt32();
                    p.resultPrimary=j.GetProperty("primary").GetInt32();
                    p.bytes=bytes;p.publishedLimit=plan.target;p.result=path;
                    confirmed.Add(name);
                    RememberCopy(p,copy);
                    // Mark the same source once. A later deliberate professional
                    // requeue must survive switching between the two views.
                    foreach(var match in photos.Where(item=>item.hash==p.hash && item.Pending))AttachSimpleResult(match,p);
                }catch(Exception ex){
                    if(HoldAfterError(p,dir,confirmed,ex,received)){
                        foreach(var match in photos.Where(item=>item.hash==p.hash))CheckReceipt(match);
                        simpleIssue="有 1 张可能已经保存。请先查看文件夹，避免重复保存。";
                        break;
                    }
                    if(ex is System.ComponentModel.Win32Exception){
                        simpleIssue=ComponentHelp;
                        failures.Add(new(p.FileName,"无法启动处理组件"));break;
                    }
                    failures.Add(new(p.FileName,ex.Message.Contains("变化") || ex.Message.Contains("source changed")?"原片已变动，请重新选择":
                        "未能生成更小的副本，请检查原片和可用空间"));
                }
            }
        }catch(Exception){
            simpleIssue="无法保存到这个位置，请检查可用空间或更换文件夹。";
        }finally{ShowCompletion();}
    }
}
