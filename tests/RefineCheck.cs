#if DEBUG
// Explicit isolated test entry point. Never show a Window, launch an engine, use a
// clipboard or read actual user data. Build with -p:StartupObject=Luma.RefineCheck.
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Security.Cryptography;

namespace Luma;

public static class RefineCheck {
    [STAThread] public static int Main(){
        try{Shell.VerifyRefine();return 0;}
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}

public partial class Shell {
    static void VerifyWire(Action<bool,string> check){
        const string stem="3000000,0,0,72,76,41,46,19,0,1,4,0,";
        string plain="LUMA7/"+stem+"5,0,0,0,0",rotation="LUMA7/"+stem+"7,0,5,2560,1920";
        var standard=new Recipe();
        check(standard.Share()=="LUMA4/"+stem+"1,0" && !standard.Refine(),"default wire unchanged");
        check(Recipe.FromShare(plain)==new Recipe(adaptive:5) &&
              Recipe.FromShare(rotation)==new Recipe(adaptive:7,rule:5,first:2560,second:1920),"known LUMA7 codes");
        string[] bad=[plain.Replace("LUMA7","LUMA6"),rotation.Replace("LUMA7","LUMA6"),
            "LUMA7/"+stem+"5,0","LUMA7/"+stem+"1,0,0,0,0","LUMA7/"+stem+"7,0,0,0,0",
            "LUMA7/"+stem+"5,0,0,1,0","LUMA7/"+stem+"5,0,0,0,1","LUMA7/"+stem+"5,2560,1,1,1",
            "LUMA7/"+stem+"3,0,5,2560,1920","LUMA7/"+stem+"7,0,3,100001,0",
            "LUMA7/"+stem+"5,0,0,0,+0","LUMA7/"+stem+"05,0,0,0,0","LUMA7/"+stem+"5,0,0,0,00",
            plain+",0",plain+",",plain+"X",plain.Replace("3000000","3000001"),rotation.Replace("2560","0"),
            "LUMA5/"+stem+"7,2560","LUMA4/"+stem+"5,0","LUMA7/"+stem+"5,0,0,0,2147483648",
            "LUMA7/"+stem+"5,0,0,0,٠","LUMA8/"+stem+"5,0,0,0,0",null,""];
        check(bad.All(s=>Recipe.FromShare(s)==null),"malformed flags, prefixes, fields and noncanonical numbers rejected");
        int cases=0,valid=0,sevens=0,permitted=0,blocked=0;
        foreach(int flags in Enumerable.Range(-1,10))
        foreach(int mode in Enumerable.Range(0,3))
        foreach(int mask in Enumerable.Range(0,16))
        foreach(int kind in Enumerable.Range(-1,7)){
            int edge=kind<0?2560:0,rule=Math.Max(0,kind),first=rule==0?0:rule==3?75125:2560,second=rule is 1 or 5?1920:0;
            var r=new Recipe(mode:mode,locked:mask,adaptive:flags,edge:edge,rule:rule,first:first,second:second);
            bool sized=kind!=0;
            bool allowed=mask!=15 && (!sized || (mask&3)==0) && (sized || (flags&2)==0) &&
                (flags is 0 or 1 or 2 or 3 || (flags is 5 or 7) && mode!=2 && (mask&3)!=3);
            int version=(flags&4)!=0?7:rule!=0?6:(flags&2)!=0?5:flags!=0||sized?4:3;
            string body=$"3000000,{mode},{mask},72,76,41,46,19,0,1,4,0";
            string code=$"LUMA{version}/"+body+(version==3?"":$",{flags},{edge}")+(version<6?"":$",{rule},{first},{second}");
            if((r.Valid()&&mask!=15)!=allowed || (Recipe.FromShare(code)==r)!=allowed ||
               r.Share()!=(allowed?code:""))throw new InvalidDataException("mismatch "+code);
            cases++;
            if(!allowed)continue;
            valid++;
            if(version==7)sevens++;
            bool enabled=mode!=2 && (mask&3)!=3;
            try{
                var choices=StartingPlans(r,Group.Encoding,4080);
                var expected=new[]{0,1,5}.Select(f=>r with {adaptive=(flags&2)|f});
                if(!enabled || !choices.SequenceEqual(expected) ||
                    !choices.Select(EncodingName).SequenceEqual(new[]{"标准","自适应","余量精修"}) ||
                    choices.Any(p=>!p.Valid()||Recipe.FromShare(p.Share())!=p))
                    throw new InvalidDataException("encoding trial "+code);
                permitted++;
            }catch(ArgumentException) when(!enabled){blocked++;}
            var local=r.ForFile(4080,3064);
            var wire=JsonSerializer.Deserialize<Recipe>(r.EngineJson(4080,3064));
            if(local!=wire || local.rule!=0 || local.first!=0 || local.second!=0 ||
               local.Refine()!=r.Refine() || !local.Valid())throw new InvalidDataException("engine "+code);
        }
        check(cases==3360 && valid>0 && sevens>0,$"wire matrix {cases}, accepted {valid}, LUMA7 {sevens}");
        check(permitted>0&&blocked>0&&permitted+blocked==valid,$"encoding comparison enabled {permitted}, blocked {blocked}");
        var full=new Recipe(adaptive:7,rule:3,first:100000);
        var reduced=full with {first=75125};
        check(full.ForFile(4080,3064)==new Recipe(adaptive:5) &&
              reduced.ForFile(4080,3064)==new Recipe(adaptive:7,edge:3064),"no-op scaling clears HDR only");
        var plainPlan=standard.Initial(10000000,[4200000,800000,3700000,1200000]);
        var refinedPlan=(standard with {adaptive=5}).Initial(10000000,[4200000,800000,3700000,1200000]);
        check(plainPlan.Values.SequenceEqual(refinedPlan.Values)&&plainPlan.Budget==refinedPlan.Budget,
              "unchanged initial video and photo allocations");
        var pixels=StartingPlans(new Recipe(adaptive:7,edge:2288),Group.Pixels,4080);
        check(pixels.All(o=>o.Refine()&&o.Valid()) && pixels[^1]==new Recipe(adaptive:5) &&
              pixels.Take(2).All(o=>o.EnhanceHighlights()),"pixel trial drops only HDR at original size");
        check(StartingPlans(reduced,Group.Size,4080).Concat(StartingPlans(reduced,Group.Shares,4080))
              .All(r=>r.adaptive==7&&r.Valid()),"target and share trials preserve flags");
    }

