using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Luma;

public partial class Shell {
    public partial record Recipe(int target=3000000, int mode=0, int locked=0,
        int photo_q=72, int gain_q=76, int video_q=41, int motion=46, int hdr=19,
        int main=0, int speed=1, int threads=4, int ratio=0, int adaptive=1, int edge=0,
        [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] int rule=0,
        [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] int first=0,
        [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] int second=0) {
        public int Limit(int bytes)=>ratio==0 || mode==2?target:(int)((long)bytes*ratio/100);
        // Methods keep these derived flags out of the engine JSON and saved settings.
        public bool EnhanceHighlights()=>(adaptive&2)!=0;
        public bool Refine()=>(adaptive&4)!=0;
        public bool CanCompareEncoding()=>mode is 0 or 1 && (locked&3)!=3;
        public bool CanRefine()=>CanCompareEncoding() && (adaptive&1)!=0;
        public string Share(){
            if(!Valid() || locked==15 || target%1000!=0)return "";
            var body=string.Join(",",new[]{target,mode,locked,photo_q,gain_q,video_q,motion,hdr,main,speed,threads,ratio});
            if(Refine() || rule!=0)return $"LUMA{(Refine()?7:6)}/{body},{adaptive},{edge},{rule},{first},{second}";
            if(adaptive==0 && edge==0)return "LUMA3/"+body;
            return (EnhanceHighlights()?"LUMA5/":"LUMA4/")+$"{body},{adaptive},{edge}";
        }
        public static Recipe FromShare(string code){
            if(code==null)return null;
            string s=code.Trim();
            bool old=s.StartsWith("LUMA3/",StringComparison.Ordinal);
            bool sized=s.StartsWith("LUMA6/",StringComparison.Ordinal)||s.StartsWith("LUMA7/",StringComparison.Ordinal);
            if(s.Length>100 || (!old && !sized && !s.StartsWith("LUMA4/",StringComparison.Ordinal)
                                  && !s.StartsWith("LUMA5/",StringComparison.Ordinal)))return null;
            var parts=s[6..].Split(',');
            if(parts.Length!=(old?12:sized?17:14))return null;
            var v=new int[parts.Length];
            for(int i=0;i<v.Length;i++)if(!int.TryParse(parts[i],NumberStyles.None,CultureInfo.InvariantCulture,out v[i]))return null;
            var r=new Recipe(v[0],v[1],v[2],v[3],v[4],v[5],v[6],v[7],v[8],v[9],v[10],v[11],old?0:v[12],old?0:v[13],sized?v[14]:0,sized?v[15]:0,sized?v[16]:0);
            return r.Valid() && r.locked!=15 && r.target%1000==0 && r.Share()==s?r:null;
        }
        public bool Valid()=>target is >=500000 and <=64000000 && mode is >=0 and <=2 &&
            locked is >=0 and <=15 && photo_q is >=40 and <=100 && gain_q is >=40 and <=100 &&
            video_q is >=12 and <=51 && motion is >=10 and <=90 && hdr is >=5 and <=60 &&
            (main==0 || main is >=10 and <=95) && speed is >=0 and <=2 && threads is >=1 and <=8 &&
            (ratio==0 || ratio is >=5 and <=95) &&
            (adaptive is >=0 and <=3 || adaptive is 5 or 7 && CanRefine()) && SizeValid();
    }
    Recipe recipe=new();
    Recipe Effective=>Current?.individual??recipe;
    Recipe[] slots=new Recipe[2];
    int editMode,editSpeed;
    bool filling;
    static string SettingsPath {
        get {
            #if DEBUG
            return Path.GetFullPath(".build/ui-check/presets-045.json");
            #else
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Luma","presets-045.json");
            #endif
        }
    }
    public static int ParseMB(string text){
        var s=text.Trim().Replace(',','.');
        return Regex.IsMatch(s,@"^(?:[0-9]{1,2}(?:[.][0-9]{0,3})?|[.][0-9]{1,3})$") &&
            decimal.TryParse(s,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var n) &&
            n>=.5m && n<=64m?(int)(n*1000000):0;
    }
    static string Exact(int n)=>(n/1000000m).ToString("0.###",CultureInfo.InvariantCulture);
    // Only a missing file permits falling back to an earlier version. A damaged
    // or unreadable file must never be replaced with a window's cached values.
    static Recipe[] ReadChoices(){
        string dir=Path.GetDirectoryName(SettingsPath)!;
        foreach(var path in new[]{SettingsPath,Path.Combine(dir,"presets-044.json"),Path.Combine(dir,"presets-04.json"),Path.Combine(dir,"presets-03.json")}){
            try{
                if(File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException();
                using var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
                if(f.Length>65536)throw new InvalidDataException();
                var data=JsonSerializer.Deserialize<Recipe[]>(f);
                if(data?.Length!=3 || data[0]==null)throw new InvalidDataException();
                for(int i=0;i<data.Length;i++){
                    if(data[i]==null)continue;
                    if(Path.GetFileName(path)=="presets-03.json")data[i]=data[i] with {adaptive=0,edge=0};
                    if(path!=SettingsPath && data[i].Refine())throw new InvalidDataException();
                    if(!data[i].Valid() || data[i].locked==15 || data[i].target%1000!=0)throw new InvalidDataException();
                }
                return data;
            }catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
        }
        return [new Recipe(),null,null];
    }
    void SyncSlots(Recipe[] data){
        slots[0]=data[1];slots[1]=data[2];
        LoadA.IsEnabled=slots[0]!=null;LoadB.IsEnabled=slots[1]!=null;
    }
    void LoadChoices(){
        try{
            var data=ReadChoices();
            recipe=data[0];SyncSlots(data);
        }catch(Exception){Say("上次选项无法读取，原文件已保留");}
    }
    // Field 0 is the default recipe. Fields 1 and 2 are independent quick
    // slots. Re-read under a writer lock, merging just the intended field.
    bool Persist(int field,Recipe value,out string issue){
        try{
            string path=SettingsPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var guard=new FileStream(path+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            var latest=ReadChoices();
            if(field!=0 && latest[field]!=slots[field-1] && latest[field]!=value){
                SyncSlots(latest);
                issue=$"另一窗口已更改方案 {field}，未覆盖。请先核对，再决定是否更新。";
                return false;
            }
            latest[field]=value;
            string tmp=path+"."+Guid.NewGuid().ToString("N");
            using(var f=File.Open(tmp,FileMode.CreateNew)){
                JsonSerializer.Serialize(f,latest);
                f.Flush(true);
            }
            File.Move(tmp,path,true);
            SyncSlots(latest);
            issue="";
            return true;
        }catch(Exception){
            issue="未能保存。请检查设置文件、磁盘空间，或稍后重试。";
            return false;
        }
    }
    void PaintChoices(Panel group,int selected){
        foreach(Button b in group.Children){
            bool on=int.Parse((string)b.Tag)==selected;
            b.Background=(Brush)FindResource(on?"Blue":"Ice");
            b.Foreground=on?Brushes.White:Brushes.MidnightBlue;
        }
    }
    void ShowChoices(){
        var recipe=Effective;
        string[] names={"接近目标","严格上限","按画质"};
        string[] speeds={"快速","均衡","精细"};
        string[] parts={"主图","增益图","主视频","副视频"};
        var kept=parts.Where((p,i)=>(recipe.locked&(1<<i))!=0).ToArray();
        TargetLabel.Content=recipe.mode==2?"调整画质  ›":recipe.ratio>0?$"{recipe.ratio}%  ›":Exact(recipe.target)+" MB  ›";
        PaintChoices(Modes,recipe.mode==2?-1:recipe.ratio==0&&new[]{2000000,3000000,4000000}.Contains(recipe.target)?recipe.target:0);
        string geometry=recipe.Resizing()?recipe.GeometryLabel()+(recipe.EnhanceHighlights()?"  ·  高光优化":""):
            (recipe.adaptive&1)!=0 && recipe.mode!=2?"原分辨率  ·  自适应 JPEG":"保留原分辨率与声音";
        string heading=(Current?.individual!=null?"仅本张 · ":"")+names[recipe.mode]+" · "+speeds[recipe.speed]+
            (recipe.Refine()?" · 余量精修":"");
        if(Current?.individual!=null && recipe.Refine())heading=heading.Replace(" · ","·");
        Hint.Text=heading+"\n"+
            (kept.Length>0?(recipe.Resizing()?geometry+"\n":"")+"锁定 "+string.Join("、",kept):geometry);
        Hint.ToolTip=Hint.Text;
        if(!busy)UpdateTotals();
    }
    void Mode(object s,RoutedEventArgs e){
        int target=int.Parse((string)((Button)s).Tag);
        if(target==0){Edit(null,null);return;}
        var recipe=Effective;
        recipe=recipe.mode==2?recipe with {target=target,ratio=0,mode=0,photo_q=72,gain_q=76,video_q=41}:recipe with{target=target,ratio=0};
        SetRecipe(recipe,Current?.individual!=null);
    }
    bool SetRecipe(Recipe chosen,bool one){
        string issue="";
        if(one && Current!=null)Current.individual=chosen;
        else{
            if(Current!=null)Current.individual=null;
            recipe=chosen;Persist(0,chosen,out issue);
        }
        foreach(var p in photos)if(p.tested!=null && p.tested!=(p.individual??recipe))p.ForgetTrial();
        Queue.Items.Refresh();RefreshPhoto();
        ShowChoices();
        if(issue!="")Say("本次选项已应用，偏好设置"+issue);
        return issue=="";
    }
    void ScopeChanged(object s,RoutedEventArgs e){
        if(filling || !IsInitialized || Curtain.Visibility!=Visibility.Visible)return;
        SetBudgetScope();
        if(PerItem.IsChecked!=true)Fill(recipe);
        else EditorChanged(null,null);
    }
    void Edit(object s,RoutedEventArgs e){
        if(busy || trialWorking || Comparing && trialEdit<0 || Curtain.Visibility==Visibility.Visible)return;
        MainArea.IsEnabled=false;
        Curtain.Visibility=Visibility.Visible;
        filling=true;
        PerItem.Visibility=trialEdit<0 && Current is {hash.Length:>0}?Visibility.Visible:Visibility.Collapsed;
        PerItem.IsChecked=trialEdit<0 && Current?.individual!=null;
        filling=false;
        BudgetSpace.Text="";
        SetBudgetScope(true);
        BudgetPanel.IsExpanded=false;
        try{SyncSlots(ReadChoices());}
        catch(Exception){Say("无法刷新快捷方案，原文件已保留");}
        Fill(trialEdit<0?Effective:choices[trialEdit].Plan);
        SharedText.Clear();SizeBox.Focus();SizeBox.SelectAll();
    }
    void Fill(Recipe o){
        filling=true;
        SizeBox.Text=Exact(o.target);
        UseRatio.IsChecked=o.ratio!=0;Ratio.Value=o.ratio==0?30:o.ratio;
        editMode=o.mode;editSpeed=o.speed;
        PhotoLock.IsChecked=(o.locked&1)!=0;GainLock.IsChecked=(o.locked&2)!=0;
        VideoLock.IsChecked=(o.locked&4)!=0;SecondLock.IsChecked=(o.locked&8)!=0;
        PhotoQ.Value=o.photo_q;GainQ.Value=o.gain_q;VideoQ.Value=o.video_q;
        Motion.Value=o.motion;Hdr.Value=o.hdr;
        AutoSplit.IsChecked=o.main==0;MainShare.Value=o.main==0?70:o.main;
        Threads.Value=o.threads;
        AutoJpeg.IsChecked=(o.adaptive&1)!=0;
        EnhanceHdr.IsChecked=o.EnhanceHighlights();
        RefineJpeg.IsChecked=o.Refine();
        ResizeImage.IsChecked=o.Resizing();
        LoadRule(o);
        EdgeBox.Text=(o.edge==0?2560:o.edge).ToString(CultureInfo.InvariantCulture);
        LoadA.IsEnabled=slots[0]!=null;LoadB.IsEnabled=slots[1]!=null;
        filling=false;EditorChanged(null,null);
    }
    Recipe Draft(){
        int mask=(PhotoLock.IsChecked==true?1:0)|(GainLock.IsChecked==true?2:0)|
            (VideoLock.IsChecked==true?4:0)|(SecondLock.IsChecked==true?8:0);
        bool relative=UseRatio.IsChecked==true;
        int budget=ParseMB(SizeBox.Text);
        if(budget==0 && (relative || editMode==2))budget=recipe.target;
        int edge=0;
        int policy=ResizeImage.IsChecked==true && (mask&3)==0?editRule:0;
        if(ResizeImage.IsChecked==true && (mask&3)==0 && policy==0){
            if(!int.TryParse(EdgeBox.Text,NumberStyles.None,CultureInfo.InvariantCulture,out edge) || edge==0)edge=-1;
        }
        return new Recipe(budget,editMode,mask,(int)PhotoQ.Value,(int)GainQ.Value,(int)VideoQ.Value,
            (int)Motion.Value,(int)Hdr.Value,AutoSplit.IsChecked==true?0:(int)MainShare.Value,editSpeed,(int)Threads.Value,relative?(int)Ratio.Value:0,
            (AutoJpeg.IsChecked==true?1:0)+((edge>0||policy>0) && EnhanceHdr.IsChecked==true?2:0)+
            (RefineJpeg.IsChecked==true?4:0),edge,
            (policy==1 && RuleAuto.IsChecked==true?5:policy),policy==0?0:Recipe.Quantity(RuleFirst.Text,policy>=3),policy==1?Recipe.Quantity(RuleSecond.Text,false):0);
    }
    void EditorChanged(object sender,RoutedEventArgs e){
        if(filling || !IsInitialized || Curtain.Visibility!=Visibility.Visible)return;
        var o=Draft();bool fixedQ=o.mode==2;
        SizeBox.IsEnabled=!fixedQ;Allocation.IsEnabled=!fixedQ;UseRatio.IsEnabled=!fixedQ;
        AbsoluteBox.Visibility=o.ratio==0?Visibility.Visible:Visibility.Collapsed;
        RatioBox.Visibility=o.ratio!=0?Visibility.Visible:Visibility.Collapsed;
        RatioBox.IsEnabled=!fixedQ;BudgetPanel.IsEnabled=!fixedQ;
        ResizeImage.IsEnabled=(o.locked&3)==0;
        if(!ResizeImage.IsEnabled && ResizeImage.IsChecked==true){
            filling=true;ResizeImage.IsChecked=false;filling=false;
        }
        if(ResizeImage.IsChecked!=true && EnhanceHdr.IsChecked==true){
            filling=true;EnhanceHdr.IsChecked=false;filling=false;
        }
        EdgeControls.Visibility=ResizeImage.IsChecked==true?Visibility.Visible:Visibility.Collapsed;
        AutoJpeg.IsEnabled=!fixedQ && (o.locked&3)!=3;
        RefineJpeg.IsEnabled=o.CanRefine();
        if(!RefineJpeg.IsEnabled && RefineJpeg.IsChecked==true){
            filling=true;RefineJpeg.IsChecked=false;filling=false;
            o=Draft();
        }
        RefineNote.Text=fixedQ?"按画质模式不设体积目标，余量精修已关闭。":
            (o.locked&3)==3?"主图和增益图都已锁定，余量精修已关闭。":
            (o.adaptive&1)==0?"余量精修已关闭。请先开启自适应 JPEG。":
            "仅部分照片有余量时会尝试提高 JPEG 质量。\n需要额外时间，观感未必更好。视频不受影响。";
        RefineNote.Foreground=o.Refine()?navy:slate;
        ShareNote.Text=o.Refine()?"精修方案使用 LUMA7，请用 Luma 0.4.5 或更新版本导入。":
            "应用后自动记住设置，也可以单独存两套方案。";
        PhotoQ.IsEnabled=(o.locked&1)==0;GainQ.IsEnabled=(o.locked&2)==0;
        VideoQ.IsEnabled=(o.locked&12)!=12;
        PhotoCaption.Text=fixedQ?"主图质量":"主图质量下限";
        GainCaption.Text=fixedQ?"增益图质量":"增益图质量下限";
        VideoCaption.Text=fixedQ?"视频 CRF":"视频 QP 上限";
        MainShare.IsEnabled=o.main!=0;
        PaintChoices(Goals,o.mode);PaintChoices(Speeds,o.speed);
        int selected=-1;
        for(int i=0;i<styles.Length;i++)if(styles[i]==(o.motion,o.hdr,o.gain_q)&&o.main==0)selected=i;
        PaintChoices(Weights,selected);
        string msg=o.mode switch{0=>"优先满足画质下限，副本可能超出目标。",1=>"超出上限时不会保存该张副本。",_=>"按指定质量编码，不限制副本大小。"};
        if(o.locked==15)msg="全部内容都已锁定，至少需要允许压缩一项。";
        if(!fixedQ && !o.Valid())msg="请填写 0.5 至 64 MB，最多三位小数。";
        if(!fixedQ && o.Valid() && Current is {sizes.Length:4} p){
            long minimum=p.size-p.sizes.Where((x,i)=>(o.locked&(1<<i))==0).Sum();
            if(o.ratio!=0)msg=$"本张目标 {MB(o.Limit(p.size))}，按每张原片的大小单独计算。";
            if(minimum>=o.Limit(p.size))msg=$"当前照片锁定部分约 {MB(minimum)}，已达目标。";
        }
        UpdateRule(o);
        if(o.rule!=0){
            if(!o.SizeValid())msg="请检查"+RuleName(o.rule)+"，数值需大于 0。";
            else if(Current is {width:>0,height:>0} file){
                try{msg+=$"  本张 {file.Geometry(0)} → {file.Geometry(o.EdgeFor(file.width,file.height))}。";}
                catch(ArgumentException ex){msg=ex.Message+"，会跳过本张。";}
            }else msg+="  "+o.GeometryLabel()+"，逐张计算。";
        }
        else if(o.edge!=0 && !(o.edge is >=1280 and <=8192))msg="请填写 1280 至 8192 之间的整数像素。";
        else if(o.edge!=0)msg+=Current is {width:>0} item?$"  本张 {item.Geometry(0)} → {item.Geometry(o.edge)}。":$"  静态长边 ≤ {o.edge} px。";
        EditHint.Text=msg;
        ApplyButton.Content=trialEdit>=0?"用于试算 "+Letter(trialEdit):PerItem.IsChecked==true?"应用到本张":"应用设置";
        ApplyButton.IsEnabled=o.Valid() && o.locked!=15;
    }
    static readonly (int,int,int)[] styles=[(46,19,76),(32,18,76),(56,22,76),(40,29,80)];
    void PickMode(object s,RoutedEventArgs e){
        int next=int.Parse((string)((Button)s).Tag);
        if((editMode==2)!=(next==2)){
            PhotoQ.Value=next==2?90:72;GainQ.Value=next==2?92:76;VideoQ.Value=next==2?22:41;
            if(next==2 && ParseMB(SizeBox.Text)==0)SizeBox.Text="3";
        }
        editMode=next;EditorChanged(null,null);
    }
    void PickSpeed(object s,RoutedEventArgs e){editSpeed=int.Parse((string)((Button)s).Tag);EditorChanged(null,null);}
    void PickStyle(object s,RoutedEventArgs e){
        var (motion,hdr,gain)=styles[int.Parse((string)((Button)s).Tag)];
        Motion.Value=motion;Hdr.Value=hdr;GainQ.Value=gain;AutoSplit.IsChecked=true;
        EditorChanged(null,null);
    }
    void Slot(object s,RoutedEventArgs e){
        int i=s==LoadA||s==SaveA?0:1;
        if(s==LoadA||s==LoadB){
            try{SyncSlots(ReadChoices());}
            catch(Exception){EditHint.Text="无法读取快捷方案，面板设置未改动。";return;}
            if(slots[i]!=null)Fill(slots[i]);
            else EditHint.Text="此方案已变更，面板设置未改动。";
            return;
        }
        var chosen=Draft();if(!chosen.Valid()||chosen.locked==15)return;
        if(slots[i]!=null && MessageBox.Show(this,"是否用面板内的设置更新此方案？","Luma",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        if(!Persist(i+1,chosen,out string issue)){EditHint.Text=issue;return;}
        Fill(chosen);EditHint.Text=$"已保存方案 {i+1}，可随时加载。";
    }
    void CopySettings(object sender,RoutedEventArgs e){
        var option=Draft();
        if(!option.Valid() || option.locked==15){EditHint.Text="请先修正当前压缩设置";return;}
        try{
            Clipboard.SetText(option.Share());
            EditHint.Text=option.Refine()?"已复制 LUMA7 方案码，请用 Luma 0.4.5 或更新版本导入。":
                "方案码已复制，可在安卓或 Windows 导入。";
        }catch(Exception){
            if(!string.IsNullOrWhiteSpace(SharedText.Text)&&SharedText.Text.Trim()!=option.Share()){
                EditHint.Text="无法复制，已保留尚未载入的方案码。";return;
            }
            SharedText.Text=option.Share();SharedText.Focus();SharedText.SelectAll();
            EditHint.Text="未能访问剪贴板，可以手动复制选中的方案码。";
        }
    }
    void ReadSettings(object sender,RoutedEventArgs e){
        var value=Recipe.FromShare(SharedText.Text);
        if(value==null){EditHint.Text="请检查参数并粘贴完整的 LUMA3 至 LUMA7 方案码。";SharedText.Focus();return;}
        Fill(value);SharedText.Clear();EditHint.Text="方案已载入，请核对参数后应用。";
    }
    void PickEdge(object sender,RoutedEventArgs e){
        EdgeBox.Text=(string)((Button)sender).Tag;
    }
    public static int SplitBudget(string size,string photos){
        string s=size.Trim().Replace(',','.');
        if(!Regex.IsMatch(s,@"^[0-9]{1,5}(?:\.[0-9]{1,6})?$") ||
           !decimal.TryParse(s,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var gb) ||
           !Regex.IsMatch(photos.Trim(),@"^[0-9]{1,7}$") ||
           !int.TryParse(photos.Trim(),out int n) || n==0)return 0;
        decimal kb=decimal.Floor(gb*1000000m/n);
        return kb is >=500 and <=64000?(int)kb*1000:0;
    }
    // A typed album count can refer to a larger album than the current queue.
    // Follow scope changes only while the count is still the suggested one.
    int scopeCount,scopeExceptions,scopePending;
    string suggestedCount="";
    void SetBudgetScope(bool entering=false){
        scopeCount=scopeExceptions=scopePending=0;
        bool single=PerItem.IsChecked==true || trialEdit>=0;
        var current=Current;
        foreach(var p in photos){
            if(!p.Pending)continue;
            scopePending++;
            if(p==current || (!single && p.individual==null))scopeCount++;
            else if(p.individual!=null)scopeExceptions++;
        }
        bool follow=entering || BudgetCount.Text.Trim()==suggestedCount;
        suggestedCount=scopeCount>0?scopeCount.ToString(CultureInfo.InvariantCulture):"";
        if(follow)BudgetCount.Text=suggestedCount;
        UpdateBudget(null,null);
    }
    void UpdateBudget(object sender,TextChangedEventArgs e){
        if(BudgetValue==null || UseBudget==null || BudgetScope==null)return;
        int q=SplitBudget(BudgetSpace.Text,BudgetCount.Text);
        UseBudget.IsEnabled=q!=0;
        BudgetValue.Text=q==0?"每张需在 0.5 至 64 MB 之间":$"每张最多 {Exact(q)} MB";
        string scope=trialEdit>=0?$"仅用于试算 {Letter(trialEdit)}，不改变队列。":
            PerItem.IsChecked==true?(scopeCount==0?"仅本张，重新入队后生效。":"仅本张生效，其他照片保留原设置。"):
            photos.Count==0?"按填入的张数计算每张上限。":
            $"统一上限适用 {scopeCount} 张。"+(scopeExceptions>0?$"另有 {scopeExceptions} 张沿用单独设置，需另留空间。":"");
        bool less=int.TryParse(BudgetCount.Text.Trim(),out int entered) && entered>0 && entered<scopeCount;
        if(less)scope+="填入张数少于适用张数，合计可能超出预算。";
        BudgetScope.Text=scope;
        BudgetScope.Foreground=less || scopeExceptions>0?amber:slate;
    }
    void ApplyBudget(object sender,RoutedEventArgs e){
        int q=SplitBudget(BudgetSpace.Text,BudgetCount.Text);
        if(q==0 || editMode==2)return;
        editMode=1;UseRatio.IsChecked=false;SizeBox.Text=Exact(q);
        EditorChanged(null,null);
    }
    void ResetEditor(object s,RoutedEventArgs e)=>Fill(new Recipe());
    void ApplyEditor(object s,RoutedEventArgs e){
        var o=Draft();if(!o.Valid()||o.locked==15)return;
        if(trialEdit>=0){UpdateChoice(o);DismissEditor(null,null);return;}
        bool one=PerItem.IsChecked==true;
        DismissEditor(null,null);
        if(!SetRecipe(o,one))return;
        Say((one?"已为本张单独设置":scopeExceptions>0?$"已统一设置 {scopeCount} 张，另有 {scopeExceptions} 张沿用单独设置":"已应用统一设置")+"  ·  已生成的副本会保留");
    }
    void DismissEditor(object s,RoutedEventArgs e){
        Curtain.Visibility=Visibility.Collapsed;
        if(trialEdit>=0){
            trialEdit=-1;
            TrialView.IsEnabled=true;
            RunTrials.Focus();
            if(!RunTrials.IsEnabled)TrialStage.Focus();
            return;
        }
        MainArea.IsEnabled=true;TargetLabel.Focus();
    }
}
