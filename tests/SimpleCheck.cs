#if DEBUG
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Security.Cryptography;
using System.Text.Json;
namespace Luma;

public static class SimpleCheck {
    [STAThread] public static int Main(string[] args) {
        int code=1;
        var d=Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(d));
        async void Run(){
            try {
                if(args.Length!=3 || Directory.EnumerateFileSystemEntries(".").Any())throw new IOException("Use an empty working directory and specify <app folder> <fixtures> <reviewed engine SHA-256>");
                string home=Path.GetFullPath(args[0]);
                using var engine=File.OpenRead(Path.Combine(home,"luma-engine","luma-engine.exe"));
                if(Convert.ToHexStringLower(SHA256.HashData(engine))!=args[2].ToLowerInvariant())
                    throw new IOException("unexpected engine");
                AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY",home+Path.DirectorySeparatorChar);
                if(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)!=home)throw new IOException("unexpected base");
                await Shell.RunSimpleCheck(Path.GetFullPath(args[1]));
                code=0;
            }catch(Exception e){Console.Error.WriteLine(e);}
            finally{d.InvokeShutdown();}
        }
        d.BeginInvoke(Run);Dispatcher.Run();return code;
    }
}
public partial class Shell {
    async Task CheckSavedDetails(Action<bool,string> ensure,Action<string> matrix){
        var photo=SimplePhoto;
        var receipt=photo.copy;
        var cover=EasyImage.Source;
        ensure(EasyCompare.Visibility==Visibility.Visible && cover!=null,"saved photo offers detail comparison");
        await loadStill.WaitAsync();
        Task first,second;
        try{
            first=OpenDetail();
            ensure(DetailOpen && !CanChange && !EasySurface.IsEnabled && !first.IsCompleted,"waiting comparison shields other actions");
            ensure(EasyShortcut(Key.Escape,ModifierKeys.None,false) && !DetailOpen,"escape cancels pending comparison");
            second=OpenDetail();
        }finally{loadStill.Release();}
        await Task.WhenAll(first,second);
        ensure(DetailOpen && DetailOriginal.Source!=null && DetailCopy.Source!=null && !SheetOpen &&
            DetailSplit.Focusable && DetailSplit.Value==50 && DetailDone.Focusable,"only newest verified pair appears");
        matrix("compare");
        ensure(!InputMethod.GetIsInputMethodEnabled(DetailSplit) && InputMethod.GetIsInputMethodSuspended(DetailSplit) &&
            !InputMethod.GetIsInputMethodEnabled(SheetScroll) && InputMethod.GetIsInputMethodSuspended(SheetScroll),
            "non-text slider and help scroll receive navigation without launching text input");
        EasyNavigate(EasyNext,null);
        ensure(EasyShortcut(Key.O,ModifierKeys.Control,false) && EasyShortcut(Key.Left,ModifierKeys.None,false) &&
            SimplePhoto==photo && DetailSplit.Value==46,"keyboard adjusts comparison without changing photo");
        ensure(EasyShortcut(Key.OemPlus,ModifierKeys.Shift,false) && detailZoom==1.5,"keyboard zoom");
        DetailPlus.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,DetailPlus));
        ensure(detailZoom==2.25 && EasyShortcut(Key.Down,ModifierKeys.Shift,false) && detailY<0,"zoom and keyboard pan");
        matrix("compare-zoom");
        DetailFit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,DetailFit));
        ensure(detailZoom==1 && detailX==0 && detailY==0 && DetailSplit.Value==50,"reset both views");
        ensure(EasyShortcut(Key.Escape,ModifierKeys.None,false) && CanChange && !DetailOpen && EasySurface.IsEnabled &&
            DetailOriginal.Source==null && DetailCopy.Source==null && EasyImage.Source==cover &&
            step==SimpleStep.Finished && SimplePhoto==photo,"escape releases images and restores saved cover");
        photo.copy=receipt with{Digest=new string('0',64)};
        try{
            await OpenDetail();
            ensure(!DetailOpen && SheetOpen && SheetTitle.Text=="暂时无法对比" && sheetOwner==EasyCompare &&
                DetailOriginal.Source==null && DetailCopy.Source==null,"bad receipt shows no comparison and returns focus to its owner");
            DismissSheet(null,null);
        }finally{photo.copy=receipt;}
    }
    static string SimpleDigest(string f){
        using var stream=File.OpenRead(f);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }
    internal static async Task RunSimpleCheck(string fixture){
        if(SettingsPath!=Path.GetFullPath(".build/ui-check/presets-045.json"))throw new IOException("settings isolation");
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        var legacy=new Recipe(target:4_000_000,edge:1920);
        File.WriteAllText(SettingsPath,JsonSerializer.Serialize(new[]{legacy,new Recipe(2_500_000),null}));
        var before=SimpleDigest(SettingsPath);
        var app=new Shell();
        await app.TestSimple(fixture,legacy);
        if(SimpleDigest(SettingsPath)!=before || app.recipe!=legacy || app.slots[0].target!=2_500_000)
            throw new IOException("changed preferences");
        if(app.IsVisible||app.IsLoaded||PresentationSource.FromVisual(app)!=null)throw new IOException("presentation source");
        Console.WriteLine("PASS preferences and detached window");
    }
    async Task TestSimple(string fixture,Recipe legacy,Photo previous=null,Dictionary<string,string> firstCopies=null){
        string halo=Path.Combine(fixture,"Luma-Halo-Single.jpg"),pulse=Path.Combine(fixture,"Luma-Pulse-Dual.jpg"),
            tide=Path.Combine(fixture,"Luma-Tide-Dual.jpg");
        var expected=new Dictionary<string,string>{
            [halo]="4cf62e2570bf82471f8b2c0c3df97b33cce5d99897db8208996c32d365d73306",
            [pulse]="aefcd8ea1e462bbf72b8fa216e553a019415f71851facc25f5f579e11747fb0f",
            [tide]="0a54ec062b3bcda03263ffacb5a85722d0e814178cbf5ff247cd22994a0ee33b"};
        int count=0,hits=0,layout=0;
        void Ensure(bool ok,string label){
            if(!ok)throw new Exception(label);
            Console.WriteLine($"PASS {++count} {label}");
        }
        Ensure(expected.All(x=>SimpleDigest(x.Key)==x.Value),"synthetic inputs pinned");
        string root=Path.GetFullPath(previous==null?"results":"exceptions");
        Directory.CreateDirectory(root);
        using var geometry=new StreamWriter(Path.Combine(root,"bounds.tsv")){AutoFlush=true};
        geometry.WriteLine("screen\tw\th\tbutton\tx\ty\twidth\theight\thit");
        void Tap(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));
        void Option(int i)=>Tap(SheetItems.Children.OfType<Button>().ElementAt(i));
        void Press(Key k){if(!EasyShortcut(k,ModifierKeys.None,false))throw new Exception(k.ToString());}
        void Position(int w,int h){
            Surface.Measure(new Size(w,h));Surface.Arrange(new Rect(0,0,w,h));Surface.UpdateLayout();
            if(Surface.RenderSize!=new Size(w,h))throw new Exception("layout");
        }
        void Screen(string name,int w,int h,bool image=true){
            layout++;
            Position(w,h);
            if(image)Capture(Path.Combine(root,$"{name}-{w}.png"));
            var buttons=DetailOpen?new[]{DetailMinus,DetailFit,DetailPlus,DetailDone}:
                SheetOpen?new[]{SheetClose}.Concat(SheetItems.Children.OfType<Button>()):
                !SimpleMode?new[]{LeavePro,ProStop}.Concat(Tools.Children.OfType<Button>()):
                step==SimpleStep.Home?new[]{More,EasyChoose}:
                new[]{BackHome,More,EasyPrimary,EasyAgain,EasyTarget,EasyDetails,EasyPlay,EasyCompare,EasyPrev,EasyNext,ChangeFolder};
            foreach(var button in buttons){
                bool hidden=false;
                for(DependencyObject o=button;o!=null && o!=Surface;o=VisualTreeHelper.GetParent(o))
                    if(o is UIElement u && u.Visibility!=Visibility.Visible)hidden=true;
                if(hidden)continue;
                Point pt=button.TranslatePoint(new Point(),Surface);
                var center=button.TranslatePoint(new Point(button.ActualWidth/2,button.ActualHeight/2),Surface);
                DependencyObject obj=null;
                VisualTreeHelper.HitTest(Surface,o=>o is UIElement el && (!el.IsHitTestVisible || el.Visibility!=Visibility.Visible)?
                    HitTestFilterBehavior.ContinueSkipSelfAndChildren:HitTestFilterBehavior.Continue,r=>{
                        obj=r.VisualHit;return HitTestResultBehavior.Stop;
                    },new PointHitTestParameters(center));
                while(obj!=null && obj!=button)obj=VisualTreeHelper.GetParent(obj);
                bool hit=obj==button && button.IsEnabled && button.Focusable && button.ActualWidth>25 && button.ActualHeight>25 &&
                    pt.X>=-1 && pt.Y>=-1 && pt.X+button.ActualWidth<=w+1 && pt.Y+button.ActualHeight<=h+1;
                string id=button.Name!=""?button.Name:button.Content.ToString();
                geometry.WriteLine($"{name}\t{w}\t{h}\t{id}\t{pt.X:F1}\t{pt.Y:F1}\t{button.ActualWidth:F1}\t{button.ActualHeight:F1}\t{hit}");
                if(!hit)throw new Exception($"{name} {w} {id} hit");
                hits++;
            }
        }
        void Matrix(string name){
            foreach(var (w,h) in new[]{(1120,717),(784,381),(800,420),(853,480),(960,640),(1440,900)})
                Screen(name,w,h,w==784||w==1120);
            Position(1120,717);
        }
        async Task Still(){
            for(int i=0;i<100 && EasyImage.Source==null;i++)await Task.Delay(30);
            if(EasyImage.Source==null)throw new Exception("missing still");
        }
        string output=Path.Combine(root,"copies");
        // Review shows the initial label. Switch to a guarded fixture directory before invoking save.
        ShowSimple();
        Ensure(SimpleMode && step==SimpleStep.Home && Professional.Visibility==Visibility.Collapsed && recipe==legacy &&
            simpleTarget==3000000 && SimplePhoto==null,"clean home and independent defaults");
        string duplicate=Path.Combine(root,"重复.jpg"),broken=Path.Combine(root,"不完整.jpg");
        File.Copy(halo,duplicate);
        File.WriteAllText(broken,"not a photo");
        if(previous==null){
            Matrix("home");
            bool SeparateShadow(Button b)=>b.Effect==null &&
                b.Template.FindName("ActionPlate",b) is Border {Effect:System.Windows.Media.Effects.DropShadowEffect} &&
                b.Template.FindName("ActionSurface",b) is Grid {Effect:null};
            Ensure(SeparateShadow(EasyChoose),"home action text separate from shadow");
            string originalBase=AppContext.BaseDirectory;
            string emptyEngine=Path.Combine(root,"missing-engine");
            Directory.CreateDirectory(emptyEngine);
            AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY",emptyEngine+Path.DirectorySeparatorChar);
            try{
                await InspectEasy([halo]);
                Ensure(step==SimpleStep.Home && SheetOpen && SheetTitle.Text.Contains("组件") &&
                    SheetItems.Children.OfType<TextBlock>().Any(b=>b.Text.Contains("完整解压")&&b.Text.Contains("luma-engine")) &&
                    omitted.Count==0 && !Directory.Exists(output),"missing engine explains full extraction, does not blame photo");
                Screen("missing-engine",784,381);
                Press(Key.Escape);
            }finally{AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY",originalBase);}
            Tap(More);Screen("more",784,381);
            Option(1);Screen("help",784,381);
            Ensure(SheetOpen && !CanChange && !EasySurface.IsEnabled,"modal shield");
            Press(Key.Escape);
            Ensure(!SheetOpen && CanChange,"escape dismisses overlay");
            var inspect=InspectEasy([halo]);
            Ensure(step==SimpleStep.Checking,"checking");
            Screen("check",1120,717);
            await inspect;
            await Still();
            Ensure(step==SimpleStep.Ready && toSave.Length==1 && EasyNext.Visibility!=Visibility.Visible &&
                EasyPrimary.Content.Equals("保存副本") && AfterSize.Text=="3 MB" && !Directory.Exists(output),"single photo ready, no output");
            Matrix("single");
            Tap(EasyTarget);Screen("target",784,381);
            Ensure(FirstChoice()==SheetItems.Children.OfType<Button>().ElementAt(1),"default target takes keyboard focus");Option(0);
            Ensure(simpleTarget==2_000_000 && AfterSize.Text=="2 MB" && recipe==legacy,"smaller target without changing professional settings");
            Tap(EasyTarget);
            Ensure(FirstChoice()==SheetItems.Children.OfType<Button>().First(),"chosen small target focused");Option(2);
            Ensure(simpleTarget==4_000_000 && AfterSize.Text=="4 MB","bigger target");
            Tap(EasyTarget);Option(1);
            await InspectEasy([pulse,halo,duplicate,tide,halo,broken]);
            await Still();
            Ensure(toSave.Length==3 && omitted.Count==3 && EasyNext.Visibility==Visibility.Visible &&
                BeforeSize.Text==FriendlyBytes(toSave.Sum(p=>(long)p.size)) && AfterSize.Text=="9 MB","mixed selection deduplicated, excludes invalid and skipped");
            Ensure(AfterLabel.Text=="预计另占" && EasyNotice.Text.Contains("原片不变"),"pending copies add space, originals retained");
            Matrix("ready");
            Ensure(EasyCompare.Visibility==Visibility.Collapsed,"no comparison before saving");
            async Task VisibleMotion(Task work,string name){
                var wait=System.Diagnostics.Stopwatch.StartNew();
                while(MotionStage.Visibility!=Visibility.Visible && !work.IsCompleted && wait.ElapsedMilliseconds<25000)await Task.Delay(12);
                if(SheetOpen)throw new Exception(SheetTitle.Text+" "+string.Join(" ",SheetItems.Children.OfType<TextBlock>().Select(t=>t.Text)));
                Ensure(!work.IsCompleted && MotionStage.Visibility==Visibility.Visible && EasyPlay.IsEnabled &&
                    MovingImage.Source is System.Windows.Media.Imaging.WriteableBitmap surface &&
                    surface.PixelWidth>50 && surface.PixelHeight>50 && MotionRail.Visibility==Visibility.Visible &&
                    inlineSession!=null && CanChange && !EasyWorking && inlineSound==null,
                    name+" inline playback active and no sound device in debug");
                await Task.Delay(140);
                Ensure(MotionProgress.ScaleX>0 && MotionProgress.ScaleX<=1 && EasyPlay.Content.ToString().Contains("停止"),
                    name+" inline progress");
            }
            bool Restored()=>inlineSession==null && inlineSound==null && MotionStage.Visibility==Visibility.Collapsed &&
                MovingImage.Source==null && MotionRail.Visibility==Visibility.Collapsed &&
                MotionProgress.ScaleX==0 && EasyPlay.Content.ToString().Contains("播放实况") && !SheetOpen;
            var readyCover=EasyImage.Source;
            var load=PlayInline();
            await VisibleMotion(load,"original");
            Screen("inline",784,381);
            Press(Key.Escape);await load;
            Ensure(step==SimpleStep.Ready && EasyImage.Source==readyCover && readyCover!=null && Restored(),
                "escape stops only the current movie and restores its cover");
            load=PlayInline();
            var owner=SimplePhoto;
            Press(Key.Right);
            await load;await Still();
            Ensure(owner!=SimplePhoto && Restored(),"next cancels pending decode and discards stale frames");
            Press(Key.Left);await Still();
            load=PlayInline();await PlayInline();await load;
            Ensure(Restored() && SimplePhoto==owner,"rapid stop while opening cannot create a second player");
            load=PlayInline();
            Tap(EasyTarget);
            await load;
            Ensure(SheetOpen && inlineSession==null && MotionStage.Visibility==Visibility.Collapsed,"sheet always stops playback");
            Press(Key.Escape);
            Ensure(Restored(),"no stale preview after dismissing sheet");
            {
                var raw=File.ReadAllBytes(owner.path);
                int primary=owner.sizes[0];
                var mv=InlineMovie.MainVideo(raw,primary,owner.hash);
                Ensure(mv.Length>1000 && mv.AsSpan(4,8).SequenceEqual("ftypmp42"u8),"verified primary slice");
                var sub=InlineMovie.ReadSecondary(new MemoryStream(raw),raw.Length,primary,owner.hash,owner.sizes[3],CancellationToken.None);
                Ensure(sub.Length>1000 && sub.Length==owner.sizes[3] && sub.AsSpan(4,8).SequenceEqual("ftypmp42"u8),"verified secondary slice");
                int badSecondary=0;
                void RejectSecond(byte[] data,int expected){
                    try{InlineMovie.ReadSecondary(new MemoryStream(data),data.Length,primary,Convert.ToHexString(SHA256.HashData(data)),expected,CancellationToken.None);}
                    catch(Exception e) when(e is IOException or InvalidDataException or JsonException or KeyNotFoundException or FormatException){badSecondary++;}
                }
                RejectSecond(raw,owner.sizes[3]+1);
                var altered=raw.ToArray();altered[^4]=0;altered[^1]=127;RejectSecond(altered,0);
                altered=raw.ToArray();altered[^9]=12;RejectSecond(altered,0);
                altered=raw.ToArray();altered[altered.AsSpan().LastIndexOf("live.subVideoSize"u8)]^=4;RejectSecond(altered,0);
                altered=raw.ToArray();altered[altered.AsSpan().LastIndexOf("offset"u8)+8]=48;RejectSecond(altered,0);
                Ensure(badSecondary==5,"secondary size mismatch, footer, name and offset rejected");
                var timing=new PlaybackClock();
                Ensure(timing.At(0,-1)==0 && timing.At(50,35)==35 && timing.At(85,35)==70 &&
                    timing.At(100,-1)==85 && timing.At(113,60)==85 && timing.At(130,127)==127 &&
                    timing.At(200,126)==197 && timing.At(400,127)==397 && timing.At(680,1234)==677,
                    "video clock advances through stale or missing audio and never regresses");
                int rejects=0;
                void Bad(string pin,int n){
                    try{InlineMovie.MainVideo(raw,n,pin);}
                    catch(Exception e) when(e is IOException or InvalidDataException){rejects++;}
                }
                Bad(owner.hash,primary+1);Bad(owner.hash,0);Bad(new string('0',64),primary);
                raw[^8]^=32;Bad(Convert.ToHexString(SHA256.HashData(raw)),primary);
                Ensure(rejects==4,"changed content, invalid boundary and footer rejected");
                using var bytes=new MemoryStream();using var bw=new BinaryWriter(bytes);
                bw.Write("LMP1"u8);
                foreach(int k in new[]{1,1,90,2,2,16000,2})bw.Write(k);
                bw.Write((short)0);bw.Write(0);bw.Write(0xff224455U);bw.Write(1);bw.Write(0xffaaaaaaU);
                bytes.Position=0;
                var parsed=await InlineMovie.Receive(bytes,CancellationToken.None);
                Ensure(parsed.FrameAt(-1)==0 && parsed.FrameAt(1)==1 && parsed.FrameAt(3)==1 && parsed.Rotation==90,
                    "nonuniform timeline seeking and rotation");
                var good=bytes.ToArray();rejects=0;
                async Task BadFrame(byte[] data){
                    try{await InlineMovie.Receive(new MemoryStream(data),CancellationToken.None);}
                    catch(Exception e) when(e is IOException or InvalidDataException){rejects++;}
                }
                foreach(int field in new[]{0,7,11,12,19,23,24,28,34,41,42,49}){
                    var wrong=good.ToArray();wrong[field]^=127;
                    await BadFrame(wrong);
                }
                await BadFrame(good[..^1]);await BadFrame([..good,0]);
                Ensure(rejects==14,"reject invalid headers, frame clock, alpha, tails and partial reads");
                var silent=good[..32].Concat(good[34..]).ToArray();Array.Clear(silent,24,8);
                var accepted=await InlineMovie.Receive(new MemoryStream(silent),CancellationToken.None,true);
                Ensure(accepted.Pcm.Length==0 && accepted.FrameAt(1)==1,"secondary receives silent frames");
                await BadFrame(silent);
                try{await InlineMovie.Receive(new MemoryStream(good),CancellationToken.None,true);}
                catch(InvalidDataException){rejects++;}
                Ensure(rejects==16,"reject swapped audio modes");
            }
            Ensure(SeparateShadow(EasyPrimary),"save text separate from shadow");
            Tap(EasyDetails);Screen("skipped",784,381);
            Ensure(SheetItems.Children.OfType<TextBlock>().First().Text=="本次选择 6 张，跳过 3 张" && EasyTitle.Text=="可压缩 3 张照片","mixed count and skipped details");Press(Key.Escape);
            Press(Key.Left);Ensure(SimplePhoto.path==tide,"keyboard previous wraps");
            Press(Key.Right);Ensure(SimplePhoto.path==pulse,"keyboard next wraps");
            Tap(More);Option(0);
            Ensure(!SimpleMode && photos.Count==3 && Current.path==pulse && Current!=SimplePhoto &&
                Current.individual==null && recipe==legacy,"transfer to professional, no inherited simple settings");
            Matrix("professional");
            var pro=Current;
            bool ProRestored()=>Restored() && proPlaybackOwner==null && ProStill.Visibility==Visibility.Visible &&
                ProMotionStage.Visibility==Visibility.Collapsed && ProMotionProgress.ScaleX==0 && ProMovingImage.Source==null;
            async Task PlayingProfessional(Task work,bool sub){
                var wait=System.Diagnostics.Stopwatch.StartNew();
                while(ProMotionProgress.ScaleX==0 && !work.IsCompleted && wait.ElapsedMilliseconds<25000)await Task.Delay(12);
                Ensure(!work.IsCompleted && ProMovingImage.Source is System.Windows.Media.Imaging.WriteableBitmap &&
                    ProMotionStage.Visibility==Visibility.Visible && ProStill.Visibility==Visibility.Hidden &&
                    ProStop.IsEnabled && (sub?Second:Play)==proPlaybackOwner && ProMotionProgress.ScaleX>0 &&
                    ProStop.Content.ToString().Contains(sub?"副视频":"停止"),"professional inline "+(sub?"secondary":"main"));
            }
            var proCover=Picture.Source;
            var proClip=PlayMotion(true,false);
            await PlayingProfessional(proClip,false);
            Screen("pro-original",1120,717);
            Tap(ProStop);await proClip;
            Ensure(ProRestored() && Picture.Source==proCover,"stop restores cover");
            proClip=PlayMotion(true,true);
            await PlayingProfessional(proClip,true);
            Screen("pro-second",1120,717);
            await proClip;
            Ensure(ProRestored() && Picture.Source==proCover,"secondary completes and restores original");
            proClip=PlayMotion(true,true);Queue.SelectedIndex=1;await proClip;
            Ensure(ProRestored() && Current!=pro,"navigation cancels decoding");
            Queue.SelectedItem=pro;
            proClip=PlayMotion(true,false);
            pro.individual=new Recipe(target:2_100_000);
            Tap(LeavePro);
            await proClip;Ensure(ProRestored(),"leaving professional cancels playback");
            Ensure(SimpleMode && toSave.Length==3 && simpleTarget==3_000_000 && Current==pro,"return from professional");
            OpenProfessional();
            Ensure(photos.Count==3 && Current==pro && Effective.target==2_100_000,"repeat transfer preserves professional choice");
            Tap(LeavePro);
            await Still();
            simpleFolder=output;DisplayPath(); if(!simpleFolder.StartsWith(root))throw new IOException("isolation");
            Tap(EasyPrimary);
            Ensure(step==SimpleStep.Saving && !CanChange && !SheetOpen && !Directory.GetFiles(simpleOutput).Any(),"saving initiated only by explicit action");
            await Task.Delay(130);
            Tap(EasyPrimary);
            Ensure(!stopSimple && EasyShortcut(Key.Enter,ModifierKeys.None,true) && EasyShortcut(Key.Space,ModifierKeys.None,true),
                "second routed click and held keys cannot stop this save");
            await SaveSimple((_,_,_)=>throw new Exception("duplicate"));
            await InspectEasy([broken]);
            OpenProfessional();
            Ensure(step==SimpleStep.Saving && SimpleMode && toSave.Length==3,"re-entry and navigation blocked");
            await Still();
            Screen("saving",1120,717);
            Ensure(EasyCompare.Visibility==Visibility.Collapsed,"no comparison while saving");
            Ensure(EasyPrimary.Content.Equals("停止保存") && EasyPrimary.Style==(Style)EasyRoot.FindResource("Quiet") && EasyPrimary.Focusable && !InputMethod.GetIsInputMethodEnabled(EasyPrimary),"stop is secondary, keyboard accessible and does not require text entry");
            for(int i=0;i<1500 && EasyWorking;i++)await Task.Delay(100);
            if(toSave.Any(p=>p.error!=""))Console.WriteLine(string.Join(";",toSave.Select(p=>p.error)));
            Ensure(step==SimpleStep.Finished && failures.Count==0 && unconfirmed.Count==0 &&
                toSave.All(p=>p.result!="") && Directory.GetDirectories(output).Length==1 &&
                Directory.GetFiles(simpleOutput).Length==3 && Directory.GetFiles(simpleOutput).All(x=>x.EndsWith(".jpg")),"3 real copies, no report files");
            await Still();
            Matrix("done");
            await CheckSavedDetails(Ensure,Matrix);
            Ensure(EasyPrimary.Content.Equals("打开副本文件夹") && EasyPrimary.Style==(Style)EasyRoot.FindResource("MainAction"),"completion names destination and restores primary action");
            var doneCover=EasyImage.Source;
            var playingCopy=PlayInline();
            await VisibleMotion(playingCopy,"saved copy");
            Screen("inline-copy",1120,717);
            await playingCopy;
            Ensure(Restored() && step==SimpleStep.Finished && doneCover==EasyImage.Source && doneCover!=null,
                "normal completion shows saved cover without a new window");
            var savedForPreview=SimplePhoto;
            var realReceipt=savedForPreview.copy;
            savedForPreview.copy=realReceipt with{Digest=new string('0',64)};
            try{
                await PlayInline();
                Ensure(SheetOpen && SheetTitle.Text=="无法核对副本" && inlineSession==null && MovingImage.Source==null,
                    "unverified copy never reaches playback");
                Press(Key.Escape);
            }finally{savedForPreview.copy=realReceipt;}
            Ensure(Restored() && realReceipt.Matches(),"copy receipt still valid and cover unharmed");
            Ensure(AfterLabel.Text=="副本另占" && EasyNotice.Text.Contains("原片保留") && EasyNotice.Text.Contains("副本小了"),"confirmed copies have additional storage and clear savings");
            Tap(EasyDetails);Screen("details",1120,717);Press(Key.Escape);
            Ensure(PhotoPosition.Text.StartsWith("副本") && BeforeSize.Text==FriendlyBytes(toSave.Sum(p=>(long)p.size)) &&
                AfterSize.Text==FriendlyBytes(toSave.Sum(p=>(long)p.bytes)),"completion actuals and copy label");
            foreach(var p in toSave){
                var j=await Engine("inspect",p.result);
                var sha=SimpleDigest(p.result);
                Console.WriteLine($"COPY {p.FileName} {p.size} {p.bytes} {sha}");
                Ensure(j.GetProperty("digest").GetString()==sha && j.GetProperty("videos").GetInt32()==p.videos &&
                    j.GetProperty("width").GetInt32()==p.width && j.GetProperty("height").GetInt32()==p.height &&
                    p.bytes==j.GetProperty("size").GetInt32() && p.bytes<p.size,"engine readback "+p.FileName);
            }
            var saved=toSave.Single(p=>p.path==halo);
            Ensure(saved.bytes==2958449 && SimpleDigest(saved.result)=="a9740afb61adb85b26241c953b79fa2c23b9d4dd965af522b4025b8a5ddf1404","Halo matches 0.5.1 baseline");
            string originalBatch=simpleOutput;
            var originalHashes=toSave.ToDictionary(p=>p.result,p=>SimpleDigest(p.result));
            OpenProfessional();
            Ensure(photos.All(p=>!p.Pending && p.result!="") && pro.individual.target==2_100_000 && ExportItems().Length==0,
                "ordinary output excluded from next professional export, individual options preserved");
            Queue.SelectedItem=pro;
            var checkedCopy=pro.copy;
            Ensure(checkedCopy!=null && checkedCopy.Matches(),"professional owns checked copy");
            try{
                pro.copy=checkedCopy with{Digest=new string('0',64)};
                await PlayMotion(true,true);
                Ensure(ProRestored() && Status.Text.Contains("无法核对副本"),"changed copy cannot enter secondary playback");
            }finally{pro.copy=checkedCopy;}
            proClip=PlayMotion(true,true);await PlayingProfessional(proClip,true);
            Tap(ProStop);await proClip;
            Ensure(ProRestored() && checkedCopy.Matches(),"secondary copy is verified without a write");
            Tap(LeavePro);Tap(BackHome);
            Ensure(step==SimpleStep.Home && SimplePhoto==null && EasyWork.Visibility==Visibility.Collapsed,"back button returns home");
            await InspectEasy([pulse,halo,tide]);
            Ensure(toSave.Length==0 && EasyPrimary.Content.Equals("打开副本文件夹") && EasyTarget.Visibility==Visibility.Collapsed &&
                EasyNotice.Text.Contains("不会重复保存") && !EasyNotice.Text.Contains("专业模式"),"reselecting saved originals offers no ordinary save action");
            Ensure(EasyTitle.Text=="本次已存过 3 张" && EasyNotice.Text.Contains("重新打开"),"saved denominator and current session only");
            await Still();Screen("already-saved",784,381);
            var revealed=new List<string>();
            await RevealCopies(simplePhotos.ToArray(),revealed.Add);
            Ensure(revealed.SequenceEqual([originalBatch]) && !SheetOpen && !verifyingCopies,
                "reselected verified originals reveal exact actual directory without launching Explorer");

            await InspectEasy([pulse,broken]);
            Ensure(EasyTitle.Text=="本次已存过 1 张" && EasyDetails.Content.ToString().StartsWith("跳过 1 张") &&
                omitted.Count==1 && toSave.Length==0 && EasyPrimary.Content.Equals("打开副本文件夹"),
                "mixed remembered and unreadable has separate counts without new writes");
            await Still();Matrix("remembered-other");
            await InspectEasy([pulse,halo,tide]);
            await SaveSimple(WriteSimple);
            Ensure(Directory.GetDirectories(output).Single()==originalBatch,"no new folder on blocked repeat");
            await InspectEasy([duplicate]);
            Ensure(toSave.Length==0 && OmitWhy(SimplePhoto).Contains("本次已保存"),"same contents under a new filename still blocked");
            OpenProfessional();
            Ensure(Current.result!="" && !Current.Pending,"completed selection in professional");
            Tap(Again);Tap(LeavePro);
            Ensure(toSave.Length==0,"deliberate professional requeue does not reset ordinary repeat protection");
            OpenProfessional();
            Ensure(Current.Pending && ExportItems().Length==1,"professional requeue remains available after switching");
            Clear(null,null);Tap(LeavePro);
            await InspectEasy([halo]);
            Ensure(toSave.Length==0,"session memory survives professional clear and reselect");
            await InspectEasy([saved.result]);
            Ensure(toSave.Length==0 && EasyPrimary.Content.Equals("重新选择照片") && EasyTarget.Visibility==Visibility.Visible,
                "already below target skipped, no disabled save");
            await Still();Screen("below",784,381);
            Tap(EasyTarget);Option(0);
            Ensure(toSave.Length==1 && AfterSize.Text=="2 MB","lower target makes small source eligible");
            Tap(EasyTarget);Option(1);
            Press(Key.Escape);Ensure(step==SimpleStep.Home,"escape returns home");
            await InspectEasy([broken]);
            Ensure(toSave.Length==0 && simplePhotos.Count==0 && omitted.Count==1 && EasyPrimary.Content.Equals("重新选择照片"),"all invalid");
            Screen("invalid",784,381);
            Ensure(originalHashes.All(x=>SimpleDigest(x.Key)==x.Value),"no overwrite after repeated selections");
            await InspectEasy([pulse,halo,tide]);
            var oldReceipt=savedThisSession[saved.hash];
            var scratch=Path.Combine(root,"scratch-copy");
            Directory.CreateDirectory(scratch);
            var candidate=Path.Combine(scratch,"copy.jpg");
            File.Copy(saved.result,candidate);
            SavedCopy testCopy;
            using(var stream=File.OpenRead(candidate))testCopy=oldReceipt with{FileName=candidate,Key=FileKey.Read(stream)};
            savedThisSession[saved.hash]=testCopy;
            await RevealCopies(simplePhotos.ToArray(),revealed.Add);
            Ensure(SheetOpen && SheetItems.Children.OfType<Button>().Count()==2 && revealed.Count==1,
                "separate batch directories never redirect to an unrelated latest folder");
            Screen("two-folders",784,381);Press(Key.Escape);
            await InspectEasy([halo]);
            Ensure(EasyPrimary.Content.Equals("打开副本文件夹") && toSave.Length==0,"verified detached receipt before edits");
            async Task BlockReveal(string label){
                await RevealCopies(simplePhotos.ToArray(),revealed.Add);
                Ensure(SheetOpen && SheetTitle.Text.Contains("无法核对") && revealed.Count==1 && toSave.Length==0 &&
                    EasyPrimary.Content.Equals("核对保存位置") && !verifyingCopies && !EasyWorking,label);
                Press(Key.Escape);
                await SaveSimple(WriteSimple);
                if(Directory.GetDirectories(output).Length!=1)throw new Exception("unsafe second save");
            }
            using(var held=File.Open(candidate,FileMode.Open,FileAccess.Read,FileShare.None))
                await BlockReveal("locked copy never revealed or re-saved");
            var rawCopy=File.ReadAllBytes(candidate);
            using(var file=File.OpenWrite(candidate))file.WriteByte((byte)(rawCopy[0]^1));
            await BlockReveal("in-place same-size digest mismatch never revealed or re-saved");
            using(var file=File.OpenWrite(candidate))file.WriteByte(rawCopy[0]);
            Ensure(testCopy.Matches(),"unaltered identity and restored digest verify");
            File.Move(candidate,Path.Combine(scratch,"moved.jpg"));
            await InspectEasy([halo]);
            await BlockReveal("missing or moved copy blocked even on fresh selection");
            await Still();Screen("moved",784,381);
            File.WriteAllBytes(candidate,rawCopy);
            Ensure(SimpleDigest(candidate)==SimpleDigest(saved.result),"replacement bytes identical");
            await BlockReveal("same path, bytes and size but different file ID rejected");
            savedThisSession[saved.hash]=oldReceipt with{Key=null};
            await BlockReveal("unknown file identity stays blocked");
            OpenProfessional();
            Ensure(Current.NeedsReview && ExportItems().Length==0 && unconfirmed[saved.hash].Unavailable,
                "known unavailable receipt blocks professional transfer");
            Clear(null,null);Tap(LeavePro);OpenProfessional();
            Ensure(Current.NeedsReview && ExportItems().Length==0,"professional clear cannot bypass missing-copy hold");
            ResolveHeld(Current,_=>false);
            Ensure(Current.NeedsReview && ExportItems().Length==0,"cancel missing-copy review keeps professional blocked");
            ResolveHeld(Current,_=>true);
            Ensure(Current.Pending && ExportItems().Length==1,"explicit professional review enables only manual requeue");
            Tap(LeavePro);
            Ensure(toSave.Length==0 && AlreadySaved(SimplePhoto),"ordinary duplicate protection survives manual review");
            savedThisSession[saved.hash]=oldReceipt;
            var second=new Shell();
            await second.TestSimple(fixture,legacy,saved,originalHashes);
            Ensure(!second.IsLoaded && PresentationSource.FromVisual(second)==null,"second session also detached");
        }else{
            simpleFolder=output;
            var canceled=InspectEasy([tide,halo,pulse]);
            Press(Key.Escape);
            Ensure(stopSimple && !EasyPrimary.IsEnabled && EasyWorking,"stop checking requested");
            await canceled;
            Ensure(toSave.Length==1 && notChecked==2 && step==SimpleStep.Ready && AfterSize.Text=="3 MB",
                "stop checking keeps only verified entries");
            await Still();Screen("canceled-check",784,381);
            Ensure(EasyPrimary.Content.Equals("只保存这 1 张") && EasyTitle.Text=="还有 2 张未检查" && EasyNotice.Text.Contains("已检查"),"stopped inspection shows the unchecked count before saving a subset");
            await InspectEasy([duplicate]);
            await Still();
            File.Copy(tide,duplicate,true);
            await SaveSimple(WriteSimple);
            Ensure(failures.Count==1 && failures[0].Reason.Contains("变动") && unconfirmed.Count==0 &&
                !Directory.GetFiles(simpleOutput).Any() && SimpleDigest(duplicate)==expected[tide],
                "actual engine rejects changed source without writing");
            Screen("changed",784,381);
            Tap(EasyDetails);Screen("changed-detail",784,381);Press(Key.Escape);
            await InspectEasy([halo]);
            simpleFolder=broken;
            await SaveSimple(WriteSimple);
            Ensure(simpleOutput=="" && remaining==1 && EasyPrimary.Content.Equals("更换保存位置") && File.ReadAllText(broken)=="not a photo",
                "invalid destination shows location recovery");
            Screen("directory",784,381);
            simpleFolder=output;
            await InspectEasy([halo,tide,broken]);
            var saveAgain=SaveSimple(WriteSimple);
            Press(Key.Escape);
            Ensure(stopSimple && !EasyPrimary.IsEnabled && step==SimpleStep.Saving,"stop after current photo");
            await saveAgain;
            Ensure(step==SimpleStep.Finished && remaining==1 && failures.Count==0 && toSave[1].Pending &&
                toSave[0].result!="" && simpleOutput!=Path.GetDirectoryName(previous.result) && Directory.GetFiles(simpleOutput).Length==1 &&
                SimpleDigest(toSave[0].result)==SimpleDigest(previous.result) && firstCopies.All(x=>SimpleDigest(x.Key)==x.Value),
                "new window has independent session, canceled batch keeps first and leaves second untouched");
            await Still();Screen("stopped",784,381);
            Ensure(BeforeSize.Text==FriendlyBytes(previous.size) && AfterSize.Text==FriendlyBytes(previous.bytes),"partial totals reflect confirmed output only");
            Ensure(CanContinueBatch && EasyAgain.Content.Equals("检查剩余照片"),"manual stop gives a review action");
            Ensure(AfterLabel.Text=="副本另占" && EasyNotice.Text.Contains("核对已存副本") &&
                EasyNotice.Text.Contains("不会自动保存"),"partial review explains the next step");
            string stoppedFolder=simpleOutput;
            int directoryCount=Directory.GetDirectories(output).Length;
            Tap(EasyAgain);
            for(int i=0;i<500 && EasyWorking;i++)await Task.Delay(40);
            Ensure(step==SimpleStep.Ready && toSave.Length==1 && SimplePhoto.path==tide && simpleTarget==3000000 &&
                simpleFolder==output && EasyTitle.Text.Contains("1 张") && EasyPrimary.Content.Equals("保存副本") &&
                Directory.GetDirectories(output).Length==directoryCount && Directory.GetFiles(stoppedFolder).Length==1,
                "remaining review checks just one pending source, keeps folder and target, never auto-saves");
            await Still();Screen("remaining",784,381);
            await InspectEasy([duplicate],new Dictionary<string,string>{{duplicate,expected[halo]}});
            Ensure(toSave.Length==0 && omitted.Single().Reason.Contains("变动") && Directory.GetDirectories(output).Length==directoryCount,
                "source changed before remaining review is not silently accepted");
            await InspectEasy([halo,tide]);
            Ensure(toSave.Length==1 && SimplePhoto.path==tide && BeforeSize.Text==FriendlyBytes(SimplePhoto.size) &&
                AfterSize.Text=="3 MB","only successful item from stopped batch skipped on reselect");
            await Still();Screen("partial-repeat",784,381);
            OpenProfessional();Clear(null,null);Tap(LeavePro);
            await InspectEasy([pulse,tide]);
            int writes=0;
            await SaveSimple((p,d,r)=>{
                writes++;throw new DeliveryUnknown(new Exception("English diagnostics should stay private"));
            });
            Ensure(writes==1 && unconfirmed.Count==1 && remaining==1 && toSave[0].NeedsReview && failures.Count==0 &&
                EasyPrimary.Content.Equals("查看文件夹") && !EasyNotice.Text.Contains("diagnostics"),"unknown receipt stops batch, plain language recovery");
            Screen("held",784,381);
            Tap(EasyDetails);
            Ensure(!SheetItems.Children.OfType<TextBlock>().Any(t=>t.Text.Contains("diagnostics")),"details hide internal errors");
            Press(Key.Escape);
            OpenProfessional();
            Ensure(Current.NeedsReview && Current.path==pulse,"direct completion-to-professional handoff");
            ResolveHeld(Current,_=>false);Tap(LeavePro);
            Ensure(step==SimpleStep.Finished && EasyPrimary.Content.Equals("查看文件夹"),"canceling review keeps completion on hold");
            OpenProfessional();ResolveHeld(Current,_=>true);Tap(LeavePro);
            Ensure(step==SimpleStep.Ready && toSave.Length==2 && unconfirmed.Count==0 && !toSave.Any(NeedsAttention) &&
                simpleIssue=="" && !EasyNotice.Text.Contains("核对") && EasyPrimary.Content.Equals("保存 2 张副本") && writes==1,
                "direct review clears stale completion, no automatic retry");
            await Still();Screen("resolved",784,381);
            await SaveSimple((p,d,r)=>throw new DeliveryUnknown(new IOException("unknown")));
            OpenProfessional();
            Ensure(Current.NeedsReview && ExportItems().Select(p=>p.path).SequenceEqual([tide]),
                "second hold excludes Pulse and preserves Tide from the direct review");
            Clear(null,null);Tap(LeavePro);
            await InspectEasy([pulse]);
            Ensure(toSave.Length==0 && SimplePhoto.NeedsReview && EasyPrimary.Content.Equals("查看文件夹"),"reselect blocked until review");
            await Still();Screen("held-again",784,381);
            OpenProfessional();
            Ensure(Current.NeedsReview && ExportItems().Length==0,"simple hold transferred to professional");
            ResolveHeld(Current,_=>false);Tap(LeavePro);
            Ensure(toSave.Length==0 && SimplePhoto.NeedsReview,"professional review canceled, still held after return");
            OpenProfessional();ResolveHeld(Current,_=>true);Tap(LeavePro);
            Ensure(toSave.Length==1 && !SimplePhoto.NeedsReview && unconfirmed.Count==0,"explicit professional review allows retry");
            OpenProfessional();
            string review=Path.Combine(root,"review");
            Directory.CreateDirectory(review);
            HoldAfterError(Current,review,new HashSet<string>(),new DeliveryUnknown(new IOException("failed")),false);
            Tap(LeavePro);
            Ensure(SimplePhoto.NeedsReview && toSave.Length==0 && EasyPrimary.Content.Equals("查看文件夹"),"professional unknown blocks ordinary save");
            Tap(BackHome);OpenProfessional();Tap(LeavePro);
            Ensure(SimplePhoto.NeedsReview && toSave.Length==0,"held pro photo survives home and return");
            OpenProfessional();Clear(null,null);Tap(LeavePro);
            await InspectEasy([pulse,halo,tide]);
            Ensure(toSave.Length==1 && SimplePhoto.path==tide && AfterSize.Text=="3 MB" && unconfirmed.Count==1,
                "clearing queue cannot bypass held source, unrelated files still eligible");
            await Still();
            Screen("mixed-held",784,381);
            Ensure(firstCopies.All(x=>SimpleDigest(x.Key)==x.Value),"first batch unchanged after failures and review");
        }
        Ensure(expected.All(x=>SimpleDigest(x.Key)==x.Value),"inputs unchanged");
        Console.WriteLine($"END {count} assertions, {layout} layouts, {hits} buttons");
    }
}
#endif