    void VerifyEncodingTrial(Action<bool,string> check,string root){
        // No modal confirmations, no JPEG/engine invocation. Use in-memory swatches
        // as the two already displayed preview buffers, plus a synthetic hash fixture.
        var tab=(Button)TrialTabs.Children[3];
        trialBase=new Recipe(mode:2);
        OfferGroup(Group.Size);
        check(!tab.IsEnabled&&tab.ToolTip.ToString().Contains("按画质"),"comparison disabled for fixed quality");
        trialBase=new Recipe(locked:3);
        OfferGroup(Group.Size);
        check(!tab.IsEnabled&&tab.ToolTip.ToString().Contains("解锁"),"comparison disabled for both image locks");
        trialBase=new Recipe(locked:2,adaptive:0);
        OfferGroup(Group.Size);
        check(tab.IsEnabled&&!(TrialTabs.Children[2] as Button).IsEnabled,"single image unlock permits comparison but not resizing");
        trialBase=new Recipe(adaptive:2,rule:5,first:2560,second:1920);
        var p=trialPhoto;
        p.individual=trialBase;
        Destination.Text="合成检查";
        Say("合成检查");
        TrialName.Text="合成测试 · 未执行实际压缩 · 窄窗口长文件名检查";
        static BitmapSource Swatch(byte offset){
            var samples=new byte[256*192*3];
            for(int i=0;i<256*192;i++){
                samples[i*3]=(byte)(110+offset+i/512);
                samples[i*3+1]=(byte)(148+i%256/5);
                samples[i*3+2]=(byte)(200+i%256/6);
            }
            var bitmap=BitmapSource.Create(256,192,96,96,PixelFormats.Rgb24,null,samples,768);
            bitmap.Freeze();return bitmap;
        }
        trialOriginal=Swatch(0);
        SelectTrialGroup(tab,null);
        check(trialGroup==Group.Encoding&&choices.Select(c=>c.Plan.adaptive).SequenceEqual(new[]{2,3,7})&&
            TrialHint.Text.Contains("可能不触发")&&TrialHint.Text.Contains("试算"),"fourth tab A standard B adaptive C conditional refinement");
        choices[0].Enabled=false;RestartTrials(null,null);
        check(choices.All(c=>c.Enabled&&!c.Custom&&c.Result==null)&&choices[2].Plan.adaptive==7,"reset three encoding rows");
        void Layout(int w,int h){
            Surface.Measure(new Size(w,h));Surface.Arrange(new Rect(0,0,w,h));Surface.UpdateLayout();
        }
        Layout(900,612);
        check(TrialTabs.Children.Cast<Button>().All(t=>t.ActualWidth>=70)&&TrialName.ActualWidth>70&&
            TrialStage.ActualWidth>390&&TrialScroll.ActualWidth>300,"narrow client area fits tabs and stage");
        Capture("encoding-narrow.png");
        EditChoice(0);
        check(Draft()==trialBase,"trial editor reads standard with highlights");
        var revised=trialBase with {target=3500000};
        Fill(revised);ApplyEditor(null,null);
        check(choices[0].Custom&&choices[0].Plan==revised&&choices[1].Plan.target==3000000&&
            choices[2].Plan.target==3000000&&p.individual==trialBase,"customization stays isolated");
        // OfferGroup is the same path used after accepting the normal reset prompt.
        OfferGroup(Group.Encoding);
        for(int i=0;i<3;i++)choices[i].Result=new Outcome(2860000,[1100000,380000,960000,420000],[56,56],
            256,192,128,96,80,76,false,[],"synthetic-"+i);
        DrawTrialRows();
        StillA.Source=Swatch(22);displayedLeft=choices[1].Result;
        StillB.Source=Swatch(38);displayedRight=choices[2].Result;
        ShowTrialPair(1,2).GetAwaiter().GetResult();
        check(trialLeft==1&&trialRight==2&&TrialRight.Text.Contains("方案 C")&&Divider.Visibility==Visibility.Visible&&
            PickRight.Children.Count==4&&PickRight.Children.Cast<Button>().All(b=>b.IsEnabled),"B/C pair and side pickers");
        PickSide(true,2).GetAwaiter().GetResult();
        check(trialLeft==2&&trialRight==1&&TrialRight.Text.Contains("方案 B"),"swap comparison sides");
        Layout(1120,756);
        Capture("encoding-pair.png");
        p.path=Path.Combine(root,"synthetic.bin");
        byte[] data=new byte[p.size];data[^1]=1;
        File.WriteAllBytes(p.path,data);
        beforeImage=trialOriginal;
        void WaitAdopt(){
            var frame=new DispatcherFrame();
            var previous=SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher));
            async void Execute(){
                try{await Adopt(2);}
                finally{frame.Continue=false;}
            }
            try{Dispatcher.BeginInvoke(Execute);Dispatcher.PushFrame(frame);}
            finally{SynchronizationContext.SetSynchronizationContext(previous);}
        }
        WaitAdopt();
        check(Comparing&&p.individual==trialBase&&p.tested==null&&TrialStatus.Text.Contains("已变化"),
            "failed source recheck cannot apply a trial");
        p.hash=Convert.ToHexString(SHA256.HashData(data));
        var expected=choices[2].Plan;
        WaitAdopt();
        check(!Comparing&&p.individual==expected&&p.tested==expected&&p.measured==2860000&&
            p.result==""&&photos[1].individual==null&&recipe==new Recipe(adaptive:5)&&
            SHA256.HashData(File.ReadAllBytes(p.path)).SequenceEqual(SHA256.HashData(data)),
            "adopt C only for current item after real digest check, source bytes unchanged");
    }

    internal static void VerifyRefine(){
        string root=Path.GetFullPath(".build/ui-check");
        if(Directory.Exists(Path.GetFullPath(".build"))||SettingsPath!=Path.Combine(root,"presets-045.json"))
            throw new InvalidOperationException("Use an empty directory and Debug settings");
        Directory.CreateDirectory(root);
        int counter=0;
        void Check(bool ok,string label){
            if(!ok)throw new InvalidDataException(label);
            Console.WriteLine($"{++counter}. {label}");
        }
        VerifyWire(Check);
        string previous=Path.Combine(root,"presets-044.json"),book=Path.Combine(root,"recipes-044.txt");
        string oldBook=Path.Combine(root,"recipes-04.txt"),oldSettings=Path.Combine(root,"presets-04.json");
        var legacy=new Recipe(target:2869000,adaptive:3,rule:5,first:2560,second:1920);
        var refine=new Recipe(adaptive:5);
        var both=new Recipe(adaptive:7,rule:5,first:2560,second:1920);
        var slots044=JsonSerializer.Serialize(new Recipe[]{legacy,new Recipe(),null});
        var text044="旧的自定方案\t"+legacy.Share();
        File.WriteAllText(oldSettings,JsonSerializer.Serialize(new Recipe[]{new Recipe(),null,null}));
        File.WriteAllText(previous,slots044);
        File.WriteAllText(oldBook,"旧方案\t"+new Recipe().Share());
        File.WriteAllText(book,text044);
        var ui=new Shell();
        Check(ui.recipe==legacy&&ui.slots[0]==new Recipe()&&ui.slots[1]==null&&!File.Exists(SettingsPath),
              "044 settings take priority, no write on load");
        ui.Edit(null,null);
        ui.ResetEditor(null,null);
        Check(ui.Draft()==new Recipe()&&ui.RefineJpeg.IsEnabled&&ui.RefineJpeg.IsChecked!=true,
              "reset leaves refinement opt-in");
        ui.RefineJpeg.IsChecked=true;
        Check(ui.Draft()==refine&&ui.ShareNote.Text.Contains("LUMA7")&&ui.ApplyButton.IsEnabled,
              "original-size option, export hint");
        ui.AutoJpeg.IsChecked=false;
        Check(!ui.RefineJpeg.IsEnabled&&ui.RefineJpeg.IsChecked==false&&ui.Draft().adaptive==0&&
              ui.RefineNote.Text.Contains("自适应"),"disable adaptive JPEG");
        ui.AutoJpeg.IsChecked=true;
        Check(ui.Draft()==new Recipe(),"does not silently re-enable");
        ui.Fill(both);
        ui.ResizeImage.IsChecked=false;
        Check(ui.Draft()==refine&&!ui.EnhanceHdr.IsChecked.Value,"return to full size retains refinement");
        ui.Fill(both);
        ui.PhotoLock.IsChecked=true;
        Check(ui.Draft()==(refine with {locked=1})&&ui.RefineJpeg.IsEnabled,"one photo lock clears resizing, preserves refinement");
        ui.GainLock.IsChecked=true;
        Check(ui.Draft()==new Recipe(locked:3)&&!ui.RefineJpeg.IsEnabled&&ui.RefineNote.Text.Contains("锁定"),
              "both photo locks disable refinement");
        ui.Fill(both);
        ui.AutoJpeg.IsChecked=false;
        Check(ui.Draft()==(both with {adaptive=2})&&ui.EnhanceHdr.IsChecked==true,"independent HDR retained");
        ui.Fill(both);
        ui.PickMode(ui.Goals.Children[2],null);
        Check(ui.Draft().adaptive==3 && ui.Draft().mode==2 && !ui.RefineJpeg.IsEnabled &&
              ui.RefineNote.Text.Contains("按画质"),"quality mode clears only refinement");
        ui.PickMode(ui.Goals.Children[1],null);
        Check(ui.Draft().adaptive==3&&ui.RefineJpeg.IsEnabled,"strict size supports explicit opt-in");
        ui.RefineJpeg.IsChecked=true;
        Check(ui.Draft()==(both with {mode=1}),"strict size LUMA7");
        ui.SharedText.Text=both.Share().Replace("LUMA7","LUMA6");
        ui.ReadSettings(null,null);
        Check(ui.Draft()==(both with {mode=1})&&ui.SharedText.Text!=""&&ui.EditHint.Text.Contains("LUMA7"),
              "invalid import preserves setup and typed code");
        ui.SharedText.Text=both.Share();ui.ReadSettings(null,null);
        Check(ui.Draft()==both&&ui.SharedText.Text==""&&ui.recipe==legacy,"validated import changes only draft");
        ui.Slot(ui.SaveB,null);
        Check(ReadChoices().SequenceEqual(new Recipe[]{legacy,new Recipe(),both})&&File.ReadAllText(previous)==slots044,
              "new slots never mutate 044");
        ui.OpenBook(null,null);
        Check(ui.named.Text==text044&&ui.allowSave&&!File.Exists(ui.collectionFile)&&ui.measured.Count==15,
              "044 library and built-in recipes loaded, no migration write");
        ui.PasteList.Text="余量精修\t"+refine.Share()+"\n精修加高光\t"+both.Share();
        ui.ImportList(null,null);
        string written=File.ReadAllText(ui.collectionFile);
        Check(ui.collectionFile==Path.Combine(root,"recipes-045.txt")&&ui.named.List.Count==3&&
              RecipeBook.Stored(written).Text==written&&File.ReadAllText(book)==text044,"new library isolated");
        ui.RefreshBook(true,refine);
        Check(ui.Chosen.Value==refine&&ui.BookCaption.Text.Contains("余量精修")&&!ui.BookSource.Text.Contains("高光优化"),
              "recipe library separates refinement and highlights");
        ui.PasteList.Text="拒绝\t"+refine.Share().Replace("5,0,0,0,0","4,0,0,0,0");
        ui.ImportList(null,null);
        Check(ui.PasteList.Text!=""&&File.ReadAllText(ui.collectionFile)==written,"malformed list left intact");
        ui.BackToSettingsClick(null,null);
        ui.Fill(refine);ui.ApplyEditor(null,null);
        Check(ui.recipe==refine&&ui.Hint.Text.Contains("余量精修")&&!ui.Hint.Text.Contains("高光优化"),
              "applied hint avoids a false HDR claim");
        var again=new Shell();
        Check(again.recipe==refine&&again.slots[1]==both,"new settings and quick slots survive reload");
        again.Edit(null,null);again.OpenBook(null,null);
        Check(again.named.Text==written,"new library survives reload");
        again.BackToSettingsClick(null,null);again.DismissEditor(null,null);
        for(int i=0;i<2;i++){
            var file=new Photo(Path.Combine(root,$"absent-{i}.jpg")){
                hash="mock",width=4080,height=3064,profile=false,videos=2,size=10000000,
                sizes=[4200000,800000,3700000,1200000]
            };
            ui.photos.Add(file);ui.Queue.Items.Add(file);
        }
        ui.Queue.SelectedIndex=0;
        ui.Edit(null,null);
        ui.Fill(both with {adaptive=5});
        Check(ui.BatchEstimate.Text.Contains("需留意 0")&&!ui.RulePreview.Text.Contains("高光"),
              "preflight does not request an HDR profile for flag 5");
        ui.Fill(both);
        Check(ui.BatchEstimate.Text.Contains("需留意 2")&&ui.RulePreview.Text.Contains("不匹配"),
              "preflight checks the HDR profile for flag 7");
        ui.DismissEditor(null,null);
        ui.trialPhoto=ui.Current;ui.trialBase=both with {rule=3,first=100000,second=0};
        ui.TrialView.Visibility=Visibility.Visible;
        ui.OfferGroup(Group.Pixels);
        Check(ui.choices.Length==3&&ui.choices[2].Plan==ui.trialBase&&ui.choices[2].Plan.ForFile(4080,3064)==refine&&
              ui.choices.Take(2).All(c=>c.Plan.adaptive==7&&c.Plan.edge>0),"trial cards preserve original intent and clear no-op HDR");
        ui.EditChoice(0);ui.Fill(refine);ui.ApplyEditor(null,null);
        Check(ui.choices[0].Plan==refine&&ui.choices[0].Custom&&ui.recipe==refine&&ui.Current.individual==null,
              "editing a comparison updates only its own card");
        ui.VerifyEncodingTrial(Check,root);
        var visual=new Shell();
        visual.Destination.Text="合成检查";
        visual.Edit(null,null);
        void Render(string name,int w,int h,Recipe option){
            visual.Fill(option);
            visual.Surface.Measure(new Size(w,h));visual.Surface.Arrange(new Rect(0,0,w,h));visual.Surface.UpdateLayout();
            Check(visual.RefineJpeg.ActualWidth>220&&visual.RefineNote.ActualHeight>=18&&
                  visual.RefineNote.ActualWidth>220,name+" has measured controls");
            visual.Capture(name+".png");
        }
        Render("default",925,660,new Recipe());
        Render("refine",1120,756,refine);
        Render("both",1120,756,both);
        const string broken="bad";
        File.WriteAllText(SettingsPath,broken);File.WriteAllText(again.collectionFile,broken);
        var damaged=new Shell();
        damaged.Edit(null,null);damaged.OpenBook(null,null);
        Check(!damaged.allowSave&&!damaged.Persist(0,refine,out _)&&File.ReadAllText(SettingsPath)==broken&&
              File.ReadAllText(again.collectionFile)==broken,"damaged current settings do not fall back or overwrite");
        Check(File.ReadAllText(previous)==slots044&&File.ReadAllText(book)==text044,
              "legacy files unchanged after all operations");
        Check(new[]{ui,again,damaged,visual}.All(x=>!x.IsVisible&&PresentationSource.FromVisual(x)==null),
              "no window or presentation source created");
        Console.WriteLine("PASS "+counter);
    }
}
#endif
