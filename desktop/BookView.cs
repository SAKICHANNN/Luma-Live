using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Luma;

public partial class Shell {
    RecipeBook named=new();
    RecipeBook undoBook;
    IReadOnlyList<Preset> measured=Array.Empty<Preset>();
    bool myTab,allowSave;
    int renaming=-1;
    string collectionFile;
    string CollectionSource(){
        string dir=Path.GetDirectoryName(collectionFile)!;
        foreach(var path in new[]{collectionFile,Path.Combine(dir,"recipes-044.txt"),Path.Combine(dir,"recipes-04.txt")}){
            try{
                var flags=File.GetAttributes(path);
                if((flags&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)throw new InvalidDataException();
                return path;
            }catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
        }
        return collectionFile;
    }
    Preset Chosen=>BookRows.SelectedItem as Preset;
    void BookNote(string message,bool error=false){
        BookStatus.Text=message;
        BookStatus.Foreground=error?Brushes.Firebrick:new SolidColorBrush(Color.FromRgb(49,73,120));
    }
    void OpenBook(object sender,RoutedEventArgs e){
        if(Curtain.Visibility!=Visibility.Visible||busy)return;
        EditView.Visibility=Visibility.Collapsed;BookView.Visibility=Visibility.Visible;
        ApplyButton.IsDefault=false;
        undoBook=null;allowSave=true;
        Exchange.IsExpanded=false;PasteList.Clear();BookSearch.Clear();
        named=new();measured=Array.Empty<Preset>();
        collectionFile=Path.Combine(Path.GetDirectoryName(SettingsPath),"recipes-045.txt");
        BookNote("选中方案后载入调参页，核对后再应用。关闭方案库不会改变当前设置。");
        try{
            measured=RecipeBook.Stock();
        }catch(Exception){BookNote("无法读取实测方案，仍可使用个人方案。",true);}
        try{
            named=RecipeBook.Stored(LoadBook(CollectionSource()));
        }catch(Exception){
            allowSave=false;
            BookNote("个人清单无法读取。已暂停写入，原文件保留。",true);
        }
        RefreshBook(false,Draft());
        BookSearch.Focus();
    }
    static string LoadBook(string path){
        var file=new FileInfo(path);
        if(!file.Exists)return "";
        if(file.Length>131072||file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException();
        return File.ReadAllText(path,new UTF8Encoding(false,true));
    }
    void BackToSettingsClick(object sender,RoutedEventArgs e){
        BookView.Visibility=Visibility.Collapsed;EditView.Visibility=Visibility.Visible;
        ApplyButton.IsDefault=true;
        PasteList.Clear();BookName.Clear();BookSearch.Clear();
        OpenLibrary.Focus();
    }
    void SelectBookTab(object sender,RoutedEventArgs e){
        BookSearch.Clear();
        RefreshBook(sender==PersonalTab,Draft());
    }
    void FilterPresets(object sender,TextChangedEventArgs e){
        if(BookView?.IsVisible!=true||BookRows==null)return;
        RefreshBook(myTab,Chosen?.Value);
    }
    void RefreshBook(bool personal,Recipe preferred=null){
        myTab=personal;
        ReferenceTab.Content="实测  "+measured.Count;
        PersonalTab.Content="我的  "+named.List.Count;
        PaintChoices(BookTabs,myTab?1:0);
        var set=personal?named.List:measured;
        var text=BookSearch.Text.Trim();
        var shown=set.Where(p=>(p.Name+" "+p.Fine).Contains(text,StringComparison.OrdinalIgnoreCase)).ToList();
        BookRows.ItemsSource=shown;
        BookRows.SelectedItem=shown.FirstOrDefault(p=>p.Value==preferred)??shown.FirstOrDefault();
        if(Chosen!=null)BookRows.ScrollIntoView(Chosen);
        BookEmpty.Text=shown.Count!=0?"":text.Length!=0?"未找到匹配的方案。":personal?
            (allowSave?"还没有收藏的设置。可以给当前设置起名，也可以导入已有清单。":"个人清单暂不可用。"):"实测方案暂不可用。";
        BookEmpty.Visibility=shown.Count==0?Visibility.Visible:Visibility.Collapsed;
        UndoChoice.Visibility=undoBook==null?Visibility.Collapsed:Visibility.Visible;
        JoinList.IsEnabled=allowSave;
        CopyList.IsEnabled=named.List.Count>0;
        SelectPreset(null,null);
    }
    void SelectPreset(object sender,SelectionChangedEventArgs e){
        if(BookView==null||BookView.Visibility!=Visibility.Visible)return;
        var title=renaming<0?BookName.Text:"";
        CancelRename(null,null);
        BookName.Text=title;
        Preset p=Chosen;
        BookCard.Visibility=p==null?Visibility.Collapsed:Visibility.Visible;
        TakePreset.IsEnabled=p!=null;
        if(p==null)return;
        BookTitle.Text=p.Name;
        BookBars.Children.Clear();BookBars.ColumnDefinitions.Clear();
        BookLegend.Children.Clear();
        BookLegend.Visibility=BookBars.Visibility=myTab?Visibility.Collapsed:Visibility.Visible;
        BookCaption.Text=myTab?p.Fine:p.Notice;
        ManagePreset.Visibility=myTab?Visibility.Visible:Visibility.Collapsed;
        if(myTab){
            var r=p.Value;
            string v=r.mode==2?"CRF ":"QP ≤ ";
            BookStats.Text=$"主图 {r.photo_q}  ·  增益 {r.gain_q}  ·  {v}{r.video_q}\n"+
                (r.mode==2?"按画质编码":$"视频 {r.motion}%  ·  照片中增益 {r.hdr}%")+$"  ·  {r.threads} 线程";
            string[] keys={"主图","增益图","主视频","副视频"};
            BookSource.Text=((r.adaptive&1)==1&&r.mode!=2?"自适应":"标准")+" JPEG   ·   "+
                (r.EnhanceHighlights()?"高光优化   ·   ":"")+(r.locked==0?"未锁定原码流":
                "锁定 "+string.Join("、",keys.Where((_,i)=>(r.locked&(1<<i))!=0)));
        }else{
            BookStats.Text=p.Stats;
            BookSource.Text="来自安卓同组 7 张实拍。照片和视频得分越高越好，HDR 亮度误差越低越好。";
            string[] keys={"主图","增益图","主视频","副视频"};
            string[] colors={"#325EE6","#9860E6","#0095AC","#DC6A90"};
            for(int n=0;n<4;n++){
                BookBars.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(p.Parts[n],GridUnitType.Star)});
                var bar=new Border {CornerRadius=new CornerRadius(4),Margin=new Thickness(0,0,2,0),
                    Background=(Brush)new BrushConverter().ConvertFromString(colors[n]),ToolTip=$"{keys[n]} {p.Parts[n]/1e6:0.000} MB"};
                Grid.SetColumn(bar,n);BookBars.Children.Add(bar);
                var column=new StackPanel();
                var titleLine=new TextBlock {FontSize=12,Foreground=new SolidColorBrush(Color.FromRgb(59,79,117))};
                titleLine.Inlines.Add(new System.Windows.Documents.Run("● "){Foreground=bar.Background});
                titleLine.Inlines.Add(keys[n]);
                column.Children.Add(titleLine);
                column.Children.Add(new TextBlock{FontSize=13,Text=$"{p.Parts[n]/1e6:0.000} MB",FontWeight=FontWeights.SemiBold});
                BookLegend.Children.Add(column);
            }
            AutomationProperties.SetName(BookBars,string.Join("，",keys.Select((key,i)=>$"{key} {p.Parts[i]/1e6:0.000} MB")));
        }
    }
    void CancelRename(object sender,RoutedEventArgs e){
        renaming=-1;BookName.Clear();StopRename.Visibility=Visibility.Collapsed;
        var v=Draft();
        bool valid=Recipe.FromShare(v.Share())==v;
        DraftCaption.Text=valid?"当前设置  ·  "+new Preset("",v).Mode:"请先检查调参页";
        RememberChoice.Content="保存设置";RememberChoice.IsEnabled=allowSave && valid;
    }
    void BeginRename(object sender,RoutedEventArgs e){
        if(Chosen is not Preset p||!myTab||!allowSave)return;
        renaming=named.List.ToList().IndexOf(p);
        DraftCaption.Text="重命名选中的方案";
        StopRename.Visibility=Visibility.Visible;RememberChoice.Content="确定";
        RememberChoice.IsEnabled=true;BookName.Text=p.Name;BookName.Focus();BookName.SelectAll();
    }
    // Serialize only the named collection. Serialize writers on this file and
    // re-read after locking so a second Luma window cannot overwrite a newer list.
    bool PersistBook(RecipeBook next,bool canUndo=false){
        if(!allowSave)return false;
        if(next.Text==named.Text)return true;
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(collectionFile));
            using var guard=new FileStream(collectionFile+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,
                                           FileShare.None,1,FileOptions.None);
            if(LoadBook(CollectionSource())!=named.Text){
                BookNote("另一窗口已修改清单。未保存，请重新打开方案库。",true);return false;
            }
            string tmp=collectionFile+"."+Guid.NewGuid().ToString("N");
            byte[] data=new UTF8Encoding(false,true).GetBytes(next.Text);
            using(var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                output.Write(data);output.Flush(true);
            }
            if(LoadBook(tmp)!=next.Text)throw new IOException();
            File.Move(tmp,collectionFile,true);
            undoBook=canUndo?named:null;
            named=next;return true;
        }catch(Exception){
            BookNote("清单未能保存。请检查本机空间或是否有其他窗口正在写入。",true);
            return false;
        }
    }
    void SaveNamed(object sender,RoutedEventArgs e){
        try{
            bool rename=renaming>=0;
            var value=rename?named.List[renaming].Value:Draft();
            if(!rename && named.List.Any(x=>x.Value==value)){
                string proposed=BookName.Text;
                BookSearch.Clear();RefreshBook(true,value);BeginRename(null,null);
                if(proposed.Length>0)BookName.Text=proposed;
                BookNote("已有相同设置。可以直接改名，或取消保留原名。");return;
            }
            var next=rename?named.Rename(renaming,BookName.Text):named.Remember(BookName.Text,value);
            if(!PersistBook(next))return;
            BookName.Clear();BookSearch.Clear();RefreshBook(true,value);
            BookNote(rename?"已更新名称。":"已保存到本机方案库。");
        }catch(ArgumentException err){BookNote(err.Message,true);BookName.Focus();}
    }
    void RemovePreset(object sender,RoutedEventArgs e){
        if(!myTab||Chosen is not Preset p)return;
        int index=named.List.ToList().IndexOf(p);
        if(index<0||!PersistBook(named.Remove(index),true))return;
        RefreshBook(true);BookNote("已移出「"+p.Name+"」。下一次更改清单或关闭前可撤销。");
    }
    void UndoRemoval(object sender,RoutedEventArgs e){
        if(undoBook==null||!PersistBook(undoBook))return;
        BookSearch.Clear();RefreshBook(true);BookNote("已恢复移出的方案。");
    }
    void RevealExchange(object sender,RoutedEventArgs e){
        if(Exchange?.IsExpanded!=true)return;
        Dispatcher.InvokeAsync(()=>{PasteList.Focus();Exchange.BringIntoView();});
    }
    void ImportList(object sender,RoutedEventArgs e){
        try{
            int before=named.List.Count;
            var next=named.Merge(PasteList.Text);
            if(!PersistBook(next))return;
            int added=next.List.Count-before;
            PasteList.Clear();BookSearch.Clear();
            RefreshBook(true,added>0?next.List[before].Value:null);
            BookNote(added==0?"方案已存在，清单未改动。":$"已加入 {added} 套，重复的方案已跳过。");
        }catch(ArgumentException err){BookNote(err.Message,true);PasteList.Focus();}
    }
    void CopyCodes(string value,string note){
        if(string.IsNullOrEmpty(value))return;
        try{Clipboard.SetText(value);BookNote(note);}
        catch(Exception){
            Exchange.IsExpanded=true;
            if(PasteList.Text.Length!=0 && PasteList.Text!=value){
                BookNote("剪贴板暂不可用，已保留未导入的清单。请稍后重试。",true);return;
            }
            PasteList.Text=value;PasteList.SelectAll();PasteList.Focus();
            BookNote("剪贴板暂不可用，已在清单区选中文字，可以手动复制。",true);
        }
    }
    void CopyOne(object sender,RoutedEventArgs e)=>CopyCodes(Chosen?.Value.Share(),
        Chosen?.Value.Refine()==true?"已复制精修方案，请用 Luma 0.4.5 或更新版本导入。":"已复制单条方案码。");
    void CopyNamed(object sender,RoutedEventArgs e)=>CopyCodes(named.Text,named.List.Any(p=>p.Value.Refine())?
        "已复制含精修方案的清单，请用 Luma 0.4.5 或更新版本导入。":"已复制个人清单，包含名称和参数。");
    void UseSelected(object sender,RoutedEventArgs e){
        if(Chosen is not Preset p)return;
        BackToSettingsClick(null,null);Fill(p.Value);
        EditHint.Text="已载入「"+p.Name+"」。核对参数后再应用。";
    }
}
