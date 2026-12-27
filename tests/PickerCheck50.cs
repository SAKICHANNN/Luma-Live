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
public static class PickerCheck50 {
    [STAThread] public static int Main(){
        var loop=Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(loop));
        var pending=Shell.VerifyPicker50();
        var frame=new DispatcherFrame();
        pending.GetAwaiter().OnCompleted(()=>frame.Continue=false);
        Dispatcher.PushFrame(frame);
        try{pending.GetAwaiter().GetResult();return 0;}
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
public partial class Shell {
    internal static async Task VerifyPicker50(){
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
            string path=Path.Combine(root,id==2?"江边的暮色_多次曝光_很长的文件名_保留原片编号_002.jpg":$"实况-{id:D3}.jpg");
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
        static IEnumerable<T> Children<T>(DependencyObject parent) where T:DependencyObject{
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){
                var c=VisualTreeHelper.GetChild(parent,i);
                if(c is T child)yield return child;
                foreach(var item in Children<T>(c))yield return item;
            }
        }
        void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Snap(string id,int w=900,int h=608){
            s.Surface.Measure(new Size(w,h));s.Surface.Arrange(new Rect(0,0,w,h));s.Surface.UpdateLayout();
            s.Capture(id+".png");
            Rect Box(FrameworkElement c)=>new(c.TranslatePoint(new Point(),s.Surface),c.RenderSize);
            var controls=new List<FrameworkElement>{s.Start,s.MeasureQueue,s.PickEntry,s.RetryEntry,s.Choose,s.Open,s.Status,s.Estimate,s.Queue};
            if(s.Picking)controls.AddRange([s.PickAll,s.PickNone,s.PickInvert,s.PickCommit,s.PickCancel,s.PickTitle,
                s.PickRows,s.PickCount,s.PickVolume,s.PickHint]);
            foreach(var c in controls.Where(c=>c.Visibility==Visibility.Visible)){
                var b=Box(c);
                if(b.Width<20 || b.Height<10 || b.X<0 || b.Y<0 || b.Right>w+1 || b.Bottom>h+1)
                    throw new Exception($"off screen {id} {c.Name} {b}");
            }
            Check(!s.IsVisible && s.Queue.ActualHeight>=42 && s.Status.ActualWidth>=250 &&
                !Box(s.Start).IntersectsWith(Box(s.MeasureQueue)) && !Box(s.PickEntry).IntersectsWith(Box(s.RetryEntry)) &&
                (!s.Picking || s.PickRows.ActualHeight>=250 && !Box(s.PickCommit).IntersectsWith(Box(s.PickCancel)) &&
                !Box(s.PickCommit).IntersectsWith(Box(s.Start))),$"{id} layout and separate actions");
        }
        var std=s.recipe;
        var one=AddFake(1,null,0);
        var over=AddFake(2,null,1);
        var fixedQ=AddFake(3,std with{mode=2},-265000);
        var held=AddFake(4);held.reviewDirectory=root;s.unconfirmed.Add(held.hash,new(root,"","pending"));
        var ratio=AddFake(5,std with{ratio=60,adaptive=5},-17500);
        var strict=AddFake(6,std with{mode=1},-500);
        var failed=AddFake(7);failed.measured=0;
        var stale=AddFake(8);stale.tested=std with{target=2000000};
        var done=AddFake(9);done.result="saved";
        var extra=Enumerable.Range(10,12).Select(i=>AddFake(i,null,i%2==0?-23456:34567)).ToArray();
        s.Queue.SelectedIndex=0;s.RefreshPhoto();
        s.Picture.BeginAnimation(UIElement.OpacityProperty,null);
        var queue=s.photos.ToArray();
        var original=queue.Select(s.PickSnapshot).ToArray();
        bool Unchanged()=>original.SequenceEqual(s.photos.Select(s.PickSnapshot)) && s.recipe==std && s.Current==one;
        bool NoBatch()=>!Directory.EnumerateDirectories(root).Any();
        s.UpdateTotals();
        Click(s.PickEntry);
        Check(!s.Picking && s.PickEntry.Visibility==Visibility.Collapsed,"all scope has no picker");
        Click(s.ScopeOne);Click(s.PickEntry);
        Check(!s.Picking && s.PickEntry.Visibility==Visibility.Collapsed,"current scope has no picker");
        Click(s.ScopePassed);
        var all=s.ExportItems();
        Snap("01-queue");
        Check(s.PickEntry.Visibility==Visibility.Visible && s.Start.Content.Equals($"生成 {all.Length} 张副本") &&
              s.RetryEntry.Visibility==Visibility.Visible,"whole-scope export and retry remain visible");
        Click(s.PickEntry);
        var rows=s.pickRows;
        Snap("02-tested");Snap("02-tested-wide",1100,710);
        Check(s.Picking && s.busy && !s.MainArea.IsEnabled && rows.Select(r=>r.Item).SequenceEqual(all) &&
            rows.Length==17 && rows.All(r=>r.Picked) && rows[3].Index=="5" && !s.PickAll.IsEnabled &&
            s.PickVolume.Text.Contains($"{all.Sum(p=>(long)p.measured):N0} B") && s.PickWarning.Text.Contains("7 张超标"),
            "original order and numbering, eligible only, exact volume, checked by default");
        Check(rows[0].Difference=="余量 0 B" && rows[1].Difference=="超出 1 B" && rows[1].Tone==amber &&
              rows[2].Difference=="无体积目标" && rows[3].Difference==$"余量 {17500:N0} B" &&
              rows[4].Mode=="严格上限" && rows[3].Mode=="接近目标","one-byte warning, quality and per-file percentage");
        var box=Children<CheckBox>(s.PickRows).First(c=>c.DataContext==rows[1]);
        Check(AutomationProperties.GetName(box).Contains(over.FileName) && rows[1].Hint.Contains(over.path),"full long name in tooltip and accessible label");
        ((IToggleProvider)new CheckBoxAutomationPeer(box).GetPattern(PatternInterface.Toggle)).Toggle();
        Check(!rows[1].Picked && s.PickCount.Text.Contains("16 / 17") &&
            s.PickVolume.Text.Contains($"{all.Sum(p=>(long)p.measured)-over.measured:N0} B"),"automation checkbox changes count and volume");
        Check(s.PickShortcut(rows[0],Key.Space,ModifierKeys.None,false) && !rows[0].Picked &&
            s.PickShortcut(rows[0],Key.Space,ModifierKeys.None,true) && !rows[0].Picked &&
            !s.PickShortcut(rows[0],Key.Space,ModifierKeys.Control,false) && !rows[0].Picked &&
            s.PickShortcut(rows[0],Key.Space,ModifierKeys.None,false) && rows[0].Picked,"space toggles once, ignores repeats and modifiers");
        Click(s.PickInvert);
        Check(rows.Single(r=>r.Picked).Item==over && s.PickCommit.Content.Equals("只另存所选 1 张") &&
            s.PickWarning.Text.Contains("1 张超标"),"invert leaves only overshoot and warning");
        Snap("03-inverted");
        Click(s.PickNone);
        Check(!s.PickCommit.IsEnabled && !s.PickNone.IsEnabled && s.PickAll.IsEnabled && s.PickVolume.Text.EndsWith(" 0 B") &&
            s.PickWarning.Text=="" && rows.All(x=>!x.Picked),"empty state disables confirmation");
        Snap("04-none");
        Task<JsonElement> Never(Photo p,string path,Recipe r)=>throw new InvalidOperationException("must not encode");
        await s.ConfirmPicks(Never,OpenReport);
        await s.ExportBatch(Never,OpenReport);
        s.Clear(null,null);Click(s.ScopeAll);s.OpenRetry(null,null);s.TrialAll(null,null);
        Check(s.Picking && NoBatch() && Unchanged() && s.exportTarget==ExportTarget.Tested && !s.stop && !s.Retrying,
            "empty picks cannot fall through and background actions blocked");
        Click(s.PickAll);
        // Without a presentation source the ScrollViewer command queue may
        // not flush. Set the real panel offset and verify the actual bounds.
        var viewport=Children<VirtualizingStackPanel>(s.PickRows).Single();
        viewport.SetVerticalOffset(rows.Length-1);
        viewport.InvalidateMeasure();
        s.Surface.UpdateLayout();
        Console.WriteLine($"panel {viewport.VerticalOffset} / {viewport.ExtentHeight}, showing {viewport.ViewportHeight}");
        Snap("05-scrolled");
        var last=Children<CheckBox>(s.PickRows).Single(c=>c.DataContext==rows[^1]);
        double y=last.TranslatePoint(new Point(),s.PickRows).Y;
        Check(rows.All(x=>x.Picked) && last.IsChecked==true && viewport.VerticalOffset>0 &&
            y>=0 && y+last.ActualHeight<=s.PickRows.ActualHeight+1,
            $"last checkbox is inside viewport after scrolling, offset {viewport.VerticalOffset}, y {y}");
        Click(s.PickCancel);
        Check(Unchanged() && NoBatch() && !s.Picking && !s.busy && s.MainArea.IsEnabled && s.pickRows.Length==0 &&
            s.PickRows.ItemsSource==null && s.ExportItems().SequenceEqual(all),"cancel leaves trials, scope, status and whole export untouched");
        async Task Reject(string name,Action change,Action restore){
            Click(s.PickEntry);change();
            await s.ConfirmPicks(Never,OpenReport);
            Check(!s.Picking && !s.busy && NoBatch() && s.Status.Text.Contains("未另存"),"reject stale "+name);
            restore();s.UpdateTotals();
        }
        await Reject("shared recipe",()=>s.recipe=std with{motion=15},()=>s.recipe=std);
        await Reject("destination",()=>s.folder=Path.Combine(root,"change"),()=>s.folder=root);
        await Reject("scope",()=>s.exportTarget=ExportTarget.Within,()=>s.exportTarget=ExportTarget.Tested);
        await Reject("per-photo plan",()=>one.individual=std with{ratio=40},()=>one.individual=null);
        await Reject("trial bytes",()=>one.measured--,()=>one.measured++);
        await Reject("trial text",()=>one.measurement="different",()=>one.measurement="原试算");
        await Reject("tested recipe",()=>one.tested=std with{target=5000000},()=>one.tested=std);
        var hash=one.hash;
        await Reject("hash",()=>one.hash="different",()=>one.hash=hash);
        await Reject("pending result",()=>s.unconfirmed.Add(one.hash,new(root,"","review")),()=>s.unconfirmed.Remove(one.hash));
        await Reject("queue order",s.photos.Reverse,s.photos.Reverse);
        Check(Unchanged(),"restore test fixtures");
        var written=new List<(Photo photo,Recipe plan)>();
        var gate=new TaskCompletionSource();
        async Task<JsonElement> Publish(Photo p,string dir,Recipe r){
            written.Add((p,r));
            await gate.Task;
            string file=$"copy-{written.Count}.jpg";
            using(var f=File.Open(Path.Combine(dir,file),FileMode.CreateNew))f.Write(preview);
            return JsonSerializer.SerializeToElement(new{
                file,original=p.size,source_sha256=p.hash,output_sha256=Convert.ToHexString(SHA256.HashData(preview)),
                primary=preview.Length,output=preview.Length,width=p.width,height=p.height,edge=0
            });
        }
        Click(s.ScopeWithin);Click(s.PickEntry);
        Check(!s.PickShortcut(rows[0],Key.Space,ModifierKeys.None,false),"discarded row cannot change reopened picker");
        Snap("06-within");
        Check(s.pickRows.Length==9 && s.pickRows.All(r=>r.Mode=="严格上限" && !r.Over && r.Picked) &&
            s.PickTitle.Text.Contains("严格封顶"),"strict filter excludes quality and above-target items");
        Click(s.PickNone);
        s.pickRows[2].Picked=true;s.pickRows[1].Picked=true;
        Snap("07-subset");
        var saving=s.ConfirmPicks(Publish,OpenReport);
        Check(!s.Picking && s.busy && written.Count==1 && written[0].photo==ratio && !s.PickEntry.IsEnabled,
            "selection consumed before first await and taken in queue order");
        await s.ConfirmPicks(Publish,OpenReport);
        Click(s.PickCommit);Click(s.PickEntry);
        Check(written.Count==1 && !s.stop && !s.Picking,"duplicate commit and stale popup ignored");
        gate.SetResult();await saving;
        Check(written.Select(x=>x.photo).SequenceEqual(new[]{ratio,strict}) &&
            written[0].plan==ratio.individual with{mode=1} && written[1].plan==strict.individual &&
            ratio.individual.mode==0 && s.recipe==std && !s.busy,"strict only when encoding and per-file settings remain");
        Check(original.Where(x=>x.Trial.Item!=ratio && x.Trial.Item!=strict).All(x=>x==s.PickSnapshot(x.Trial.Item)) &&
            s.unconfirmed.Count==1 && s.ExportItems().Length==7 && s.Start.Content.Equals("生成 7 张副本"),
            "every unselected trial and receipt preserved, full remaining scope restored");
        var files=Directory.GetFiles(s.latest);
        Check(files.Length==4 && File.ReadLines(Path.Combine(s.latest,"report.jsonl")).Count()==2,
            "exactly two receipts and two synthetic copies");
        Click(s.ScopePassed);Click(s.PickEntry);
        Check(s.pickRows.Length==15 && s.pickRows.All(x=>x.Picked),"new picker starts fresh without delivered items");
        Click(s.PickNone);
        foreach(var r in s.pickRows)r.Picked=r.Item==over || r.Item==fixedQ;
        await s.ConfirmPicks(Publish,OpenReport);
        Check(written.Skip(2).SequenceEqual(new[]{(over,std),(fixedQ,fixedQ.individual)}) && files.All(File.Exists) &&
            s.unconfirmed.Count==1 && s.ExportItems().Length==13,"tested export preserves approximate and quality modes, prior copies intact");
        Click(s.PickEntry);Click(s.PickNone);s.pickRows[0].Picked=true;s.pickRows[1].Picked=true;
        int tries=0;
        await s.ConfirmPicks((p,dir,r)=>{
            tries++;
            using var f=File.Open(Path.Combine(dir,"uncertain.jpg"),FileMode.CreateNew);f.WriteByte(1);
            throw new IOException("simulated lost receipt");
        },OpenReport);
        Check(tries==1 && one.NeedsReview && s.unconfirmed.ContainsKey(one.hash) && s.unconfirmed.ContainsKey(held.hash)
            && extra[0].tested!=null && !s.ExportItems().Contains(one),"new uncertain copy stops batch and remains held");
        foreach(var p in s.photos.Where(p=>p.Pending))p.ForgetTrial();
        s.UpdateTotals();Click(s.PickEntry);
        Check(!s.Picking && s.PickEntry.Visibility==Visibility.Collapsed && !s.Start.IsEnabled,"empty filter cannot open picker");
        Check(s.photos.All(OriginalMatches) && !File.Exists(SettingsPath),"all generated inputs intact and no preferences written");
        Console.WriteLine($"PASS {n}");
    }
}
#endif
