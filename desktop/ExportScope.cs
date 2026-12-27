using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace Luma;

public partial class Shell {
    enum ExportTarget { All, Current, Tested, Within }
    ExportTarget exportTarget;
    string destinationHint="";
    sealed class DeliveryUnknown(Exception cause):IOException("没有收到完整的另存回执",cause);

    static bool Passed(Photo p,Recipe selected)=>p.tested==selected && p.measured>0 && p.measured<p.size;
    static bool Within(Photo p,Recipe selected)=>selected.mode!=2 && Passed(p,selected) &&
        p.measured<=selected.Limit(p.size);

    // The same predicate drives the count and the export snapshot. An empty
    // filter never falls back to processing every item. Do not persist it.
    bool Include(Photo p,Photo current){
        if(!p.Pending)return false;
        Recipe selected=p.individual??recipe;
        return exportTarget switch{
            ExportTarget.All=>true,
            ExportTarget.Current=>p==current,
            ExportTarget.Tested=>Passed(p,selected),
            ExportTarget.Within=>Within(p,selected),
            _=>false
        };
    }
    Photo[] ExportItems(){
        var current=Current;
        return photos.Where(p=>Include(p,current)).ToArray();
    }
    Photo[] TrialItems(){
        var current=Current;
        return photos.Where(p=>p.Pending && (exportTarget!=ExportTarget.Current || p==current)).ToArray();
    }
    Recipe ExportPlan(Photo p){
        var plan=p.individual??recipe;
        // Re-encoding still verifies the final bytes. A prior trial alone is
        // not a guarantee; only this export receives the strict size limit.
        return exportTarget==ExportTarget.Within?plan with{mode=1}:plan;
    }
    void SelectExports(object sender,RoutedEventArgs e){
        if(busy || Comparing || Curtain.Visibility==Visibility.Visible ||
           sender is not Button {Tag:string id} || !int.TryParse(id,out var selected) ||
           !Enum.IsDefined(typeof(ExportTarget),selected))return;
        exportTarget=(ExportTarget)selected;
        UpdateTotals();
        Say(exportTarget switch{
            ExportTarget.Current=>"试算和另存都只处理选中的一张。切换照片会改变目标。",
            ExportTarget.Tested=>"只另存按现有设置试算成功的照片，包含超出近似目标的结果。",
            ExportTarget.Within=>"只另存试算未超标的照片，本轮会严格封顶。跳过按画质、未试算和失败项。",
            _=>"另存全部待处理项，包含未试算和上次失败的照片。"
        });
    }
    void ShowExportScope(){
        var selected=ExportItems();
        var all=photos.Where(p=>p.Pending).ToArray();
        int held=photos.Count(p=>p.NeedsReview);
        int over=all.Count(IsOverTarget);
        PickEntry.Visibility=CanPickScope && selected.Any(p=>!unconfirmed.ContainsKey(p.hash))?
            Visibility.Visible:Visibility.Collapsed;
        RetryEntry.Visibility=over>0?Visibility.Visible:Visibility.Collapsed;
        RetryEntry.ToolTip=$"重新试算队列中超出近似目标的 {over} 张照片，确认后仅采用达标项";
        PaintChoices(SaveScope,(int)exportTarget);
        Again.Visibility=Current is {NeedsReview:true} or {result.Length:>0}?Visibility.Visible:Visibility.Collapsed;
        Again.Content=Current?.NeedsReview==true?"核对结果":"重新入队";
        Again.ToolTip=Current?.NeedsReview==true?"核对这张照片的结果，再决定是否允许重试":"重新处理本张，保留之前的副本";
        Start.IsEnabled=selected.Length>0;
        MeasureQueue.IsEnabled=TrialItems().Length>0;
        MeasureQueue.Content=exportTarget switch{
            ExportTarget.Current=>"试算本张",
            ExportTarget.Tested or ExportTarget.Within=>"试算队列",
            _=>"只试算"
        };
        MeasureQueue.ToolTip=exportTarget==ExportTarget.Current?"只试算选中照片，不保存":
            "重新试算全部待处理照片，不保存。会更新试算通过和未超标的范围。";
        Start.Content=selected.Length>0?$"生成 {selected.Length} 张副本":
            all.Length==0?"生成轻量副本":exportTarget==ExportTarget.Current?"本张无需另存":"没有符合项";
        int individual=selected.Count(p=>p.individual!=null);
        var tested=selected.Where(p=>Passed(p,p.individual??recipe)).ToArray();
        string note=selected.Length>0?$"待处理 {all.Length} 张  ·  本轮 {selected.Length} 张":"仅生成新副本，保留原件";
        if(individual>0)note+=$"  ·  {individual} 张单独设置";
        if(selected.Length==0 && all.Length>0)note=exportTarget==ExportTarget.Current?
            "请选择待处理照片，或切换另存范围":exportTarget==ExportTarget.Within?
            "先试算队列，按画质和超标项不计入":"先试算队列，或采用单张试算结果";
        if(tested.Length>0)note=$"试算 {tested.Length}/{selected.Length} 张通过  ·  预计 {MB(tested.Sum(p=>(long)p.measured))}"+
            (individual>0?$"\n{individual} 张沿用单独设置":$"\n本轮另存范围 {selected.Length}/{all.Length} 张");
        else if(selected.Length>0)note+=$"\n选中原件 {MB(selected.Sum(p=>(long)p.size))}  ·  仅另存副本";
        if(exportTarget==ExportTarget.Within && selected.Length>0)
            note=$"试算未超标 {selected.Length}/{all.Length} 张  ·  另存时严格封顶\n预计 {MB(tested.Sum(p=>(long)p.measured))}  ·  不含按画质";
        if(held>0)note=$"待核对 {held} 张，不会自动重试\n本轮可另存 {selected.Length} 张"+
                (exportTarget==ExportTarget.Within?"  ·  严格封顶":"");
        Estimate.Text=note;
        Estimate.ToolTip=note;
        Open.IsEnabled=Current?.NeedsReview==true || latest!="";
        Open.ToolTip=Current?.NeedsReview==true?Current.reviewDirectory:latest;
        if(Current?.NeedsReview==true)Destination.Text=Current.reviewDirectory;
        else Destination.Text=destinationHint!=""?destinationHint:folder;
    }

