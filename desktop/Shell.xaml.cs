using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
namespace Luma;

public partial class Shell : Window {
    [STAThread] public static void Main() {
        var app=new Application();
        var window=new Shell();
        window.ShowSimple();
        app.Run(window);
    }
    class Photo(string source) {
        public SavedCopy copy;
        public bool copyUnavailable;
        public string path=source, hash="", result="", error="";
        public int size, videos, bytes, resultPrimary, width, height, resultWidth, resultHeight, orientation=1;
        public string Geometry(int edge){
            int max=Math.Max(width,height);
            if(edge==0 || edge>=max)return $"{width} × {height}";
            int Fit(int dim)=>2*((dim*(edge&~1)+max)/(2*max));
            return $"{Fit(width)} × {Fit(height)}";
        }
        public int[] sizes=[];
        public bool? profile;
        public Recipe individual;
        public Recipe tested;
        public TrialProof proof;
        public int measured;
        public string measurement="";
        public bool oversize;
        public int publishedLimit;
        public int Excess=>result!=""?publishedLimit==0?0:Math.Max(0,bytes-publishedLimit):
            tested is {mode:0}?Math.Max(0,measured-tested.Limit(size)):0;
        public string ExactBytes=>Excess>0?$"超出目标 {Excess:N0} 字节":"";
        public string reviewDirectory="",reviewName="";
        public bool NeedsReview=>reviewDirectory!="";
        public bool Pending=>hash!=""&&result==""&&!NeedsReview;
        public void ForgetTrial(){proof=null;tested=null;measured=0;measurement="";oversize=false;}
        public string FileName=>Path.GetFileName(path);
        public string Badge=>NeedsReview?"待核对":error!=""?"查看原因":Excess>0?$"超出 {Excess:N0} B":result!=""?MB(bytes):tested!=null?measured==0?"试算失败":$"{measured/1e6:0.000} MB":individual!=null?individual.mode==2?"按画质":individual.ratio!=0?$"{individual.ratio}%":Exact(individual.target)+" MB":MB(size);
        public string Tip=>error!=""?error:result!=""?$"{Geometry(0)}  →  {resultWidth} × {resultHeight}\n副本 {bytes:N0} 字节"+(Excess>0?"  ·  "+ExactBytes:"")+"\n"+result:tested!=null?measurement:$"{Geometry(0)}\n{path}";
        public string Marker=>Excess>0?"↑":error!=""||tested!=null&&measured==0?"!":result!=""?"✓":oversize?"↑":tested!=null?"≈":individual!=null?"◆":"•";
        public Brush Tint=>Excess>0?Brushes.DarkOrange:error!=""||tested!=null&&measured==0?Brushes.Firebrick:result!=""?Brushes.Teal:oversize?Brushes.DarkOrange:Brushes.RoyalBlue;
        public override string ToString()=> (error!=""?"!  ":result!=""?"✓  ":"    ")+Path.GetFileName(path);
    }
    readonly List<Photo> photos=new();
    string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),"Luma");
    string latest="";
    bool busy,stop;
    Photo Current=>Queue.SelectedItem as Photo;
    static string MB(long value)=>$"{value/1000000.0:0.00} MB";
    public Shell(){
        InitializeComponent();
        SetupInline();
        PlaceOnDesktop(SystemParameters.WorkArea);
        LoadChoices();ShowChoices();
        PreviewKeyDown+=(_,e)=>{
            if(SimpleMode){EasyKey(e);return;}
            if(proPlaybackOwner!=null && e.Key==Key.Escape){
                if(!e.IsRepeat)StopInline();
                e.Handled=true;return;
            }
            if(Picking){
                if(e.Key==Key.Escape){CancelPicker(null,null);e.Handled=true;}
                return;
            }
            if(Retrying){
                if(e.Key==Key.Escape){
                    if(TraceOpen)CloseRetryTrace(null,null);else CancelRetry(null,null);
                    e.Handled=true;
                }
                return;
            }
            if(Curtain.Visibility==Visibility.Visible){
                if(e.Key==Key.Enter && SharedText.IsKeyboardFocusWithin){
                    ReadSettings(null,null);e.Handled=true;
                    return;
                }
                if(e.Key==Key.Escape){
                    if(BookView.IsVisible)BackToSettingsClick(null,null);
                    else DismissEditor(null,null);
                    e.Handled=true;
                }
                return;
            }
            if(Comparing){
                if(e.Key==Key.Escape){ExitTrials(null,null);e.Handled=true;}
                return;
            }
            if(e.Key==Key.O && Keyboard.Modifiers==ModifierKeys.Control){Import(null,null);e.Handled=true;}
            if(e.Key==Key.Escape && scale>1){SetZoom(1);e.Handled=true;}
        };
        Destination.Text=folder;
        Closing+=(_,e)=>{
            if(SimpleMode && EasyWorking){RequestEasyStop();e.Cancel=true;return;}
            if(Picking){CancelPicker(null,null);e.Cancel=true;}
            else if(Retrying){e.Cancel=retryWorking;CancelRetry(null,null);}
            else if(trialWorking){e.Cancel=true;StopTrials();}
            else if(busy){stop=true;e.Cancel=true;Say("正在安全停止，完成当前照片后即可关闭");}
        };
        Loaded+=async (_,_)=>{
            var args=Environment.GetCommandLineArgs().Skip(1).ToArray();
            #if DEBUG
            if(args.Length==3 && args[0]=="--check-sizing"){
                await CheckSizing(args[1],args[2]);
                Close();return;
            }
            if(args.Length==3 && args[0]=="--check-trials"){
                await CheckTrials(args[1],args[2]);
                Close();return;
            }
            if(args.Length==1 && args[0]=="--check-book"){
                await CheckBook();
                Close();return;
            }
            if(args.Length>=3 && args[0]=="--check-display"){
                string path=Path.GetFullPath(args[1]);
                try{
                    var inputs=args.Skip(2).ToArray();
                    await Add(inputs);
                    if(photos.Count!=inputs.Length || photos.Any(p=>p.hash==""))throw new Exception("Unexpected input inventory");
                    using var report=new StreamWriter(File.Open(path,FileMode.CreateNew));
                    for(int i=0;i<photos.Count;i++){
                        Queue.SelectedIndex=i;
                        if(Picture.Source==null)throw new Exception("Display "+i+" "+Status.Text);
                        SetZoom(2);
                        if(Picture.Source is not BitmapSource full)throw new Exception("Full resolution "+i);
                        report.WriteLine($"{i},{full.PixelWidth},{full.PixelHeight}");
                        SetZoom(1);await Task.Delay(60);
                    }
                }catch(Exception ex){File.WriteAllText(path+".error",ex.ToString());}
                Close();return;
            }
            if(args.Length>=2 && args[0]=="--check-panels"){
                string path=Path.GetFullPath(args[1]);
                try{
                    if(!Directory.Exists(path))throw new Exception("Specify a test directory");
                    async Task Snap(string name){
                        UpdateLayout();await Task.Delay(180);
                        Capture(Path.Combine(path,name+".png"));
                    }
                    recipe=new Recipe();
                    ShowChoices();
                    await Snap("home");
                    Edit(null,null);
                    SizeBox.Text="3.37"; PickMode((Button)Goals.Children[1],null);
                    if(Draft().target!=3370000||Draft().mode!=1)throw new Exception("Custom target");
                    SizeBox.Text="0.499";
                    if(ApplyButton.IsEnabled)throw new Exception("Invalid target");
                    SizeBox.Text="3.37";
                    PickStyle((Button)Weights.Children[3],null);
                    if(Draft().hdr!=29||Draft().gain_q!=80)throw new Exception("HDR preset");
                    string code="LUMA4/3370000,1,0,72,80,41,40,29,0,1,4,0,1,0";
                    string prior="LUMA3/3370000,1,0,72,80,41,40,29,0,1,4,0";
                    if(Recipe.FromShare(prior)?.adaptive!=0 || Recipe.FromShare(prior)?.Share()!=prior)
                        throw new Exception("Legacy import");
                    if(Draft().Share()!=code || Recipe.FromShare(code)!=Draft() || Recipe.FromShare(code+",1")!=null ||
                       Recipe.FromShare(code.Replace("3370000","499999"))!=null)throw new Exception("Sharing validation");
                    SharedText.Text=code;ReadSettings(null,null);
                    if(Draft().Share()!=code)throw new Exception("Import");
                    BudgetPanel.IsExpanded=true;BudgetSpace.Text="15";BudgetCount.Text="5000";
                    if(!UseBudget.IsEnabled || SplitBudget("1e1","1")!=0 || SplitBudget("0.064","1")!=64000000)
                        throw new Exception("Budget range");
                    ApplyBudget(null,null);
                    if(Draft().target!=3000000||Draft().mode!=1)throw new Exception("Budget");
                    ResizeImage.IsChecked=true;EdgeBox.Text="1279";
                    if(ApplyButton.IsEnabled)throw new Exception("Min edge");
                    EdgeBox.Text="2560";
                    if(!ApplyButton.IsEnabled || Recipe.FromShare(Draft().Share())?.edge!=2560)
                        throw new Exception("Pixel cap");
                    await Snap("dimensions");
                    PhotoLock.IsChecked=true;
                    if(ResizeImage.IsEnabled||ResizeImage.IsChecked==true || Draft().edge!=0)throw new Exception("Lock");
                    BudgetPanel.IsExpanded=false;
                    Fill(Recipe.FromShare(code));
                    EditorChanged(null,null);
                    await Snap("options");
                    Width=MinWidth; Height=MinHeight;await Snap("compact");
                    ApplyEditor(null,null);
                    if(recipe.target!=3370000||recipe.mode!=1||recipe.hdr!=29)throw new Exception("Recipe persistence");
                    if(args.Length>2){
                        folder=path;
                        await Add(args.Skip(2));
                        if(photos.Count!=args.Length-2||photos.Any(p=>p.hash==""))throw new Exception("Input selection");
                        if(photos.Count>=2){
                            Queue.SelectedIndex=0;
                            Edit(null,null);PerItem.IsChecked=true;UseRatio.IsChecked=true;Ratio.Value=45;
                            ResizeImage.IsChecked=true;EdgeBox.Text="1887";
                            if(Draft().ratio!=45 || Draft().target!=3370000)throw new Exception("Percentage budget");
                            await Snap("override");ApplyEditor(null,null);
                            if(photos[0].individual?.ratio!=45 || recipe.ratio!=0 || Effective.ratio!=45)throw new Exception("Scoped settings");
                            Queue.SelectedIndex=1;
                            if(Effective.ratio!=0 || Effective.target!=3370000)throw new Exception("Unexpected recipe leak");
                            Edit(null,null);PerItem.IsChecked=true;SizeBox.Text="4.5";
                            ApplyEditor(null,null);Edit(null,null);PerItem.IsChecked=false;ApplyEditor(null,null);
                            if(photos[1].individual!=null || Effective.target!=3370000)throw new Exception("Return to common settings");
                        }
                        var before=Directory.GetFileSystemEntries(folder).OrderBy(x=>x).ToArray();
                        TrialAll(null,null);while(busy)await Task.Delay(100);
                        int[] predicted=photos.Select(p=>p.measured).ToArray();
                        if(photos.Any(p=>p.measured<=0 || p.result!="" || p.oversize) ||
                           !before.SequenceEqual(Directory.GetFileSystemEntries(folder).OrderBy(x=>x)))
                            throw new Exception("Unexpected dry-run state "+Status.Text);
                        await Snap("trial");
                        ProcessAll(null,null);while(busy)await Task.Delay(100);
                        if(!predicted.SequenceEqual(photos.Select(p=>p.bytes)))throw new Exception("Trial disagrees with export");
                        if(photos.Count>=2 && (photos[0].resultWidth!=1886 || photos[0].resultHeight!=1414 ||
                            photos[1].resultWidth!=photos[1].width || photos[1].resultHeight!=photos[1].height))
                            throw new Exception("Spatial override or dimension readback");
                        if(Picture.Source==null)RefreshPhoto();
                        if(photos.Any(p=>p.result==""||p.bytes>(p.individual??recipe).Limit(p.size))||Picture.Source==null)
                            throw new Exception(Status.Text+" index="+Queue.SelectedIndex+" picture="+(Picture.Source!=null)+" "+string.Join(",",photos.Select(p=>p.bytes+" "+p.error)));
                        Width=1120;Height=756;await Snap("after");
                        SetZoom(2);RefreshPhoto(true);if(Picture.Source==null)throw new Exception("Source preview");
                        RefreshPhoto(false);if(Picture.Source==null)throw new Exception("Output preview");SetZoom(1);
                    }
                    File.WriteAllText(Path.Combine(path,"ok.txt"),JsonSerializer.Serialize(recipe));
                }catch(Exception ex){File.WriteAllText(Path.Combine(path,"error.txt"),ex.ToString());}
                Close();return;
            }
            if(args.Length==2 && args[0]=="--render"){
                await Task.Delay(300);
                Capture(args[1]); Close(); return;
            }
            if(args.Length==5 && args[0]=="--smoke"){
                folder=Path.GetFullPath(".build/ui-check");
                var inputs=args.Skip(2).ToArray();
                await Add([inputs[0],inputs[1],inputs[2],inputs[0]]);
                if(photos.Count!=3 || Picture.Source==null)throw new Exception(Status.Text);
                ProcessAll(null,null);
                while(busy)await Task.Delay(100);
                if(photos.Any(p=>p.result=="") || Picture.Source==null)throw new Exception(Status.Text);
                SetZoom(3);RefreshPhoto(true); RefreshPhoto(false);SetZoom(1);
                await Task.Delay(350);Capture(args[1]);Close();return;
            }
            #endif
            if(SimpleMode){EasyChoose.Focus();if(args.Length>0)await InspectEasy(args);}
            else if(args.Length>0)await Add(args);
        };
    }
    void Capture(string name){
        var b=new RenderTargetBitmap((int)Surface.ActualWidth,(int)Surface.ActualHeight,96,96,PixelFormats.Pbgra32);
        b.Render(Surface);
        var enc=new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(b));
        using var f=File.Open(name,FileMode.CreateNew); enc.Save(f);
    }
    void Say(string msg){Status.Text=msg;Status.ToolTip=msg;}
    static string EnginePath=>Path.Combine(AppContext.BaseDirectory,"luma-engine","luma-engine.exe");
    static async Task<JsonElement> Engine(params string[] args) {
        var si=new ProcessStartInfo(EnginePath){
            CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true};
        foreach(var a in args)si.ArgumentList.Add(a);
        using var p=Process.Start(si);
        JsonElement reply;
        try{
            string raw=await p.StandardOutput.ReadToEndAsync();
            await p.WaitForExitAsync();
            if(p.ExitCode!=0)throw new IOException("引擎运行失败，请检查程序目录");
            reply=JsonSerializer.Deserialize<JsonElement>(raw);
        }catch(Exception ex) when(args.Length>0 && args[0] is "encode" or "publish-trial"){
            throw new DeliveryUnknown(ex);
        }
        if(reply.ValueKind==JsonValueKind.Object && reply.TryGetProperty("error",out var err))throw new Exception(err.GetString());
        return reply;
    }
    void Lock(bool on){
        if(on)StopInline();
        busy=on;Again.IsEnabled=!on;Remove.IsEnabled=!on;Tools.IsEnabled=TargetLabel.IsEnabled=Adjust.IsEnabled=Choose.IsEnabled=!on;
        SaveScope.IsEnabled=Modes.IsEnabled=OpenTrials.IsEnabled=RetryEntry.IsEnabled=PickEntry.IsEnabled=!on;
        MeasureQueue.IsEnabled=false;
        if(on)Start.IsEnabled=false;
        if(!on)UpdateTotals();
    }
    void UpdateTotals()=>ShowExportScope();
    async Task Add(IEnumerable<string> files){
        if(busy || Comparing || Curtain.Visibility==Visibility.Visible)return;
        stop=false;Bar.Value=0;Lock(true);Start.IsEnabled=true;Start.Content="停止读取";
        int skip=0;
        try{
            var known=new HashSet<string>(photos.Select(x=>x.path),StringComparer.OrdinalIgnoreCase);
            var hashes=new HashSet<string>(photos.Select(x=>x.hash));
            foreach(var file in files){
                if(stop)break;
                var path=Path.GetFullPath(file);
                if(!known.Add(path)){skip++;continue;}
                Say("读取结构与校验值  ·  "+Path.GetFileName(path));
                var photo=new Photo(path);
                try{
                    var j=await Engine("inspect",path);
                    photo.hash=j.GetProperty("digest").GetString();
                    if(!hashes.Add(photo.hash)){skip++;continue;}
                    photo.sizes=j.GetProperty("sizes").EnumerateArray().Select(x=>x.GetInt32()).ToArray();
                    photo.orientation=j.GetProperty("orientation").GetInt32();
                    photo.width=j.GetProperty("width").GetInt32();photo.height=j.GetProperty("height").GetInt32();
                    photo.size=j.GetProperty("size").GetInt32();photo.videos=j.GetProperty("videos").GetInt32();
                    if(photo.sizes.Length==4)photo.profile=await Task.Run(()=>FitProfile(path,photo.sizes[0]));
                    CheckReceipt(photo);
                }catch(Exception ex){photo.error=ex.Message;photo.hash="";}
                photos.Add(photo);Queue.Items.Add(photo);
                if(Queue.SelectedIndex<0)Queue.SelectedIndex=0;
                Count.Text=$"{Queue.SelectedIndex+1} / {photos.Count}";
            }
            Say($"列表共 {photos.Count} 张  ·  {photos.Count(p=>p.hash=="")} 张不支持  ·  跳过 {skip} 张重复照片");
        }catch(Exception ex){Say(ex.Message);}finally{Lock(false);}
    }
    async void Import(object s,RoutedEventArgs e){
        if(busy)return;
        var d=new OpenFileDialog{Multiselect=true,Filter="实况照片|*.jpg;*.jpeg"};
        if(d.ShowDialog()==true)await Add(d.FileNames);
    }
    async void Dropped(object s,DragEventArgs e){
        if(e.Data.GetData(DataFormats.FileDrop) is not string[] files)return;
        if(SimpleMode)await InspectEasy(files);
        else await Add(files);
    }
    void Requeue(object s,RoutedEventArgs e){
        if(busy||Current==null)return;
        if(Current.NeedsReview){
            ResolveHeld(Current,body=>MessageBox.Show(this,body,"核对另存结果",MessageBoxButton.YesNo,
                MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes);
            return;
        }
        if(Current.result==""){Say("请选择已完成的照片");return;}
        Current.result="";Current.bytes=0;Current.publishedLimit=0;Current.copy=null;
        Queue.Items.Refresh();RefreshPhoto();UpdateTotals();Bar.Value=0;
        Say("所选原图已重新加入队列，之前的副本将保留");
    }
    void RemoveSelected(object s,RoutedEventArgs e){
        if(busy || Current==null)return;
        var i=Queue.SelectedIndex;
        photos.RemoveAt(i);Queue.Items.RemoveAt(i);
        if(photos.Count>0)Queue.SelectedIndex=Math.Min(i,photos.Count-1);
        RefreshPhoto();UpdateTotals();Say("已从列表移出，磁盘文件未改动");
    }
    void Clear(object s,RoutedEventArgs e){
        if(busy || Comparing || Curtain.Visibility==Visibility.Visible)return;
        photos.Clear();Queue.Items.Clear();RefreshPhoto();UpdateTotals();Bar.Value=0;Say("列表已清空，磁盘文件未改动");
    }
    void Output(object s,RoutedEventArgs e){
        var pick=new OpenFolderDialog();
        if(pick.ShowDialog()==true){folder=pick.FolderName;destinationHint=folder;UpdateTotals();
            Say("本轮另存父目录  ·  "+folder);}
    }
    void Reveal(object s,RoutedEventArgs e){
        string chosen=Current?.NeedsReview==true?Current.reviewDirectory:latest;
        try{if(Directory.Exists(chosen))Process.Start(new ProcessStartInfo(chosen){UseShellExecute=true});else Say("结果目录已移走");}
        catch(Exception ex){Say(ex.Message);}
    }
    async void TrialAll(object s,RoutedEventArgs e){
        if(busy || Comparing || Curtain.Visibility==Visibility.Visible)return;
        var batch=TrialItems();
        if(batch.Length==0)return;
        stop=false;Lock(true);Start.Content="当前完成后停止";Start.IsEnabled=true;Bar.Value=0;
        int done=0,fail=0,above=0;
        long bytes=0;
        foreach(var p in batch)p.ForgetTrial();
        try{
            foreach(var p in batch){
                if(stop)break;
                Queue.SelectedItem=p;Queue.ScrollIntoView(p);
                Recipe selected=p.individual??recipe;
                Say($"只试算，不保存照片   ·   {done+1} / {batch.Length}   ·   {p.FileName}");
                p.error="";
                try{
                    var j=await Engine("trial",p.path,"-",selected.EngineJson(p.width,p.height),p.hash);
                    CheckSize(j,p,selected);
                    int amount=j.GetProperty("output").GetInt32();
                    if(j.GetProperty("file").GetString()!="" || amount<=0 || amount>=p.size)throw new InvalidDataException("试算结果异常");
                    string photoMethod=j.GetProperty("adaptive_photo").GetInt32()==1?"自适应 JPEG":
                        j.GetProperty("quality").GetInt32()==0?"原码流":"标准 JPEG";
                    if(selected.Refine())photoMethod+="  ·  已选余量精修";
                    string detail=$"{j.GetProperty("width").GetInt32()} × {j.GetProperty("height").GetInt32()}  ·  {photoMethod}\n主图 {MB(j.GetProperty("primary").GetInt32())}  ·  增益图 {MB(j.GetProperty("gain").GetInt32())}\n"+
                        $"主视频 {MB(j.GetProperty("main").GetInt32())}"+(p.videos==2?$"  ·  副视频 {MB(j.GetProperty("sub").GetInt32())}":"");
                    p.proof=TrialProof.Bound(p,selected,amount,j);
                    p.measured=amount;bytes+=amount;
                    if(selected.mode==0&&amount>selected.Limit(p.size)){above++;p.oversize=true;}
                    p.measurement=$"试算 {amount/1e6:0.000} MB  ·  减少 {1-(double)amount/p.size:P1}"+(p.oversize?$"  ·  超出目标 {amount-selected.Limit(p.size):N0} 字节":"")+$"\n试算副本 {amount:N0} 字节\n"+detail;
                }catch(Exception ex){fail++;p.measurement="试算未通过  ·  "+ex.Message;}
                p.tested=selected;
                Bar.Value=100.0*++done/batch.Length;
                Queue.Items.Refresh();RefreshPhoto();
            }
            Say((stop?"已停止":"试算完成")+$"  ·  {done-fail} 张共 {MB(bytes)}  ·  未通过 {fail} 张"+(above>0?$"  ·  {above} 张超出目标":"")+"  ·  未保存");
        }catch(Exception ex){Say(ex.Message);}finally{Lock(false);}
    }
    static void CheckSize(JsonElement response,Photo p,Recipe plan){
        int value=plan.EdgeFor(p.width,p.height);
        if(response.GetProperty("edge").GetInt32()!=value ||
           p.Geometry(value)!=$"{response.GetProperty("width").GetInt32()} × {response.GetProperty("height").GetInt32()}")
            throw new InvalidDataException("成品尺寸与所选规则不一致，请检查这张照片");
    }
    static TextWriter OpenReport(string dir)=>new StreamWriter(new FileStream(
        Path.Combine(dir,"report.jsonl"),FileMode.CreateNew,FileAccess.Write,FileShare.Read)){AutoFlush=true};
    static string ReportLine(Photo p,Recipe selected,JsonElement reply){
        if(p.NeedsReview)return JsonSerializer.Serialize(new{
            file=p.FileName,review_required=true,possible_file=p.reviewName,error=p.error.Split('\n')[0],
            settings=selected,individual=p.individual!=null});
        if(p.result=="")return JsonSerializer.Serialize(new{
            file=Path.GetFileName(p.path),error=p.error,settings=selected,individual=p.individual!=null});
        var record=JsonSerializer.Deserialize<Dictionary<string,JsonElement>>(reply);
        record["settings"]=JsonSerializer.SerializeToElement(selected);
        record["individual"]=JsonSerializer.SerializeToElement(p.individual!=null);
        return JsonSerializer.Serialize(record);
    }
    Task<JsonElement> EncodeCopy(Photo p,string dir,Recipe r)=>
        Engine(CommitArguments(p,dir,r));
    async void ProcessAll(object s,RoutedEventArgs e)=>await ExportBatch(EncodeCopy,OpenReport);
    async Task ExportBatch(Func<Photo,string,Recipe,Task<JsonElement>> encode,Func<string,TextWriter> openReport,Photo[] picked=null){
        if(Retrying || Picking)return;
        if(busy){stop=true;Start.IsEnabled=false;Say("完成当前文件后停止");return;}
        if(Comparing || Curtain.Visibility==Visibility.Visible)return;
        var batch=picked??ExportItems();
        if(picked!=null){
            var requested=picked.ToHashSet();
            if(!CanPickScope || !batch.SequenceEqual(photos.Where(p=>requested.Contains(p) && PickAllowed(p))))return;
        }
        if(batch.Length==0)return;
        stop=false;Lock(true);Start.Content="当前完成后停止";Start.IsEnabled=true;Bar.Value=0;
        int done=0,fail=0,above=0;long smaller=0;
        bool held=false;
        var reported=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool reportFault=false;
        try{
            if(folder.StartsWith(@"\\"))throw new Exception("请使用本机输出目录");
            var dir=Path.Combine(folder,"Luma-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..6]);
            Directory.CreateDirectory(dir);destinationHint=latest=dir;Open.IsEnabled=true;Destination.Text=dir;
            using(var options=File.Open(Path.Combine(dir,"options.json"),FileMode.CreateNew))
                JsonSerializer.Serialize(options,exportTarget==ExportTarget.Within && recipe.mode==0?recipe with{mode=1}:recipe);
            TextWriter log;
            try{log=openReport(dir);}
            catch(Exception){Say("无法创建报表，未生成副本。请检查结果文件夹。");return;}
            try{
                foreach(var p in batch){
                    if(stop)break;
                    Queue.SelectedItem=p;Queue.ScrollIntoView(p);
                    Recipe selected=ExportPlan(p);
                    Say($"正在处理 {done+1} / {batch.Length}   ·   {Path.GetFileName(p.path)}");
                    var approved=Passed(p,p.individual??recipe)?p.proof:null;
                    JsonElement j=default;
                    bool received=false;
                    try{
                        // The production delegate snapshots the approved proof before
                        // launching the child process, while the trial is still present.
                        var operation=encode(p,dir,selected);
                        p.ForgetTrial();
                        j=await operation;
                        received=true;
                        approved?.CheckReply(j);
                        CheckSize(j,p,selected);
                        string file=PublishedName(j);
                        string path=Path.Combine(dir,file);
                        int amount=j.GetProperty("output").GetInt32();
                        if(amount<=0 || amount>=p.size || (selected.mode==1 && amount>selected.Limit(p.size)) ||
                           reported.Contains(file))throw new InvalidDataException("副本回执的体积或文件名异常");
                        var copy=CheckPublished(p,j,path,amount);
                        p.resultWidth=j.GetProperty("width").GetInt32();
                        p.resultHeight=j.GetProperty("height").GetInt32();
                        p.resultPrimary=j.GetProperty("primary").GetInt32();
                        reported.Add(file);p.bytes=amount;
                        p.publishedLimit=selected.mode==0?selected.Limit(p.size):0;
                        p.result=path;p.error="";
                        RememberCopy(p,copy);
                        smaller+=p.size-p.bytes;
                        if(selected.mode==0&&p.bytes>selected.Limit(p.size))above++;
                    }catch(Exception ex){
                        p.ForgetTrial();
                        held=HoldAfterError(p,dir,reported,ex,received);
                        if(!held)fail++;
                    }
                    // The engine has already published and read back the copy.
                    // A report error must not turn it into a failed photo.
                    Bar.Value=100.0*++done/batch.Length;
                    Queue.Items.Refresh();RefreshPhoto();
                    try{log.WriteLine(ReportLine(p,selected,j));}
                    catch(Exception){reportFault=true;break;}
                    if(held)break;
                }
            }finally{
                try{log.Dispose();}catch(Exception){reportFault=true;}
            }
            int confirmed=done-fail-(held?1:0);
            Say((held?"已停止，1 张副本待核对。请先打开结果"+(reportFault?"，报表不完整":""):
                reportFault?"报表不完整，已停止。请检查结果文件夹":stop?"已停止":"处理结束")+
                $"  ·  成功 {confirmed} 张  ·  失败 {fail} 张"+
                (done<batch.Length?$"  ·  未处理 {batch.Length-done} 张":"")+
                (confirmed>0?$"  ·  副本合计比原件小 {MB(smaller)}，原件已保留":"")+
                (above>0?$"  ·  {above} 张超出近似目标":""));
        }catch(Exception ex){Say(ex.Message);}finally{Lock(false);}
    }
    void RoundStage(object s,SizeChangedEventArgs e)=>Stage.Clip=new RectangleGeometry(new Rect(e.NewSize),19,19);
    void Previous(object s,RoutedEventArgs e){if(photos.Count>0)Queue.SelectedIndex=(Queue.SelectedIndex+photos.Count-1)%photos.Count;}
    void Next(object s,RoutedEventArgs e){if(photos.Count>0)Queue.SelectedIndex=(Queue.SelectedIndex+1)%photos.Count;}
    void Selection(object s,SelectionChangedEventArgs e){ShowChoices();RefreshPhoto();if(Current!=null)Queue.ScrollIntoView(Current);}
    double scale=1,dx,dy;
    Point drag;
    Photo active;
    BitmapSource beforeImage,afterImage;
    string activeResult="";
    void Transform(){
        double maxX=(scale-1)*Stage.ActualWidth/2, maxY=(scale-1)*Stage.ActualHeight/2;
        dx=Math.Clamp(dx,-maxX,maxX);dy=Math.Clamp(dy,-maxY,maxY);
        Picture.RenderTransform=new MatrixTransform(scale,0,0,scale,dx,dy);
        Picture.Cursor=scale>1?Cursors.SizeAll:Cursors.Arrow;
        Zoom.Content=scale>1?"适应窗口":"放大细节";
    }
    void SetZoom(double value){
        var old=scale;
        scale=Math.Clamp(value,1,6);
        if((old==1)!=(scale==1)){beforeImage=afterImage=null;RefreshPhoto();}
        Transform();
    }
    void ToggleZoom(object s,RoutedEventArgs e)=>SetZoom(scale>1?1:3);
    void ZoomWheel(object s,MouseWheelEventArgs e)=>SetZoom(scale+Math.Sign(e.Delta)*.5);
    void PanStart(object s,MouseButtonEventArgs e){
        if(scale>1){drag=e.GetPosition(Stage);Picture.CaptureMouse();}
    }
    void PanEnd(object s,MouseButtonEventArgs e)=>Picture.ReleaseMouseCapture();
    void Pan(object s,MouseEventArgs e){
        if(!Picture.IsMouseCaptured)return;
        var now=e.GetPosition(Stage);dx+=now.X-drag.X;dy+=now.Y-drag.Y;drag=now;Transform();
    }
    // WIC rejects some camera-specific XMP packets when asked to decode the
    // whole motion photo. Supply just a display copy of the first JPEG, keeping
    // its ICC profile. The encoder always reads and validates the original file.
    static MemoryStream DisplayPayload(string path,int size){
        using var source=File.OpenRead(path);
        return DisplayPayload(source,size);
    }
    static MemoryStream DisplayPayload(Stream source,int size){
        if(size<8 || size>80000000 || source.Length<size)throw new InvalidDataException("照片长度发生变化");
        byte[] raw=GC.AllocateUninitializedArray<byte>(size);
        source.ReadExactly(raw);
        if(raw[0]!=255 || raw[1]!=216 || raw[size-2]!=255 || raw[size-1]!=217)
            throw new InvalidDataException("JPEG 结构发生变化");
        int i=2,kept=2;
        while(i<size-4 && raw[i]==255 && (raw[i+1]&240)==224){
            int n=2+(raw[i+2]<<8)+raw[i+3];
            if(n<4 || n>size-i)throw new InvalidDataException("JPEG 标记长度异常");
            if(raw[i+1]==226 && n>16 && raw.AsSpan(i+4,12).SequenceEqual("ICC_PROFILE\0"u8)){
                Buffer.BlockCopy(raw,i,raw,kept,n);kept+=n;
            }
            i+=n;
        }
        if(i>=size-2 || raw[i]!=255 || raw[i+1]!=219)throw new InvalidDataException("JPEG 数据发生变化");
        Buffer.BlockCopy(raw,i,raw,kept,size-i);
        return new MemoryStream(raw,0,kept+size-i,false);
    }
    void RefreshPhoto(bool original=false){
        if(proPlaybackOwner!=null)StopInline();
        var p=Current;
        if(active!=p||activeResult!=p?.result){
            if(SystemParameters.ClientAreaAnimation)Picture.BeginAnimation(OpacityProperty,
                new System.Windows.Media.Animation.DoubleAnimation(.35,1,TimeSpan.FromMilliseconds(180)));
            active=p;activeResult=p?.result;beforeImage=afterImage=null;scale=1;dx=dy=0;Transform();
        }
        Zoom.Visibility=p!=null&&p.hash!=""?Visibility.Visible:Visibility.Collapsed;
        Empty.Visibility=p==null?Visibility.Visible:Visibility.Collapsed;
        Count.Text=$"{Queue.SelectedIndex+1} / {photos.Count}";
        Overlay.Visibility=p?.videos>0?Visibility.Visible:Visibility.Collapsed;
        Second.Visibility=p?.videos==2?Visibility.Visible:Visibility.Collapsed;
        OpenTrials.Visibility=p?.Pending==true?Visibility.Visible:Visibility.Collapsed;
        Compare.Visibility=p!=null&&p.result!=""?Visibility.Visible:Visibility.Collapsed;
        Picture.Source=null;
        NameLabel.Text=p==null?"尚未添加照片":Path.GetFileName(p.path);
        if(p==null){Info.Text="支持 OLive v2  ·  本地处理";return;}
        Info.Text=p.error!=""?p.error.ReplaceLineEndings(" "):MB(p.size)+(p.result!=""?"  →  "+MB(p.bytes)+(original?"  ·  原图":"  ·  副本"):"")+$"  ·  HDR  ·  {p.videos} 段视频";
        if(p.error=="" && p.width>0)Info.Text+="  ·  "+(p.result!=""&&!original?$"{p.resultWidth} × {p.resultHeight}":p.Geometry(0));
        if(p.tested!=null && p.result=="")Info.Text=MB(p.size)+"  ·  "+p.measurement.Split('\n')[0];
        Info.ToolTip=Info.Text;Info.TextWrapping=TextWrapping.NoWrap;Info.TextTrimming=TextTrimming.CharacterEllipsis;
        if(p.tested!=null && p.result=="")Info.ToolTip=p.measurement;
        if(p.result!=""){
            if(p.Excess>0&&!original)Info.Text=p.ExactBytes+"  ·  "+Info.Text;
            Info.ToolTip=p.Tip;
        }
        if(p.hash=="")return;
        bool before=original||p.result=="";
        var cached=before?beforeImage:afterImage;
        if(cached!=null){Picture.Source=cached;return;}
        try{
            using var f=DisplayPayload(before?p.path:p.result,before?p.sizes[0]:p.resultPrimary);
            var pixels=ReadStill(f,p.orientation,scale==1?1500:0);
            Picture.Source=pixels;if(before)beforeImage=pixels;else afterImage=pixels;
        }catch(Exception ex){Say("无法预览 · "+ex.Message);}
    }
    void ShowBefore(object s,MouseButtonEventArgs e)=>RefreshPhoto(true);
    void ShowAfter(object s,RoutedEventArgs e)=>RefreshPhoto();
    void CompareKey(object s,KeyEventArgs e){if(e.Key==Key.Space&&!e.IsRepeat)RefreshPhoto(e.IsDown);}
}
