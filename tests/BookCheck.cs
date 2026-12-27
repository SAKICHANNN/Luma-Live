#if DEBUG
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace Luma;

public partial class Shell {
    // Run from an empty test directory containing only the generated fixture and binaries.
    async Task CheckBook(){
        const string seed="exchange-java.txt";
        if(!File.Exists(seed)||Directory.Exists(Path.GetDirectoryName(SettingsPath)))return;
        using var report=new StreamWriter(File.Open("book-check.txt",FileMode.CreateNew));
        void Require(bool success,string name){
            if(!success)throw new Exception(name+"   "+BookStatus.Text);
            report.WriteLine(name);
        }
        async Task Snap(string name){
            UpdateLayout();await Task.Delay(240);
            Capture(name+".png");
        }
        try{
            if(File.Exists("3MB.txt")){
                var sample=LoadBook("3MB.txt").TrimEnd();
                var bundle=RecipeBook.Stored(sample);
                Require(bundle.List.Count==7 && bundle.Merge(sample).Text==sample,"Seven portable 3 MB settings");
                var specs=new[]{new Recipe(),new Recipe(motion:32,hdr:18),new Recipe(motion:56,hdr:22),
                    new Recipe(edge:2560),new Recipe(edge:2560,adaptive:3),
                    new Recipe(edge:1920),new Recipe(edge:1920,adaptive:3)};
                Require(bundle.List.Select(p=>p.Value).SequenceEqual(specs),"Seven exact settings");
            }
            string fixture=LoadBook(seed);
            var all=RecipeBook.Stored(fixture);
            Require(all.List.Count==128 && all.List[15].Value.adaptive==0 &&
              all.List[15].Name=="夜色 🌙","Java fixtures and legacy recipe");
            Require(all.Merge(fixture.Replace("\n","\r\n")).Text==fixture,"Duplicate CRLF input");
            var choice=new Recipe(target:1230000);
            void Refuse(Action act){
                try{act();throw new Exception("Invalid import accepted");}catch(ArgumentException){}
            }
            Refuse(()=>all.Remember("too many",choice));
            foreach(var label in new[]{"\u202e","a\uffff","x\ny","\t"," ","\ud800",new string('x',33)})
                Refuse(()=>all.Rename(1,label));
            Require(all.Text==fixture,"Rejected malformed and overflow, unchanged");
            var original=recipe;
            Edit(null,null);
            SizeBox.Text="2.75";
            var draft=Draft();
            OpenBook(null,null);
            Require(BookView.IsVisible && !EditView.IsVisible && allowSave && !myTab && measured.Count==15 &&
                named.List.Count==0 && BookRows.Items.Count==15 && Chosen.Value==new Recipe(),"Measured library opens");
            foreach(Preset p in measured){
                BookRows.SelectedItem=p;
                Require(p.Parts.Sum()>0 && BookBars.Children.Count==4 && BookLegend.Children.Count==4 && BookTitle.Text==p.Name && p.Stats.Contains("SSIM"),p.Name);
            }
            BookRows.SelectedIndex=0;BookRows.ScrollIntoView(Chosen);
            await Snap("catalog");
            BookSearch.Text="592";
            Require(BookRows.Items.Count==1 && Chosen.Value.target==2592000 && Chosen.Value.mode==1,"Find by target");
            UseSelected(null,null);
            Require(Draft().target==2592000 && recipe==original && EditView.IsVisible && ApplyButton.IsDefault,"Load only to draft");
            OpenBook(null,null);
            BookName.Text="随拍 🎨";SaveNamed(null,null);
            Require(myTab && named.List.Count==1 && Chosen.Name=="随拍 🎨" && Chosen.Value==Draft(),"Save to private library");
            string prior=LoadBook(collectionFile);
            SaveNamed(null,null);
            Require(renaming==0 && named.List.Count==1,"Duplicate selects rename");
            BookName.Text="自驾 · 每张 2.592";SaveNamed(null,null);
            Require(named.List.Count==1 && Chosen.Name=="自驾 · 每张 2.592" && renaming<0,"Rename");
            prior=LoadBook(collectionFile);
            RemovePreset(null,null);
            Require(Chosen==null && named.List.Count==0 && undoBook!=null && LoadBook(collectionFile)=="","Remove");
            UndoRemoval(null,null);
            Require(LoadBook(collectionFile)==prior && undoBook==null,"Undo");
            Exchange.IsExpanded=true;
            string bad=choice.Share()+"\r\nLUMA4/33";
            PasteList.Text=bad; ImportList(null,null);
            Require(LoadBook(collectionFile)==prior && PasteList.Text==bad && BookStatus.Text.Contains("第 2 行"),"Atomic reject and retain draft");
            Width=MinWidth;Height=MinHeight;
            await Snap("small");
            BackToSettingsClick(null,null);DismissEditor(null,null);
            Require(recipe==original && !File.Exists(SettingsPath),"Dismiss unchanged");
            Edit(null,null);OpenBook(null,null);SelectBookTab(PersonalTab,null);
            Require(named.List.Single().Name=="自驾 · 每张 2.592","Reopen");
            RemovePreset(null,null);
            PasteList.Text=fixture;ImportList(null,null);
            Require(named.Text==fixture && LoadBook(collectionFile)==fixture && undoBook==null,"128 Java plans saved byte-for-byte");
            for(int i=0;i<128;i++){
                BookRows.SelectedIndex=i;
                UseSelected(null,null);
                if(Draft()!=all.List[i].Value)throw new Exception($"Round-trip {i} {Draft()} != {all.List[i].Value}");
                OpenBook(null,null);SelectBookTab(PersonalTab,null);
            }
            Require(named.Text==fixture,"128 recipes survive actual editor fields");
            BookRows.SelectedIndex=22;BeginRename(null,null);BookName.Text="Windows · 夜景 🎥";SaveNamed(null,null);
            Require(Chosen.Name=="Windows · 夜景 🎥","Modify fixture");
            await Snap("personal");
            File.Copy(collectionFile,"exchange-win.txt",false);
            var newer=named.Rename(22,"来自另一个窗口");
            File.WriteAllText(collectionFile,newer.Text,new UTF8Encoding(false,true));
            RemovePreset(null,null);
            Require(LoadBook(collectionFile)==newer.Text && BookStatus.Text.Contains("另一窗口"),"Stale writer blocked");
            BackToSettingsClick(null,null);
            File.WriteAllText(collectionFile,"damaged",new UTF8Encoding(false,true));
            OpenBook(null,null);
            Require(!allowSave && !JoinList.IsEnabled && !RememberChoice.IsEnabled &&
                measured.Count==15 && LoadBook(collectionFile)=="damaged","Unreadable private list preserved");
            BackToSettingsClick(null,null);Fill(draft);OpenBook(null,null);BackToSettingsClick(null,null);
            Require(Draft()==draft && recipe==original,"Back preserves unapplied settings");
            report.WriteLine("PASS");
        }catch(Exception e){report.WriteLine(e.ToString());}
    }
}
#endif
