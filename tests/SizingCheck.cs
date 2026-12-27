#if DEBUG
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace Luma;
public partial class Shell {
    // Only the two bundled synthetic fixtures are eligible. All writes go to
    // a new private working directory. This method is absent from Release.
    async Task CheckSizing(string root,string inputs){
        root=Path.GetFullPath(root);
        if(!Directory.Exists(root)||Directory.EnumerateFileSystemEntries(root).Any() ||
           Directory.Exists(Path.GetDirectoryName(SettingsPath)))return;
        using var report=new StreamWriter(File.Open(Path.Combine(root,"size-check.txt"),FileMode.CreateNew)){AutoFlush=true};
        string Digest(string path){
            using var f=File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(f)).ToLowerInvariant();
        }
        void Check(bool ok,string message){
            if(!ok)throw new InvalidDataException(message+" | "+Status.Text+" | "+EditHint.Text+" | "+string.Join(" | ",photos.Select(p=>p.measurement+p.error)));
            report.WriteLine(message);
        }
        async Task Snap(string name,FrameworkElement target=null){
            UpdateLayout();
            if(target!=null){target.BringIntoView();await Task.Delay(240);UpdateLayout();}
            await Task.Delay(340);
            Capture(Path.Combine(root,name+".png"));
        }
        void Choose(int mode)=>PickRule(SizeOptions.Children.Cast<Button>().Single(x=>(string)x.Tag==mode.ToString()),null);
        async Task Idle(){
            DateTime limit=DateTime.UtcNow.AddMinutes(12);
            while(busy && DateTime.UtcNow<limit)await Task.Delay(200);
            Check(!busy,"operation settled");
        }
        try{
            string tide=Path.Combine(inputs,"Luma-Tide-Dual.jpg"),halo=Path.Combine(inputs,"Luma-Halo-Single.jpg");
            const string tideHash="0a54ec062b3bcda03263ffacb5a85722d0e814178cbf5ff247cd22994a0ee33b";
            const string haloHash="4cf62e2570bf82471f8b2c0c3df97b33cce5d99897db8208996c32d365d73306";
            Check(Digest(tide)==tideHash && Digest(halo)==haloHash,"synthetic hashes");
            string config=Path.GetDirectoryName(SettingsPath);
            Directory.CreateDirectory(config);
            var older=new Recipe(target:2876000,edge:2050,adaptive:3);
            string prefs=Path.Combine(config,"presets-04.json"),book=Path.Combine(config,"recipes-04.txt");
            File.WriteAllText(prefs,JsonSerializer.Serialize(new Recipe[]{older,null,new Recipe()}));
            File.WriteAllText(book,"原有方案\t"+older.Share());
            string a=Digest(prefs),b=Digest(book);
            LoadChoices();Check(recipe==older && slots[0]==null && slots[1]==new Recipe(),"read legacy settings");
            recipe=new Recipe();
            folder=Path.Combine(root,"exports");Destination.Text="本次测试目录  ·  只处理合成样本";
            await Add([tide,halo]);
            Check(photos.Count==2 && Current.videos==2 && Current.width==3072 && Current.height==2304,"input metadata");
            Edit(null,null);
            UpdateLayout();
            Check(InitialPlan.IsVisible && InitialParts.Children.Count==4 && InitialBars.Children.Count==4,"visible initial allocation");
            await Snap("allocation",InitialPlan);
            ResizeImage.IsChecked=true;
            EdgeBox.Text="1987";
            Choose(3);RuleFirst.Text="75,125";
            var scaled=Draft();
            Check(scaled.rule==3 && scaled.first==75125 && scaled.ForFile(3072,2304).edge==2306 &&
                RulePreview.Text.Contains("2306 × 1730"),"fractional comma scale");
            RuleFirst.Text="100.001";Check(!ApplyButton.IsEnabled && !Draft().Valid(),"reject overscale");
            RuleFirst.Text="10";
            Check(ApplyButton.IsEnabled && RulePreview.Text.Contains("跳过"),"infeasible notice");
            RuleFirst.Text="75.125";Choose(2);RuleFirst.Text="1535";
            Check(Draft().rule==2 && Draft().first==1535 && Draft().second==0,"short side limit");
            Choose(4);RuleFirst.Text="3.975";
            Check(Draft().rule==4 && Draft().first==3975 && Draft().second==0,"area limit");
            Choose(1);RuleFirst.Text="2500";RuleSecond.Text="1750";
            Check(Draft().rule==1 && Draft().EdgeFor(2304,3072)==1750,"fixed axes");
            RuleAuto.IsChecked=true;
            var paired=Draft();int limit=paired.EdgeFor(3072,2304);
            Check(paired.rule==5 && paired.first==2500 && paired.second==1750 && limit==paired.EdgeFor(2304,3072) &&
                limit==2334 && Recipe.FromShare(paired.Share())==paired,"rotating bounds");
            Choose(0);Check(Draft().edge==1987,"retain long edge draft");
            Choose(3);Check(Draft()==scaled,"retain percent draft");
            Choose(1);Check(Draft()==paired,"retain paired draft");
            EnhanceHdr.IsChecked=true;
            Check(Draft().adaptive==3 && Draft().ForFile(1280,960).adaptive==1,"no-op HDR");
            Check(photos.All(x=>x.profile==false) && RulePreview.Text.Contains("不匹配") &&
                BatchEstimate.Text.Contains("需留意 2"),"warn on incompatible highlights");
            await Snap("mismatch",RulePreview);
            EnhanceHdr.IsChecked=false;
            Check(BatchEstimate.Text.Contains("缩图 2"),"batch forecast for both");
            await Snap("bounds",RulePreview);
            Width=MinWidth;Height=MinHeight;
            await Snap("narrow",RulePreview);
            Width=1120;Height=756;
            PhotoLock.IsChecked=true;
            Check(!Draft().Resizing() && Draft().adaptive==1 && !ResizeImage.IsChecked.Value,"locks reset resizing");
            PhotoLock.IsChecked=false;
            Fill(paired);OpenBook(null,null);
            Check(allowSave && named.List.Count==1 && named.List[0].Value==older,"read old library");
            BookName.Text="横竖同批";SaveNamed(null,null);
            Check(named.List.Count==2 && Chosen.Value==paired && RecipeBook.Stored(LoadBook(collectionFile)).List.Count==2,"new LUMA6 and old in library");
            UseSelected(null,null);
            Check(Draft()==paired && RuleAuto.IsChecked==true,"book restores orientation choice");
            ApplyEditor(null,null);
            recipe=new Recipe();LoadChoices();
            Check(recipe==paired && Digest(prefs)==a && Digest(book)==b,"new settings restored, prior data intact");
            await BeginTrials();OfferGroup(Group.Pixels);
            Check(Comparing && choices.Length==3 && choices.Count(x=>x.Plan==paired)==1,"dynamic plan retained in pixel trials");
            foreach(int kind in new[]{1,2,3,4,5}){
                int bound=kind==3?100000:kind==4?13000:4096;
                var original=paired with {adaptive=3,rule=kind,first=bound,second=kind is 1 or 5?3072:0};
                trialBase=original;
                OfferGroup(Group.Pixels);
                Check(choices.Length==3 && choices[2].Plan==original &&
                    choices.Take(2).All(c=>c.Plan.adaptive==3 && c.Plan.edge>0 && c.Plan.Share().StartsWith("LUMA5/")) &&
                    choices[2].Plan.ForFile(3072,2304).adaptive==1 && choices[2].Plan.Share().StartsWith("LUMA6/"),
                    "no-op dynamic rule retains highlight preference for pixel alternatives "+kind);
            }
            ExitTrials(null,null);
            for(int mode=0;mode<=2;mode++)for(int k=-1;k<=1;k++){
                var r=new Recipe(mode:mode);
                Check(NoReduction(r,2999872+k,false)==(mode!=2&&k<=0) && !NoReduction(r,2999872+k,true),
                    "no reduction threshold mode "+mode+" offset "+k);
            }
            Queue.SelectedIndex=1;
            Edit(null,null);PerItem.IsChecked=true;Fill(scaled);
            ApplyEditor(null,null);
            Check(photos[1].individual==scaled && photos[0].individual==null && recipe==paired,"per-photo exception");
            TrialAll(null,null);await Idle();
            int[] measuredBytes=photos.Select(x=>x.measured).ToArray();
            Check(!Directory.Exists(folder) && measuredBytes.All(x=>x>0) && photos[0].tested==paired && photos[1].tested==scaled,"batch dry run");
            await Snap("measured");
            ProcessAll(null,null);await Idle();
            Check(photos.All(x=>x.error=="" && File.Exists(x.result) && new FileInfo(x.result).Length==x.bytes) &&
                measuredBytes.SequenceEqual(photos.Select(x=>x.bytes)),"exports match measured sizes");
            Check(photos[0].resultWidth==2334 && photos[0].resultHeight==1750 &&
                photos[1].resultWidth==2306 && photos[1].resultHeight==1730,"applied different pixel rules");
            Check(Digest(tide)==tideHash && Digest(halo)==haloHash && Digest(prefs)==a && Digest(book)==b,"no changes to sources or legacy settings");
            Destination.Text="本次测试目录  ·  只处理合成样本";await Snap("exported");
            report.WriteLine("PASS");
        }catch(Exception ex){
            report.WriteLine(ex.ToString());
            await Snap("issue");
        }
    }
}
#endif