    sealed record PendingReceipt(string Directory,string Name,string Message,bool Unavailable=false);
    // Session-only, keyed by source contents. Clearing or reordering the
    // queue cannot silently turn a pending receipt into a fresh export.
    readonly Dictionary<string,PendingReceipt> unconfirmed=new(StringComparer.OrdinalIgnoreCase);
    void CheckReceipt(Photo p){
        if(p.hash!="" && unconfirmed.TryGetValue(p.hash,out var pending)){
            if(pending.Unavailable){
                // Preserve the source and professional choices. A replaced
                // output must not be previewed as the verified result.
                p.result="";p.bytes=0;p.publishedLimit=0;p.copy=null;
            }
            p.reviewDirectory=pending.Directory;
            p.reviewName=pending.Name;
            p.error=pending.Message;
            p.ForgetTrial();
        }
    }
    static SavedCopy CheckPublished(Photo p,JsonElement j,string path,int amount){
        int primary=j.GetProperty("primary").GetInt32();
        if(primary<=0 || primary>amount || j.GetProperty("original").GetInt32()!=p.size ||
            !p.hash.Equals(j.GetProperty("source_sha256").GetString(),StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("回执中的原片或组成大小不一致");
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        var digest=j.GetProperty("output_sha256").GetString();
        if(stream.Length!=amount ||
            !Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)).Equals(
                digest,StringComparison.OrdinalIgnoreCase))
            throw new IOException("副本与回执不一致");
        return new(path,amount,digest,FileKey.Read(stream));
    }

    // Inspect the new batch directory only after an export fails. The engine
    // already performs its own complete readback. Anything written outside of
    // its success report must stay out of automatic retries.
    bool HoldAfterError(Photo p,string dir,HashSet<string> reported,Exception reason,bool received){
        string possible="";
        bool unknown=received || reason is DeliveryUnknown;
        try{
            foreach(var file in Directory.EnumerateFiles(dir)){
                string ext=Path.GetExtension(file);
                if(!ext.Equals(".jpg",StringComparison.OrdinalIgnoreCase) &&
                   !ext.Equals(".jpeg",StringComparison.OrdinalIgnoreCase))continue;
                if(reported.Contains(Path.GetFileName(file)))continue;
                unknown=true;
                if(possible!=""){possible="";break;}
                possible=Path.GetFileName(file);
            }
        }catch(Exception){unknown=true;}
        p.error=reason.Message;
        if(!unknown)return false;
        p.reviewDirectory=dir;
        p.reviewName=possible;
        p.error="副本可能已经写入。请先打开结果核对，避免重复另存。"+
                (possible==""?"":$"\n可能的副本  {possible}")+"\n"+dir+"\n"+reason.Message;
        p.ForgetTrial();
        unconfirmed[p.hash]=new(p.reviewDirectory,p.reviewName,p.error);
        return true;
    }
    static string PublishedName(JsonElement reply){
        string file=reply.GetProperty("file").GetString();
        if(string.IsNullOrWhiteSpace(file) || Path.GetFileName(file)!=file || Path.IsPathRooted(file) ||
           file.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || !file.EndsWith(".jpg",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("回执中的副本名无效");
        return file;
    }
    void ResolveHeld(Photo p,Func<string,bool> confirm){
        if(!p.NeedsReview || busy || p!=Current)return;
        string body="原片  "+p.FileName+"\n"+(p.reviewName==""?"":"可能的副本  "+p.reviewName+"\n")+
            "\n请先点「打开结果」核对文件夹，已生成的副本会保留。\n"+p.reviewDirectory+
            "\n\n已确认需要再生成一份，并将这张原片重新入队吗？此操作不会立即保存。";
        if(!confirm(body) || busy || Current!=p)return;
        unconfirmed.Remove(p.hash);
        p.reviewDirectory=p.reviewName=p.error="";
        p.ForgetTrial();
        Queue.Items.Refresh();RefreshPhoto();UpdateTotals();
        Say("本张已重新入队，已写入的文件保持不变");
    }
}
