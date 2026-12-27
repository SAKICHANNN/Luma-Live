#if DEBUG
// Isolated synthetic WPF tests. Does not use a display window, camera files,
// the production engine, shared settings, existing directories or dialogs.
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Security.Cryptography;
namespace Luma;

public static class QueueCheck46 {
    [STAThread] public static int Main(){
        try{Shell.VerifyQueue46();return 0;}
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
public partial class Shell {
    internal static void VerifyQueue46(){
        if(Directory.EnumerateFileSystemEntries(".").Any() ||
            SettingsPath!=Path.GetFullPath(".build/ui-check/presets-045.json"))throw new Exception("Use fresh working directory and DEBUG");
        string root=Path.GetFullPath("cases");
        Directory.CreateDirectory(root);
        int tests=0;
        void Check(bool pass,string note){
            if(!pass)throw new Exception("FAILED "+note);
            Console.WriteLine($"{++tests} {note}");
        }
        static string Digest(byte[] b)=>Convert.ToHexString(SHA256.HashData(b));
        byte[] jpeg;
        using(var f=new MemoryStream()){
            var encoder=new JpegBitmapEncoder();
            var pixels=new byte[240*180*3];
            for(int y=0;y<180;y++)for(int x=0;x<240;x++){
                int j=3*(y*240+x);
                pixels[j]=(byte)(242-x/8);pixels[j+1]=(byte)(148+y/2);pixels[j+2]=(byte)(150+x/3);
            }
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(240,180,96,96,PixelFormats.Bgr24,null,pixels,240*3)));
            encoder.Save(f);jpeg=f.ToArray();
        }
        Photo Item(Shell s,int id){
            string name=Path.Combine(root,"实况-"+id.ToString("D3")+".jpg");
            var bytes=jpeg.Concat(BitConverter.GetBytes(id)).ToArray();
            if(!File.Exists(name))File.WriteAllBytes(name,bytes);
            var p=new Photo(name){size=10000000,width=240,height=180,videos=2,sizes=[jpeg.Length,1,1,1],hash=Digest(bytes)};
            s.CheckReceipt(p);s.photos.Add(p);s.Queue.Items.Add(p);
            return p;
        }
        Shell Build(string id,int n=3){
            var x=new Shell{folder=Path.Combine(root,id),recipe=new Recipe()};
            Directory.CreateDirectory(x.folder);
            for(int i=0;i<n;i++)Item(x,i);
            x.Queue.SelectedIndex=0;x.UpdateTotals();
            return x;
        }
        static void Mark(Photo p,Recipe plan,int count){
            p.tested=plan;p.measured=count;p.oversize=plan.mode==0 && count>plan.Limit(p.size);
            p.measurement=count>0?"试算通过":"试算未通过";
        }
        Task<JsonElement> Publish(Photo p,string dir,Recipe plan,string dest,string fault=""){
            byte[] data=jpeg;
            using(var file=File.Open(Path.Combine(dir,dest),FileMode.CreateNew))file.Write(data);
            int edge=plan.EdgeFor(p.width,p.height);
            if(fault=="engine")throw new IOException("readback");
            if(fault=="partial-JSON")return Task.FromResult(JsonSerializer.SerializeToElement(new{file=dest}));
            return Task.FromResult(JsonSerializer.SerializeToElement(new {
                width=fault=="geometry"?9:p.width,height=p.height,edge,primary=data.Length,
                file=fault=="nested"?"sub/"+dest:fault=="same-name"?"ok.jpg":dest,
                output=fault=="amount"?data.Length+1:fault=="over"?3000100:data.Length,
                original=fault=="original-size"?10:p.size,source_sha256=fault=="original"?"unknown":p.hash,
                output_sha256=fault=="receipt"?"unknown":Digest(data)
            }));
        }
        void Snapshot(Shell s,string name,int w,int h){
            s.Surface.Measure(new Size(w,h));s.Surface.Arrange(new Rect(0,0,w,h));s.Surface.UpdateLayout();
            s.Capture(name+".png");
            var controls=new FrameworkElement[]{s.Start,s.Again,s.ScopeAll,s.ScopeOne,s.ScopePassed,s.ScopeWithin,s.MeasureQueue,s.Estimate};
            foreach(var c in controls){
                if(c.Visibility==Visibility.Collapsed)continue;
                var pos=c.TranslatePoint(new Point(),s.Surface);
                if(c.ActualWidth<24 || c.ActualHeight<10 || pos.X<0 || pos.Y<0 ||
                    pos.X+c.ActualWidth>w+1 || pos.Y+c.ActualHeight>h+1)
                    throw new Exception($"off screen {name} {c.Name} {pos} {c.ActualWidth} {c.ActualHeight}");
            }
            Check(!s.IsVisible && s.Queue.ActualHeight>=42 && s.ScopePassed.ActualWidth>=50,name+" fully arranged");
        }
        var user=Build("filters",9);
        var rows=user.photos.ToArray();
        var std=user.recipe;
        Mark(rows[0],std,3000000);
        Mark(rows[1],std,3000001);
        Mark(rows[2],rows[2].individual=std with{mode=2},2500000);
        Mark(rows[3],std,0);
        Mark(rows[4],rows[4].individual=std with{ratio=28},2800000);
        Mark(rows[5],std with{target=4000000},2900000);
        rows[6].result="already-done";
        rows[7].hash="";
        Check(user.ExportItems().Length==7 && user.TrialItems().Length==7,"default skips delivered and invalid");
        user.SelectExports(user.ScopeOne,null);user.Queue.SelectedIndex=4;
        Check(user.ExportItems().SequenceEqual(new[]{rows[4]}) && user.TrialItems().SequenceEqual(new[]{rows[4]}) &&
            (string)user.Start.Content=="生成 1 张副本","current follows live selection");
        user.Queue.SelectedIndex=6;
        Check(!user.Start.IsEnabled&&!user.MeasureQueue.IsEnabled&&user.ExportItems().Length==0,"already-done cannot fall back to all");
        user.Queue.SelectedIndex=0;user.SelectExports(user.ScopePassed,null);
        Check(user.ExportItems().SequenceEqual(new[]{rows[0],rows[1],rows[2],rows[4]}) && user.TrialItems().Length==7,
            "success includes size overshoot and fixed quality but excludes stale and failed");
        user.SelectExports(user.ScopeWithin,null);
        Check(user.ExportItems().SequenceEqual(new[]{rows[0],rows[4]})&&user.Estimate.Text.Contains("严格封顶") &&
            (string)user.Start.Content=="生成 2 张副本","absolute and ratio inclusive ceilings");
        Check(rows[1].ExactBytes=="超出目标 1 字节" && rows[1].Badge=="超出 1 B" &&
            rows[0].Excess==0 && rows[2].Excess==0,"one extra byte cannot hide behind decimal rounding");
        Snapshot(user,"scope-compact",902,607);Snapshot(user,"scope-large",1100,710);
        user.recipe=std with{adaptive=5};rows[4].individual=rows[4].individual with{motion=12};
        Check(user.ExportItems().Length==0,"any change makes trials ineligible");
        user.ExportBatch((p,dir,r)=>throw new Exception("must not run"),OpenReport).GetAwaiter().GetResult();
        Check(!Directory.EnumerateFileSystemEntries(user.folder).Any(),"empty filter never creates a batch");
        user.recipe=std;rows[4].individual=rows[4].tested;
        var attempted=new List<(Photo,Recipe)>();
        user.ExportBatch((p,dir,plan)=>{
            attempted.Add((p,plan));
            user.SelectExports(user.ScopeAll,null);
            user.Queue.SelectedIndex=8;
            user.Clear(null,null);
            return Publish(p,dir,plan,"copy-"+attempted.Count+".jpg");
        },OpenReport).GetAwaiter().GetResult();
        Check(attempted.Select(x=>x.Item1).SequenceEqual(new[]{rows[0],rows[4]}) &&
            attempted.All(x=>x.Item2.mode==1) && attempted[1].Item2.ratio==28 && user.recipe==std &&
            rows[4].individual.mode==0&&user.exportTarget==ExportTarget.Within&&user.photos.Count==9,
            "strict only on export, no mutation or widening while busy");
        Check(user.ExportItems().Length==0 && !user.Start.IsEnabled && rows[1].measured==3000001 &&
            rows[2].tested!=null&&rows[8].Pending,"excluded items and trials untouched");
        var saved=File.ReadAllLines(Path.Combine(user.latest,"report.jsonl"));
        Check(saved.Length==2&&saved.Select(line=>JsonSerializer.Deserialize<JsonElement>(line)).All(
            j=>j.GetProperty("settings").GetProperty("mode").GetInt32()==1),"receipt records effective ceiling");
        foreach(var problem in new[]{"engine","reply","invalid-dir","partial-JSON","geometry","nested","amount","original",
            "original-size","receipt","over","same-name","fault-and-log","two-files"}){
            var window=Build("case-"+problem);
            var first=window.photos[0];var doubt=window.photos[1];var last=window.photos[2];
            int sent=0;
            foreach(var p in window.photos)Mark(p,std,2500000);
            window.SelectExports(window.ScopeWithin,null);
            window.ExportBatch((p,dir,plan)=>{
                sent++;
                if(sent==1)return Publish(p,dir,plan,"ok.jpg");
                if(problem=="reply")throw new DeliveryUnknown(new IOException("断开"));
                if(problem=="invalid-dir"){
                    string absent=Path.Combine(dir,"missing");
                    if(!window.HoldAfterError(p,absent,new HashSet<string>(),new IOException("读取目录"),false))
                        throw new Exception("inaccessible results");
                    throw new DeliveryUnknown(new IOException("模拟目录不可读"));
                }
                if(problem=="two-files")File.WriteAllBytes(Path.Combine(dir,"other.jpeg"),jpeg);
                return Publish(p,dir,plan,"maybe.JPG",problem is "two-files" or "fault-and-log"?"engine":problem);
            },dir=>problem=="fault-and-log"?new FailSecond46():OpenReport(dir)).GetAwaiter().GetResult();
            string msg=window.Status.Text;
            bool named=problem is not ("two-files" or "reply" or "invalid-dir");
            Check(sent==2 && !window.busy && first.result!="" && !first.Pending && doubt.NeedsReview &&
               !doubt.Pending&&last.Pending&&doubt.reviewDirectory==window.latest&&
               doubt.reviewName==(named?"maybe.JPG":"") && msg.Contains("待核对")&&msg.Contains("成功 1")&&
               msg.Contains("未处理 1")&&(!msg.Contains("报表不完整")== (problem!="fault-and-log")),
               problem+" holds and stops");
            if(problem!="fault-and-log"){
                var lines=File.ReadAllLines(Path.Combine(window.latest,"report.jsonl"));
                Check(lines.Length==2 && JsonSerializer.Deserialize<JsonElement>(lines[1]).GetProperty("review_required").GetBoolean(),
                    problem+" report captures uncertainty");
            }
            if(problem!="engine")continue;
            window.Queue.SelectedItem=doubt;
            Snapshot(window,"receipt-hold",902,607);
            window.SelectExports(window.ScopeAll,null);
            Check(window.ExportItems().SequenceEqual(new[]{last}) && window.TrialItems().SequenceEqual(new[]{last}) &&
                window.Current==doubt && window.Again.Visibility==Visibility.Visible && (string)window.Again.Content=="核对结果",
                "unconfirmed remains excluded from all scopes");
            var old=Path.Combine(window.latest,"maybe.JPG");
            window.Clear(null,null);
            var back=Item(window,1);window.Queue.SelectedItem=back;
            Check(!back.Pending && back.NeedsReview && !window.Start.IsEnabled && window.Destination.Text==Path.GetDirectoryName(old),
                "re-add by digest retains receipt");
            window.ResolveHeld(back,body=>false);
            Check(back.NeedsReview&&window.unconfirmed.Count==1,"declining keeps hold");
            bool inspected=false;
            window.ResolveHeld(back,body=>inspected=body.Contains("maybe.JPG")&&body.Contains(back.FileName)&&body.Contains(window.latest));
            Check(inspected&&back.Pending&&window.unconfirmed.Count==0&&back.error==""&&back.tested==null&&
                window.Start.IsEnabled && File.ReadAllBytes(old).SequenceEqual(jpeg) && sent==2,
                "explicit requeue does not write or delete a copy");
        }
        var good=Build("known");
        int calls=0;
        good.ExportBatch((p,dir,plan)=>{
            calls++;
            if(calls==2)throw new IOException("编码没有完成");
            return Publish(p,dir,plan,"known-"+calls+".jpg");
        },OpenReport).GetAwaiter().GetResult();
        Check(calls==3 && good.photos[1].Pending && !good.photos[1].NeedsReview && good.photos[2].result!="" &&
            good.Status.Text.Contains("失败 1"),"ordinary failure without extra output can retry");
        Check(rows.All(p=>File.ReadAllBytes(p.path).SequenceEqual(jpeg.Concat(BitConverter.GetBytes(Array.IndexOf(rows,p))))),
            "all synthetic inputs unchanged");
        Console.WriteLine("PASS "+tests);
    }
    sealed class FailSecond46:StringWriter {
        int number;
        public override void WriteLine(string s){
            if(++number==2)throw new IOException("模拟报表错误");
            base.WriteLine(s);
        }
    }
}
#endif
