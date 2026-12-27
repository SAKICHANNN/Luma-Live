#if DEBUG
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace Luma;

public partial class Shell {
    // This driver only accepts our two SHA-pinned synthetic scenes. No personal
    // photos, no existing settings and no arbitrary write target inside a gallery.
    async Task CheckTrials(string root,string inputs){
        root=Path.GetFullPath(root);
        if(!Directory.Exists(root)||Directory.EnumerateFileSystemEntries(root).Any() || Directory.Exists(Path.GetDirectoryName(SettingsPath)))return;
        using var report=new StreamWriter(File.Open(Path.Combine(root,"trial-check.txt"),FileMode.CreateNew)){AutoFlush=true};
        string Digest(string path){
            using var f=File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(f)).ToLowerInvariant();
        }
        void Check(bool ok,string name){
            if(!ok)throw new Exception(name+" | "+TrialStatus.Text+" | "+Status.Text+" | "+string.Join(" | ",choices.Select(c=>c.Error)));
            report.WriteLine(name);
        }
        async Task Snap(string name){
            UpdateLayout();
            await Task.Delay(280);
            Capture(Path.Combine(root,name+".png"));
        }
        try{
            string tide=Path.Combine(inputs,"Luma-Tide-Dual.jpg"),halo=Path.Combine(inputs,"Luma-Halo-Single.jpg");
            Check(Digest(tide)=="0a54ec062b3bcda03263ffacb5a85722d0e814178cbf5ff247cd22994a0ee33b" &&
                Digest(halo)=="4cf62e2570bf82471f8b2c0c3df97b33cce5d99897db8208996c32d365d73306","synthetic hashes");
            int comparisons=0;
            foreach(int n in Enumerable.Range(1283,8192-1283+1)){
                foreach(int e in new[]{0,1280,1281,1920,2560,n-1,n,n+1>8192?0:n+1,8192}){
                    var basePlan=new Recipe(locked:n%4*4,edge:e,mode:n%3);
                    var items=StartingPlans(basePlan,Group.Pixels,n);
                    int[] sizes=items.Select(o=>o.edge==0 || o.edge>=n?n:o.edge&~1).ToArray();
                    if(!items.All(o=>o.Valid() && (o with{edge=e})==basePlan) || sizes[0]>=sizes[1] || sizes[1]>=sizes[2] ||
                       (e>=1280 && e<n && !sizes.Contains(e&~1)))throw new InvalidDataException("Pixel trial "+n+" "+e);
                    comparisons++;
                }
            }
            Check(comparisons==62190,"62190 pixel groups preserve all other fields");
            foreach(var o in new[]{new Recipe(target:500000),new Recipe(target:64000000),new Recipe(ratio:5),new Recipe(ratio:95),
                new Recipe(mode:2,photo_q:40,gain_q:40,video_q:51),new Recipe(mode:2,photo_q:100,gain_q:100,video_q:12)}){
                var a=StartingPlans(o,Group.Size,3072);
                Check(a.All(r=>r.Valid()) && a.Distinct().Count()==3 && a.Contains(o),"3 distinct bounds "+o.Share());
            }
            foreach(int flag in new[]{2,3}){
                var hdr=new Recipe(edge:2560,adaptive:flag);
                string wire=hdr.Share();
                Check(wire.StartsWith("LUMA5/") && Recipe.FromShare(wire)==hdr &&
                    Recipe.FromShare(wire.Replace("LUMA5/","LUMA4/"))==null &&
                    Recipe.FromShare(wire.Replace(",2560",",0"))==null,"v5 geometric flags "+flag);
                var tests=StartingPlans(hdr,Group.Pixels,4096);
                Check(tests[0].adaptive==flag && tests[1].adaptive==flag && tests[2].adaptive==(flag&1) &&
                    tests.All(o=>o.Valid() && Recipe.FromShare(o.Share())==o),"reset only resampling bit "+flag);
            }
            folder=Path.Combine(root,"exports");
            recipe=new Recipe();ShowChoices();
            await Add([tide,halo]);
            Check(photos.Count==2 && Current==photos[0] && Current.videos==2 && photos[1].videos==1 &&
                OpenTrials.IsVisible,"both scenes inspected");
            await Snap("home");
            Edit(null,null);
            ResizeImage.IsChecked=true;EdgeBox.Text="2560";EnhanceHdr.IsChecked=true;
            Check(Draft().adaptive==3 && Draft().edge==2560 && Draft().Valid(),"independent HDR checkbox");
            AutoJpeg.IsChecked=false;
            Check(Draft().adaptive==2 && Recipe.FromShare(Draft().Share())==Draft(),"two independent switches");
            AutoJpeg.IsChecked=true;
            EnhanceHdr.BringIntoView();
            await Snap("highlight");
            GainLock.IsChecked=true;
            Check(!ResizeImage.IsEnabled && EnhanceHdr.IsChecked!=true && Draft().edge==0 && Draft().adaptive==1,
                  "locking a static layer clears HDR resampling");
            DismissEditor(null,null);
            await BeginTrials();UpdateLayout();
            Check(Comparing && !MainArea.IsEnabled && trialOriginal.PixelWidth==3072 &&
                choices.Select(c=>c.Plan.target).SequenceEqual([2000000,3000000,4000000]),"base sizes, no hidden queue input");
            await Add([halo]);
            Check(photos.Count==2 && !busy,"drop blocked during comparison");
            OfferGroup(Group.Shares);
            Check(choices.Select(c=>c.Plan.motion).SequenceEqual([32,46,56]),"three allocations");
            EditChoice(1);UpdateLayout();
            Check(trialEdit==1 && Curtain.IsVisible && !PerItem.IsVisible && Draft()==new Recipe() &&
                !TrialView.IsEnabled && ApplyButton.Content.ToString().EndsWith("B"),"local editor");
            SizeBox.Text="3.217";
            await Snap("edit");
            ApplyEditor(null,null);
            Check(trialEdit==-1 && choices[1].Plan.target==3217000 && choices[0].Plan.target==3000000 && recipe.target==3000000 &&
                !MainArea.IsEnabled && Current.individual==null && !File.Exists(SettingsPath),"edit stays in trial");
            EditChoice(0);SizeBox.Text="0.499";DismissEditor(null,null);
            Check(choices[0].Plan.target==3000000 && TrialView.IsEnabled,"dismiss unchanged");
            OfferGroup(Group.Pixels);
            Check(choices.Select(c=>c.Plan.edge).SequenceEqual([1920,2560,0]),"pixel group");
            await Snap("ready");
            var run=RunTrialSet();
            Check(trialWorking && !TrialTabs.IsEnabled && !CloseTrials.IsEnabled,"busy protection");
            StopTrials();await run;
            Check(!trialWorking && choices.Count(c=>c.Result!=null)==1 && choices[0].Result?.W==1920 &&
                choices[0].Result.Frames==64,"stop after current, no extra result");
            var first=choices[0].Result;
            await RunTrialSet();
            Check(choices.All(c=>c.Result!=null && c.Error.Length==0 && !c.Result.Over) &&
                ReferenceEquals(first,choices[0].Result),"finish only remaining rows");
            Check(!Directory.Exists(folder) && !File.Exists(SettingsPath),"no trial export or preset writes");
            await ShowTrialPair(0,1);await Snap("AB");
            Check(StillA.Source is BitmapSource l && l.PixelWidth==1920 && StillB.Source is BitmapSource r && r.PixelWidth==2560 &&
                Divider.IsVisible && TrialLeft.Text.Contains("1920") && TrialRight.Text.Contains("2560"),"A B actual bitmaps");
            var h=((StackPanel)((Border)TrialRows.Children[0]).Child).Children[0] as DockPanel;
            var toggle=h.Children.OfType<Button>().Single(b=>b.Content.ToString()=="明细");
            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(choices[0].Expanded && first.GainW==960 && first.GainH==720 && first.FrameCounts.SequenceEqual([32,32]),"gain geometry and frames");
            await Snap("parts");
            choices[0].Expanded=false;DrawTrialRows();
            MoveDivider(visibleX+visibleWidth*.31);ZoomPair(3,new Point(164,191));await Snap("detail");
            Check(Math.Abs(split-.31)<.001 && zoomLevel==3 && StillA.Width==StillB.Width && StillA.Height==StillB.Height,"linked split and zoom");
            await PickSide(false,2);
            Check(trialLeft==0 && trialRight==2 && displayedRight==choices[2].Result,"A C");
            await PickSide(true,1);Check(trialLeft==1&&trialRight==2,"B C");
            await PickSide(true,2);Check(trialLeft==2&&trialRight==1 && displayedRight==choices[1].Result,"swap");
            ResetDivider();
            Width=MinWidth;Height=MinHeight;
            await ShowTrialPair(-1,2);await Snap("compact");
            Check(TrialStage.ActualWidth>350 && TrialStage.ActualHeight>265 && StillA.Source==trialOriginal &&
                TrialLeft.Text.Contains("原片") && RunTrials.ActualWidth>=150,"minimum view");
            TrialScroll.ScrollToBottom();await Snap("bottom");
            Width=1280;Height=858;
            TrialScroll.ScrollToHome();await ShowTrialPair(0,2);await Snap("large");
            Check(Current.individual==null && recipe==new Recipe() && Current.tested==null && !Directory.Exists(folder),"visual comparisons stay unsaved");
            EditChoice(1);SizeBox.Text="3.713";ApplyEditor(null,null);
            Check(choices[0].Result==first && choices[1].Result==null && choices[2].Result!=null,"one invalidation");
            EditChoice(1);Fill(choices[0].Plan);ApplyEditor(null,null);
            await RunTrialSet();
            Check(ReferenceEquals(first,choices[1].Result),"duplicate result reuses source-bound data");
            EditChoice(1);Fill(new Recipe(mode:1,target:500000,locked:4));ApplyEditor(null,null);
            await RunTrialSet();
            Check(choices[1].Result==null && choices[1].Error.Length>0 && choices[0].Result==first &&
                !Directory.Exists(folder),"strict failure isolated without an exported file");
            await Snap("partial");
            EditChoice(1);Fill(new Recipe(edge:1920,adaptive:3));ApplyEditor(null,null);
            await RunTrialSet();
            Check(choices[1].Result==null && choices[1].Error.Contains("标准缩放") && choices[0].Result==first &&
                !Directory.Exists(folder),"reject unrecognized profile only on opt-in");
            await Snap("unsupported");
            string good=trialPhoto.hash;trialPhoto.hash=new string('0',64);
            try{await Adopt(0);Check(Comparing && Current.individual==null,"changed digest rejected at adoption");}
            finally{trialPhoto.hash=good;}
            await Adopt(0);
            Check(Current.individual?.edge==1920 && Current.measured==first.Bytes && photos[1].individual==null &&
                recipe==new Recipe() && !Directory.Exists(folder) && !Comparing && choices.Length==0 && StillA.Source==null && StillB.Source==null &&
                !File.Exists(SettingsPath),"adoption stays on one photo and releases trial data");
            await Snap("applied");
            Queue.SelectedIndex=1;
            photos[1].individual=new Recipe(mode:2,locked:1);
            await BeginTrials();
            Check(!TrialTabs.Children[1].IsEnabled && !TrialTabs.Children[2].IsEnabled &&
                choices.All(c=>c.Plan.locked==1 && c.Plan.photo_q==72 && c.Plan.edge==0),"honors locks in quality mode");
            ExitTrials(null,null);
            photos[1].individual=null;
            await BeginTrials();
            choices[0].Enabled=choices[2].Enabled=false;
            await RunTrialSet();
            Check(choices[1].Result?.Parts[3]==0 && choices.Count(c=>c.Result!=null)==1,"single track and selection");
            string single=choices[1].Result.Hash;
            ExitTrials(null,null);
            Check(!Comparing && MainArea.IsEnabled && Current.individual==null && Current.tested==null &&
                !Directory.Exists(folder) && trialOriginal==null,"close without apply");
            ProcessAll(null,null);
            while(busy)await Task.Delay(100);
            Check(photos[0].bytes==first.Bytes && Digest(photos[0].result)==first.Hash && Digest(photos[1].result)==single &&
                photos[0].resultWidth==1920 && photos[1].resultWidth==photos[1].width && !OpenTrials.IsVisible,
                "trial and real outputs have identical SHA-256 for both scenes");
            Check(photos.All(OriginalMatches),"inputs verified again");
            await Snap("exported");
            report.WriteLine("PASS");
        }catch(Exception ex){report.WriteLine(ex.ToString());}
    }
}
#endif
