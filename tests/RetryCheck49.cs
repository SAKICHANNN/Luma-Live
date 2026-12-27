#if DEBUG
using System.IO;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Luma;
public static class RetryCheck49 {
    [STAThread] public static int Main(){
        var loop=Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(loop));
        var pending=Shell.VerifyRetry49();
        var frame=new DispatcherFrame();
        pending.GetAwaiter().OnCompleted(()=>frame.Continue=false);
        Dispatcher.PushFrame(frame);
        try{pending.GetAwaiter().GetResult();return 0;}
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
public partial class Shell {
    internal static async Task VerifyRetry49(){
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
        Snap("queue-min",900,608);Snap("queue-normal",1100,710);
        var original=s.photos.Select(RetrySource.Capture).ToArray();
        bool Pristine()=>original.SequenceEqual(s.photos.Select(RetrySource.Capture))&&s.recipe==std&&s.unconfirmed.Count==1;
        static IEnumerable<T> Children<T>(DependencyObject parent) where T:DependencyObject{
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){
                var c=VisualTreeHelper.GetChild(parent,i);
                if(c is T child)yield return child;
                foreach(var item in Children<T>(c))yield return item;
            }
        }
        void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Review(bool extended=false){
            s.OpenRetry(null,null);
            Click((Button)s.RetryModes.Children[4]);
            s.RetryHighlight.IsChecked=true;
            if(extended)s.RetryValue.Text="100 / 95% / 94.999％ 94.998 85 75";
            await s.MeasureRetry((p,r)=>{
                if(p==invalid)throw new IOException("合成引擎拒绝");
                return Reply(p,r,p==exact?0:p==ratio&&r.first==85000?-5000:1);
            });
            if(!s.CanReviewRetry||!Pristine())throw new Exception("unexpected state");
        }
        void TraceSnap(string name){
            s.Surface.Measure(new Size(900,608));s.Surface.Arrange(new Rect(0,0,900,608));s.Surface.UpdateLayout();
            s.Capture(name+".png");
            bool Fits(FrameworkElement x){
                var p=x.TranslatePoint(new Point(),s.Surface);
                return p.X>=0 && p.Y>=0 && x.ActualWidth>0 && x.ActualHeight>0 &&
                    p.X+x.ActualWidth<=900 && p.Y+x.ActualHeight<=608;
            }
            Check(!s.IsVisible&&s.TraceOpen&&s.RetryOverview.Visibility==Visibility.Collapsed&&
                Fits(s.RetryTraceHint)&&Fits(s.RetryTraceBack)&&Fits(s.RetryTraceTitle)&&Fits(s.RetryTraceRows)&&
                Children<ScrollViewer>(s.RetryTraceRows).First().ScrollableHeight==0,name+" trace fits, no scrolling");
        }
        s.OpenRetry(null,null);
        Click((Button)s.RetryModes.Children[4]);
        s.RetryValue.Text="100 .001";
        Check(!s.RetryAction.IsEnabled && s.proposals.All(x=>x.HasRecord&&!x.CanPick),"all skipped still has explanations");
        s.ShowRetryTrace(s.proposals[0]);TraceSnap("trace-skipped");s.CloseRetryTrace(null,null);
        s.CancelRetry(null,null);
        await Review();
        var rows=s.proposals;
        Check(s.ChosenRetries().SequenceEqual(rows[..2]) && rows.Skip(2).All(x=>!x.CanPick) &&
              s.RetryChanges.Text.Contains($"{5475001:N0} B")&&s.RetryChanges.Text.Contains($"{5395000:N0} B")&&
              s.RetryChanges.Text.Contains($"{80001:N0} B") && !s.RetryAll.IsEnabled && s.RetryNone.IsEnabled,
              "default all eligible, exact prior, revised, delta bytes");
        Snap("all-min",900,608);Snap("all-normal",1100,710);
        var hit=rows[1];
        Check(hit.History.Select(t=>t.Attempt).SequenceEqual(new[]{1,2,0})&&
            hit.History[0].Bytes==$"{2400001:N0} B"&&hit.History[0].Outcome=="超出 1 B"&&
            hit.History[1].Outcome==$"余量 {5000:N0} B"&&hit.History[1].Size=="3400 × 2550"&&
            hit.History[2].Bytes=="—"&&hit.History[2].Outcome.Contains("已达标"),"trace, early stop, never invent skipped bytes");
        Check(rows[0].History[0].Outcome=="余量 0 B"&&rows[2].History.All(x=>x.Outcome=="超出 1 B")&&
            rows[3].History[0].Outcome=="试算失败"&&rows[3].History[1].Outcome.Contains("前档失败")&&
            rows[4].History.All(x=>x.Outcome.Contains("锁定"))&&rows[5].Attempts==0,"exact, overs, failure, locked, too small");
        var pick=Children<CheckBox>(s.RetryRows).First(x=>x.DataContext==rows[0]);
        var record=Children<Button>(s.RetryRows).First(x=>x.DataContext==hit);
        Check(AutomationProperties.GetName(pick).Contains(exact.FileName)&&
            AutomationProperties.GetName(record).Contains(ratio.FileName)&&pick.IsChecked==true,"accessible labels and initial checkmark");
        var peer=new CheckBoxAutomationPeer(pick);
        ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)).Toggle();
        Check(!rows[0].Chosen&&s.ChosenRetries().Single()==hit && s.RetryChanges.Text.Contains($"{80000:N0} B")&&
              s.RetryCount.Text.Contains("1 / 2")&&s.RetryAction.Content.Equals("采用 1 张"),"automation toggle updates actual selection and exact totals");
        Snap("subset-min",900,608);
        Click(record);
        Check(s.TraceOpen && s.RetryTraceTitle.Text==ratio.FileName && s.RetryTraceRows.Items.Count==3,"record button opens correct history");
        TraceSnap("trace-second");
        s.SelectRetries(s.RetryAll,null);await s.AdoptRetry();
        Check(Pristine()&&s.ChosenRetries().Single()==hit&&s.TraceOpen,"no hidden actions in trace");
        Click(s.RetryTraceBack);
        Check(!s.TraceOpen&&s.RetryRows.SelectedItem==hit&&s.ChosenRetries().Single()==hit,"back keeps row and choices");
        Click(s.RetryNone);
        Snap("none-min",900,608);
        Check(s.ChosenRetries().Length==0&&!s.RetryAction.IsEnabled&&!s.RetryNone.IsEnabled&&s.RetryAll.IsEnabled&&
              s.RetryCount.Text.Contains("0 / 2"),"clear all disables action");
        await s.AdoptRetry();s.RunRetry(null,null);
        Check(s.CanReviewRetry&&Pristine(),"empty adoption guarded even on direct invocation");
        Click(s.RetryAll);s.Surface.UpdateLayout();
        Check(s.ChosenRetries().SequenceEqual(rows[..2])&&
              Children<CheckBox>(s.RetryRows).Where(x=>x.Visibility==Visibility.Visible).All(x=>x.IsChecked==true),
              "all restores only eligible checkboxes");
        s.RetryShortcut(rows[3],Key.Space,false);
        s.RetryShortcut(rows[0],Key.Space,false);
        s.RetryShortcut(rows[0],Key.Space,true);
        Check(!rows[3].Chosen&&s.ChosenRetries().Single()==hit,"space ignores miss and repeated key");
        s.RetryShortcut(rows[3],Key.Enter,false);
        TraceSnap("trace-failure");
        s.CloseRetryTrace(null,null);
        s.CancelRetry(null,null);
        Check(Pristine()&&!s.Retrying&&s.RetryTraceRows.ItemsSource==null,"cancel subset leaves all original receipts and plans");
        await Review(true);
        hit=s.proposals[1];
        Check(hit.History.Select(t=>t.Attempt).SequenceEqual(new[]{0,1,2,0,3,0})&&
              hit.History[0].Outcome.Contains("无法再缩小")&&hit.History[3].Outcome.Contains("重复")&&
              hit.History[3].Size==hit.History[2].Size&&hit.History[5].Outcome.Contains("已达标"),
              "skip current and duplicate pixels without inflating attempt count");
        s.ShowRetryTrace(hit);TraceSnap("trace-six");s.CloseRetryTrace(null,null);
        s.RetryValue.Text="90 80";
        Check(Pristine()&&!s.ReviewingRetry&&s.ChosenRetries().Length==0&&s.proposals.All(x=>x.Result==null),
              "editing clears full review selection and measurements");
        s.CancelRetry(null,null);
        await Review();
        s.SetRetryChoice(s.proposals[0],false);
        s.unconfirmed.Add(ratio.hash,new(root,"","核对中"));
        await s.AdoptRetry();
        s.unconfirmed.Remove(ratio.hash);
        Check(Pristine()&&!s.Retrying,"new pending receipt prevents adoption");
        await Review();
        s.SetRetryChoice(s.proposals[0],false);
        using(var f=File.OpenWrite(ratio.path)){f.Position=preview.Length;f.WriteByte(99);}
        await s.AdoptRetry();
        Check(Pristine()&&!s.Retrying,"changed chosen source rejected");
        using(var f=File.OpenWrite(ratio.path)){f.Position=preview.Length;f.WriteByte(3);}
        await Review();
        s.SetRetryChoice(s.proposals[0],false);
        var inFlight=s.AdoptRetry();
        Click(s.RetryAll);await s.AdoptRetry();
        Check(s.retryWorking&&!s.RetryRows.IsEnabled&&!s.RetrySelection.IsEnabled&&s.ChosenRetries().Length==1,"no reentry or selection mutation during hash checks");
        s.CancelRetry(null,null);await inFlight;
        Check(Pristine()&&!s.Retrying,"cancel hash verification before commit");
        await Review();
        s.SetRetryChoice(s.proposals[0],false);
        await s.AdoptRetry();
        Check(ratio.individual==special with{rule=3,first=85000,adaptive=7}&&ratio.tested==ratio.individual&&
            ratio.measured==2395000 && s.ExportItems().SequenceEqual(new[]{ok,ratio})&&s.ExportPlan(ratio)==ratio.individual with{mode=1},
            "adopt only selected SCALE plan and keep strict export");
        Check(s.IsOverTarget(exact)&&original.Where(x=>x.Item!=ratio).All(x=>x==RetrySource.Capture(x.Item))&&
            s.unconfirmed.ContainsKey(held.hash)&&s.photos.All(OriginalMatches)&&s.recipe==std&&
            Directory.GetFiles(root).Length==s.photos.Count&&!File.Exists(SettingsPath),
            "unselected successful photo retains original trial, receipts and originals unchanged");
        Snap("adopted-min",900,608);
        s.OpenRetry(null,null);
        Check(s.proposals[0].Item==exact&&s.proposals.All(x=>x.Item!=ratio),"unselected remains available next time");
        await s.MeasureRetry((p,r)=>Reply(p,r,1));
        Check(s.ReviewingRetry&&!s.RetryAction.IsEnabled&&!s.RetryAll.IsEnabled&&!s.RetryNone.IsEnabled,
              "no matches still has records with selection disabled");
        s.ShowRetryTrace(s.proposals[0]);TraceSnap("trace-single");s.CloseRetryTrace(null,null);
        s.CancelRetry(null,null);
        Console.WriteLine($"PASS {n}");
    }
}
#endif
