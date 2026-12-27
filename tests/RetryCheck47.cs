#if DEBUG
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Luma;
public static class RetryCheck47 {
    [STAThread] public static int Main(){
        var loop=Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(loop));
        var pending=Shell.VerifyRetry47();
        var frame=new DispatcherFrame();
        pending.GetAwaiter().OnCompleted(()=>frame.Continue=false);
        Dispatcher.PushFrame(frame);
        try{pending.GetAwaiter().GetResult();return 0;}
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
public partial class Shell {
    internal static async Task VerifyRetry47(){
        if(Directory.EnumerateFileSystemEntries(".").Any() ||
           SettingsPath!=Path.GetFullPath(".build/ui-check/presets-045.json"))
            throw new Exception("Empty working directory and DEBUG required");
        int n=0;
        void Check(bool b,string label){
            if(!b)throw new Exception("FAILED "+label);
            Console.WriteLine($"{++n} {label}");
        }
        var s=new Shell();
        string root=Path.GetFullPath("fiction");
        Directory.CreateDirectory(root);
        s.folder=root;s.recipe=new Recipe();s.destinationHint="离线测试  ·  未另存照片";
        // Generated JPEG for WPF preview. The trial geometry and components
        // below are synthetic test inputs, not properties of a camera file.
        byte[] preview;
        using(var f=new MemoryStream()){
            var b=new DrawingVisual();
            using(var g=b.RenderOpen()){
                g.DrawRectangle(new LinearGradientBrush(Color.FromRgb(96,165,246),Color.FromRgb(249,206,190),90),null,new Rect(0,0,640,480));
                g.DrawEllipse(Brushes.FloralWhite,null,new Point(425,205),56,56);
                g.DrawEllipse(new SolidColorBrush(Color.FromRgb(79,110,170)),null,new Point(50,485),540,210);
                g.DrawEllipse(new SolidColorBrush(Color.FromRgb(51,85,143)),null,new Point(590,520),530,215);
                g.DrawEllipse(new SolidColorBrush(Color.FromRgb(29,60,113)),null,new Point(180,550),500,190);
            }
            var image=new RenderTargetBitmap(640,480,96,96,PixelFormats.Pbgra32);image.Render(b);
            var encoder=new JpegBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));encoder.Save(f);
            preview=f.ToArray();
        }
        Photo AddFake(int id,Recipe custom=null,int excess=75000){
            string path=Path.Combine(root,$"实况-{id:D3}.jpg");
            using(var file=File.Open(path,FileMode.CreateNew)){
                file.Write(preview);file.WriteByte((byte)id);file.SetLength(4000000);
            }
            using var input=File.OpenRead(path);
            var p=new Photo(path){size=4000000,width=4000,height=3000,videos=2,
                hash=Convert.ToHexString(SHA256.HashData(input)),sizes=[preview.Length,1000,2000,2000],
                individual=custom,tested=custom??s.recipe,profile=true,measurement="原试算"};
            p.measured=p.tested.Limit(p.size)+excess;p.oversize=excess>0;
            s.photos.Add(p);s.Queue.Items.Add(p);return p;
        }
        void Snap(string name,int w,int h){
            s.Surface.Measure(new Size(w,h));s.Surface.Arrange(new Rect(0,0,w,h));s.Surface.UpdateLayout();
            s.Capture(name+".png");
            Rect Bounds(FrameworkElement element)=>new Rect(element.TranslatePoint(new Point(),s.Surface),element.RenderSize);
            foreach(var element in new FrameworkElement[]{s.Start,s.MeasureQueue,s.RetryEntry,s.Queue,s.Choose,s.Open,
                s.RetryAction,s.RetryCancel,s.RetryRows,s.RetryHelp,s.RetryNotice,s.RetryValue,s.RetryHighlight}){
                if(!s.Retrying && s.RetryLayer.IsAncestorOf(element))continue;
                if(element.Visibility==Visibility.Collapsed)continue;
                var box=Bounds(element);
                if(box.Width<12 || box.Height<10 || box.X<0 || box.Y<0 || box.Right>w+1 || box.Bottom>h+1)
                    throw new Exception($"{name} bounds {element.Name} {box}");
            }
            Check(s.Queue.ActualHeight>=42 && !s.IsVisible && !Bounds(s.Start).IntersectsWith(Bounds(s.MeasureQueue)) &&
                !Bounds(s.RetryEntry).IntersectsWith(Bounds(s.Choose)) &&
                (!s.Retrying || !Bounds(s.RetryAction).IntersectsWith(Bounds(s.RetryCancel))),
                name+" arranged, queue height "+s.Queue.ActualHeight);
        }
        Task<JsonElement> Reply(Photo p,Recipe r,int offset=0,string fault=""){
            var wire=JsonSerializer.Deserialize<Recipe>(r.EngineJson(p.width,p.height));
            int edge=r.EdgeFor(p.width,p.height);
            if(wire.rule!=0 || wire.edge!=edge)throw new Exception("unresolved");
            int[] size=p.Geometry(edge).Split(" × ").Select(int.Parse).ToArray();
            return Task.FromResult(JsonSerializer.SerializeToElement(new{
                file=fault=="write"?"x.jpg":"",source_sha256=fault=="hash"?"bad":p.hash,output_sha256=new string('a',64),
                output=r.Limit(p.size)+offset,original=p.size,edge,width=fault=="geometry"?55:size[0],height=size[1],
                target=r.Limit(p.size),mode=r.mode,ratio=fault=="ratio"?11:r.ratio,locked=r.locked,quality=74,gain_quality=78,
                primary=1100000,gain=210000,main=530000,sub=150000,main_frames=30,sub_frames=20,adaptive_photo=1,adaptive_gain=0
            }));
        }
        var std=s.recipe;
        var ok=AddFake(1,null,0);
        var exact=AddFake(2,null,1);
        var special=std with{ratio=60,locked=12,adaptive=5,photo_q=81,video_q=32,main=33,motion=28,hdr=24};
        var ratio=AddFake(3,special);
        var large=AddFake(4);
        var invalid=AddFake(5);
        var locked=AddFake(6,std with{locked=1});
        var small=AddFake(7,std with{edge=1887,adaptive=3});
        var held=AddFake(8);held.reviewDirectory=root;s.unconfirmed.Add(held.hash,new(root,"","核对中"));
        var stale=AddFake(9);stale.tested=std with{target=2500000};
        var finished=AddFake(10);finished.result="已完成";
        var fixedQuality=AddFake(11,std with{mode=2});
        var failed=AddFake(12);failed.measured=0;
        var strict=AddFake(13,std with{mode=1});
        s.Queue.SelectedIndex=1;s.RefreshPhoto();s.SelectExports(s.ScopeWithin,null);
        s.Picture.BeginAnimation(UIElement.OpacityProperty,null);
        Check(s.RetryEntry.Visibility==Visibility.Visible && s.ExportItems().SequenceEqual(new[]{ok}) &&
              s.photos.Where(s.IsOverTarget).SequenceEqual(new[]{exact,ratio,large,invalid,locked,small}),"current approximate only");
        Snap("queue-min",902,607);Snap("queue-normal",1100,710);
        var original=s.photos.Select(RetrySource.Capture).ToArray();
        bool Pristine()=>original.SequenceEqual(s.photos.Select(RetrySource.Capture))&&s.recipe==std&&s.unconfirmed.Count==1;
        s.OpenRetry(null,null);
        Check(s.proposals.Length==6 && s.proposals.Count(x=>x.Plan!=null)==4 && s.retryKind==2 &&
            s.RetryValue.Text=="1536" && !s.RetryHighlight.IsChecked.Value && !s.MainArea.IsEnabled,
            "short edge default excludes locked and already smaller");
        Snap("retry-min",902,607);
        s.Clear(null,null);s.RemoveSelected(null,null);s.SelectExports(s.ScopeAll,null);
        await s.Add(Array.Empty<string>());s.Edit(null,null);await s.BeginTrials();
        Check(Pristine()&&!s.Comparing&&s.Curtain.Visibility==Visibility.Collapsed&&s.exportTarget==ExportTarget.Within,
            "modal blocks queue changes and other editors");
        void Pick(int i)=>s.PickRetry((Button)s.RetryModes.Children[i],null);
        Pick(1);Check(s.RetryValue.Text=="2560"&&s.proposals[0].Geometry=="2560 × 1920","long edge");
        s.RetryValue.Text="1887";Check(s.proposals[4].Plan==null && s.proposals[5].Plan==null &&
            s.proposals[0].Geometry=="1886 × 1414","even rounding excludes equal size");
        s.RetryValue.Text="1664";
        Check(s.proposals[5].Plan==small.tested with{edge=1664,adaptive=1},"explicit off replaces highlight only");
        s.RetryValue.Text="8193";Check(!s.RetryAction.IsEnabled,"long bound");
        Pick(2);Check(s.RetryValue.Text=="75"&&s.proposals[0].Geometry=="3000 × 2250","ratio of original");
        s.RetryValue.Text="75.125";Check(s.proposals[0].Plan.first==75125,"thousandths");
        s.RetryValue.Text="100";Check(!s.RetryAction.IsEnabled,"cannot enlarge or reuse full size");
        Pick(3);Check(s.RetryValue.Text=="4"&&s.proposals[0].Plan.first==4000,"four megapixels");
        s.RetryValue.Text="1.0001";Check(!s.RetryAction.IsEnabled,"precision bound");
        Pick(0);s.RetryValue.Text="0";Check(!s.RetryAction.IsEnabled,"zero denied");
        s.CancelRetry(null,null);
        Check(!s.busy && Pristine(),"dismiss without changes");
        s.OpenRetry(null,null);
        await s.MeasureRetry((p,r)=>{s.CancelRetry(null,null);return Reply(p,r);});
        Check(!s.busy && Pristine(),"cancel trial");
        ratio.profile=false;s.OpenRetry(null,null);s.RetryHighlight.IsChecked=true;
        Check(s.proposals[1].Plan==null && s.proposals[1].State.Contains("高光"),"profile mismatch");
        s.CancelRetry(null,null);ratio.profile=true;
        s.OpenRetry(null,null);
        await s.MeasureRetry((p,r)=>Reply(p,r,1));
        Check(!s.RetryAction.IsEnabled&&Pristine(),"all missed by one byte");
        s.CancelRetry(null,null);
        foreach(var fault in new[]{"write","ratio","geometry","hash"}){
            s.OpenRetry(null,null);
            await s.MeasureRetry((p,r)=>Reply(p,r,0,fault));
            Check(!s.RetryAction.IsEnabled&&Pristine(),fault+" bad receipt cannot apply");
            s.CancelRetry(null,null);
        }
        s.OpenRetry(null,null);
        await s.MeasureRetry((p,r)=>Reply(p,r));
        s.RetryHighlight.IsChecked=true;
        Check(s.proposals.All(r=>r.Result==null)&&Pristine(),"changing switch clears proposals");
        await s.MeasureRetry((p,r)=>Reply(p,r));
        s.CancelRetry(null,null);
        Check(Pristine(),"discard reviewed trial");
        s.OpenRetry(null,null);
        await s.MeasureRetry((p,r)=>Reply(p,r));
        var cancelled=s.AdoptRetry();
        s.CancelRetry(null,null);await cancelled;
        Check(!s.Retrying&&Pristine(),"cancel source verification before commit");
        s.OpenRetry(null,null);
        await s.MeasureRetry((p,r)=>Reply(p,r));
        s.recipe=std with{target=4000000};
        await s.AdoptRetry();s.recipe=std;
        Check(!s.Retrying&&Pristine(),"stale queue denied");
        s.OpenRetry(null,null);
        await s.MeasureRetry((p,r)=>Reply(p,r));
        using(var f=File.OpenWrite(invalid.path)){f.Position=preview.Length;f.WriteByte(99);}
        await s.AdoptRetry();
        Check(!s.Retrying&&Pristine(),"last source hash changed, earlier rows not adopted");
        using(var f=File.OpenWrite(invalid.path)){f.Position=preview.Length;f.WriteByte(5);}
        s.OpenRetry(null,null);s.RetryHighlight.IsChecked=true;
        var called=new List<Photo>();
        await s.MeasureRetry((p,r)=>{
            called.Add(p);
            if(p==invalid)throw new IOException("虚拟错误");
            return Reply(p,r,p==large?1:p==ratio?-15000:0);
        });
        Check(called.SequenceEqual(new[]{exact,ratio,large,invalid}) && Pristine() &&
            (string)s.RetryAction.Content=="采用 2 张","no changes before adoption");
        Snap("review-normal",1100,710);Snap("review-min",902,607);
        await s.AdoptRetry();
        Check(!s.busy && !s.Retrying && s.recipe==std && exact.measured==3000000 && exact.Excess==0 &&
            ratio.measured==2385000 && ratio.individual==special with{rule=2,first=1536,adaptive=7} &&
            ratio.tested==ratio.individual && !ratio.oversize,"adopt inclusive byte ceiling and preserve overrides");
        Check(s.ExportItems().SequenceEqual(new[]{ok,exact,ratio}) && s.ExportPlan(ratio).mode==1 &&
            s.ExportPlan(ratio).ratio==60 && ratio.individual.mode==0,"existing strict export still applies");
        Check(original.Where(x=>x.Item!=exact&&x.Item!=ratio).All(x=>x==RetrySource.Capture(x.Item)) &&
            held.NeedsReview&&s.unconfirmed.ContainsKey(held.hash),"preserve every other row and held receipt");
        Check(s.photos.All(OriginalMatches)&&Directory.GetFiles(root).Length==s.photos.Count && !File.Exists(SettingsPath),
            "no photo copy or preference writes");
        s.Queue.SelectedIndex=2;Snap("adopted-min",902,607);
        Check(s.Hint.Text.Contains("高光优化")&&s.Hint.Text.Contains("锁定 主视频")&&s.Hint.Text.Contains("余量精修"),"retains recipe detail");
        // Restore only the two synthetic rows modified in the legacy case.
        foreach(var row in original.Where(x=>x.Item==exact||x.Item==ratio)){
            row.Item.individual=row.Override;row.Item.tested=row.Tested;row.Item.proof=row.Proof;
            row.Item.measured=row.Measured;row.Item.measurement=row.Note;row.Item.oversize=true;
        }
        s.ShowChoices();s.Queue.Items.Refresh();s.RefreshPhoto();
        Check(Pristine(),"independent stepped fixture");
        Check(ParseRetrySteps("\t100.000% / 095　85,125％\r\n.50\f,001% \v").SequenceEqual(
            new[]{100000,95000,85125,500,1}),"ASCII and ideographic whitespace, decimal comma, percent and slash");
        Check(ParseRetrySteps("95/85 80   75 / 55  000.001").SequenceEqual(
            new[]{95000,85000,80000,75000,55000,1}),"six steps and thousandths");
        Check(ParseRetrySteps("100/.001").SequenceEqual(new[]{100000,1}),"inclusive numeric bounds");
        foreach(string bad in new[]{"","95","100 95 90 85 80 75 70","95 / / 85"," / 95 85","95 85 /",
            "95//85","95% %85","95 % 85","95.0001 85","95 085 85.000","95 95.001","100.001 50","95 0",
            "95 85.","95\u00a085","95\u200385","95\u202885","95%％ 85","95 85e0","95；85","95,85,75",
            "95％ /　/ 75","95 ８５","95 +85","95 -10","95 0000.1","95/　"}){
            if(ParseRetrySteps(bad).Length!=0)throw new Exception("invalid list admitted: "+bad);
        }
        Check(true,"malformed, empty, excess, out-of-order and non-ASCII separators denied");
        void Steps(){s.OpenRetry(null,null);Pick(4);}
        Steps();
        Check(s.RetryValue.Text=="95 85 75" && s.proposals[0].Steps.Select(x=>x.first)
            .SequenceEqual(new[]{95000,85000,75000}) && s.RetryAction.IsEnabled,"default steps in descending order");
        s.RetryValue.Text="95 / / 85";Check(!s.RetryAction.IsEnabled,"invalid input disables trial");
        s.RetryValue.Text="100 .001";Check(!s.RetryAction.IsEnabled,"no valid reduction disables trial");
        s.RetryValue.Text="47.15 47.149 47.148 45";
        Check(s.proposals[5].Steps.Select(x=>x.first).SequenceEqual(new[]{47149,45000}) &&
            s.proposals[5].Steps.Select(x=>x.EdgeFor(4000,3000)).SequenceEqual(new[]{1884,1800}),
            "skip equal effective old edge and duplicate rounded geometry");
        Pick(0);Check(s.RetryValue.Text=="1536","single-rule draft independent");
        Pick(4);Check(s.RetryValue.Text=="47.15 47.149 47.148 45","step draft survives tab change");
        s.CancelRetry(null,null);
        Steps();
        var stopSeen=new List<int>();
        await s.MeasureRetry((p,r)=>{
            stopSeen.Add(r.first);
            if(p==ratio&&r.first==85000)s.CancelRetry(null,null);
            return Reply(p,r,p==exact?0:1);
        });
        Check(Pristine()&&!s.Retrying&&stopSeen.SequenceEqual(new[]{95000,95000,85000}),
              "cancel mid-list discards previous matches and prevents further attempts");
        Steps();
        await s.MeasureRetry((p,r)=>Reply(p,r));
        s.RetryValue.Text="95/85/74";
        Check(Pristine()&&s.proposals.All(x=>x.Result==null),"changing list discards prior matches");
        s.CancelRetry(null,null);
        Steps();s.RetryHighlight.IsChecked=true;
        Snap("steps-default",902,607);
        var order=new List<(Photo,int)>();
        await s.MeasureRetry((p,r)=>{
            order.Add((p,r.first));
            if(p==invalid)throw new IOException("合成引擎拒绝");
            return Reply(p,r,p==exact?0:p==ratio&&r.first==85000?-5000:1);
        });
        Check(order.SequenceEqual(new[]{(exact,95000),(ratio,95000),(ratio,85000),(large,95000),(large,85000),
            (large,75000),(invalid,95000)}) && Pristine(),"first fit, fail closed, misses exhaust all unique steps");
        var hit=s.proposals[1];
        Check(hit.Attempts==2&&hit.Geometry.Contains("85%")&&hit.Geometry.Contains("3400 × 2550")&&
            hit.State.Contains($"{2395000:N0}")&&hit.Detail.Contains("尝试 2 次")&&
            s.proposals[2].Attempts==3&&s.proposals[2].Result==null,"hit percentage, pixels, bytes and attempts");
        Snap("steps-results",902,607);Snap("steps-results-normal",1100,710);
        s.CancelRetry(null,null);
        Check(Pristine(),"review cancellation preserves every original setting and byte count");
        Steps();s.RetryHighlight.IsChecked=true;
        s.RetryValue.Text="100 / 95% / 94.999％ 94.998 85 75";
        order.Clear();
        await s.MeasureRetry((p,r)=>{
            order.Add((p,r.first));
            if(p==invalid)return Reply(p,r,0,"geometry");
            return Reply(p,r,p==exact?0:p==ratio&&r.first==85000?-5000:1);
        });
        Check(order.SequenceEqual(new[]{(exact,95000),(ratio,95000),(ratio,94999),(ratio,85000),(large,95000),
            (large,94999),(large,85000),(large,75000),(invalid,95000)}) && Pristine(),
            "skip original and duplicate pixels, malformed engine receipt halts affected row");
        await s.AdoptRetry();
        Check(ratio.individual==special with{rule=3,first=85000,adaptive=7} && exact.individual==std with{rule=3,first=95000,adaptive=3}
            && ratio.individual==ratio.tested && ratio.measured==2395000 && ratio.measurement.Contains("尝试 3 次") &&
            Recipe.FromShare(ratio.individual.Share())==ratio.individual && s.recipe==std,
            "only concrete SCALE plans retained with ratio, locks, refine and HDR choice");
        Check(s.ExportItems().SequenceEqual(new[]{ok,exact,ratio}) && s.ExportPlan(ratio)==ratio.individual with{mode=1}
            && original.Where(x=>x.Item!=exact&&x.Item!=ratio).All(x=>x==RetrySource.Capture(x.Item)) &&
            s.unconfirmed.ContainsKey(held.hash)&&s.photos.All(OriginalMatches) &&
            Directory.GetFiles(root).Length==s.photos.Count && !File.Exists(SettingsPath),"strict export and untouched rows, receipts, media and preferences");
        Snap("steps-adopted",902,607);
        foreach(var p in s.photos.Where(s.IsOverTarget).ToArray())p.ForgetTrial();
        s.UpdateTotals();
        Check(s.RetryEntry.Visibility==Visibility.Collapsed,"entry disappears without qualifying results");
        Console.WriteLine($"PASS {n}");
    }
}
#endif
