using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace Luma;

public partial class Shell {
    public partial record Recipe {
        // Values are a whole pixel, a thousandth of one percent or 0.001 MP.
        // The original dimensions are those of the encoded JPEG, before EXIF rotation.
        public bool Resizing()=>rule!=0 || edge!=0;
        public bool SizeValid(){
            if(Resizing()&&(locked&3)!=0)return false;
            if(rule==0)return first==0&&second==0&&(edge==0?!EnhanceHighlights():edge is >=1280 and <=8192);
            if(edge!=0||first<1)return false;
            return rule switch{
                1 or 5=>first<=99999&&second is >=1 and <=99999,
                2=>first<=99999&&second==0,
                3=>first<=100000&&second==0,
                4=>first<=999999&&second==0,
                _=>false
            };
        }
        public static string Fraction(int value)=>(value/1000m).ToString("0.###",CultureInfo.InvariantCulture);
        public string GeometryLabel()=>rule switch{
            5=>$"随横竖 ≤ {first} × {second}",1=>$"宽高 ≤ {first} × {second}",2=>$"短边 ≤ {first} px",
            3=>$"长边 {Fraction(first)}%",4=>$"像素 ≤ {Fraction(first)} MP",
            _=>edge>0?$"长边 ≤ {edge} px":"原分辨率"
        };
        public static int Quantity(string text,bool fraction){
            var s=text.Trim().Replace(',','.');
            if(!fraction)return Regex.IsMatch(s,@"^[0-9]{1,5}$")?int.Parse(s,CultureInfo.InvariantCulture):0;
            if(!Regex.IsMatch(s,@"^(?:[0-9]{1,3}(?:[.][0-9]{1,3})?|[.][0-9]{1,3})$"))return 0;
            return (int)(decimal.Parse(s,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture)*1000);
        }
        public int EdgeFor(int width,int height) {
            if(!SizeValid())throw new ArgumentException("请检查照片尺寸与锁定设置");
            if(rule==0)return edge;
            int max=Math.Max(width,height);
            if(Math.Min(width,height)<32 || max>8192 || ((width|height)&1)!=0 || (long)width*height>27000000)
                throw new ArgumentException("原片不支持尺寸换算，请保留原分辨率");
            bool Fits(int w,int h)=>rule switch{
                1=>w<=first && h<=second,
                5=>Math.Max(w,h)<=Math.Max(first,second)&&Math.Min(w,h)<=Math.Min(first,second),
                2=>Math.Min(w,h)<=first,
                3=>Math.Max(w,h)*100000L<=max*(long)first,
                4=>w*(long)h<=first*1000L,
                _=>throw new ArgumentException("尺寸设置无效")
            };
            if(Fits(width,height))return 0;
            int Fit(int dim,int cap)=>2*((dim*cap+max)/(2*max));
            int lo=640,hi=max/2-1,best=0;
            while(lo<=hi){
                int trial=(lo+hi)/2,px=trial*2;
                if(Fits(Fit(width,px),Fit(height,px))){best=px;lo=trial+1;}
                else hi=trial-1;
            }
            if(best==0||Math.Min(Fit(width,best),Fit(height,best))<32)
                throw new ArgumentException("本张无法满足尺寸，缩图长边至少 1280 px，短边至少 32 px");
            return best;
        }
        public Recipe ForFile(int width,int height){
            if(!Valid())throw new ArgumentException("请检查尺寸与压缩设置");
            if(rule==0)return this;
            int cap=EdgeFor(width,height);
            return this with {edge=cap,adaptive=cap==0?adaptive&~2:adaptive,rule=0,first=0,second=0};
        }
        // Never send a batch rule or extended fields to the shared engine.
        public string EngineJson(int width,int height)=>JsonSerializer.Serialize(ForFile(width,height));
        public (int[] Values,int Reserve,int Room,int Budget) Initial(int bytes,int[] sizes){
            if(mode==2||sizes.Length!=4||sizes[2]<=0||sizes.Any(n=>n<0)||(long)bytes<sizes.Sum(n=>(long)n))
                throw new ArgumentException("无法核对照片组成");
            int reserve=bytes-sizes.Sum()+128;
            int budget=ratio>0?Math.Clamp(Limit(bytes),500000,64000000):target;
            double movie=motion/100d,gain=hdr/100d,primary=sizes[3]==0?1:main>0?main/100d:(double)sizes[2]/(sizes[2]+sizes[3]);
            double[] weights=[(1-movie)*(1-gain),(1-movie)*gain,movie*primary,movie*(1-primary)];
            int available=budget-reserve;
            int[] parts=new int[4];
            for(int i=0;i<4;i++)if(sizes[i]==0||(locked&(1<<i))!=0){
                weights[i]=0;available-=sizes[i];parts[i]=sizes[i];
            }
            int room=available;
            for(int pass=0;pass<4;pass++){
                double sum=0;
                foreach(double weight in weights)sum+=weight;
                if(sum<=0)break;
                bool repeat=false;
                for(int i=0;i<4;i++)if(weights[i]>0){
                    parts[i]=Math.Max(0,(int)Math.Round(available*weights[i]/sum,MidpointRounding.AwayFromZero));
                    if(parts[i]>=sizes[i]){
                        parts[i]=sizes[i];available-=sizes[i];weights[i]=0;
                        repeat=true;break;
                    }
                }
                if(!repeat)break;
            }
            return (parts,reserve,room,budget);
        }
    }
    int editRule;
    static string RuleName(int kind)=>kind switch{
        1 or 5=>"宽高上限",2=>"短边上限",3=>"长边比例",4=>"像素上限",_=>"长边上限"
    };
    // Keep unfinished entries while trying another unit, only within this dialog.
    readonly string[] ruleInputs=new string[5];
    string boxHeight;
    void LoadRule(Recipe r){
        editRule=r.rule==5?1:r.rule;
        RuleAuto.IsChecked=r.rule==5;
        ruleInputs[0]="";ruleInputs[1]="2560";ruleInputs[2]="1440";ruleInputs[3]="75";ruleInputs[4]="6";
        boxHeight=editRule==1?r.second.ToString(CultureInfo.InvariantCulture):"1920";
        if(editRule>0)ruleInputs[editRule]=editRule>=3?Recipe.Fraction(r.first):r.first.ToString(CultureInfo.InvariantCulture);
        RuleFirst.Text=ruleInputs[editRule];
        RuleSecond.Text=boxHeight;
    }
    void PickRule(object sender,RoutedEventArgs e){
        int k=int.Parse((string)((Button)sender).Tag);
        if(editRule==k)return;
        filling=true;
        ruleInputs[editRule]=RuleFirst.Text;
        if(editRule==1)boxHeight=RuleSecond.Text;
        editRule=k;
        RuleFirst.Text=ruleInputs[k];
        RuleSecond.Text=boxHeight;
        filling=false;
        EditorChanged(null,null);
    }
    void UpdateRule(Recipe r){
        ShowScope(r);
        PaintChoices(SizeOptions,editRule);
        StaticEdge.Visibility=editRule==0?Visibility.Visible:Visibility.Collapsed;
        DynamicEdge.Visibility=editRule!=0?Visibility.Visible:Visibility.Collapsed;
        RuleAuto.Visibility=RuleSecond.Visibility=RuleCross.Visibility=editRule==1?Visibility.Visible:Visibility.Collapsed;
        RuleQuantity.Text=RuleName(editRule);
        System.Windows.Automation.AutomationProperties.SetName(RuleFirst,editRule==1?"文件宽度上限":RuleName(editRule));
        RuleUnit.Text=editRule switch{3=>"%",4=>"MP",_=>"px"};
        RuleExplanation.Text=editRule switch{
            1=>RuleAuto.IsChecked==true?"较长的上限跟随照片长边，不旋转照片。":"按文件像素方向，同时限制宽和高。保持原比例，不裁剪。",
            2=>"统一限制较短的一边，按横竖构图逐张换算。",
            3=>"相对每张原片计算。长边 50% 约为原图 25% 的像素。最多三位小数。",
            4=>"1 MP 是一百万像素，和文件体积 MB 不同。最多三位小数。",
            _=>"长边上限为 1280–8192 像素，两边取偶数。视频尺寸不变。"
        }+(editRule==0?"":" 不放大。缩到长边 1280 仍无法满足时跳过。");
        RulePreview.Visibility=Visibility.Collapsed;
        if(r.Resizing()&&r.SizeValid()&&Current is {width:>0,height:>0} image){
            RulePreview.Visibility=Visibility.Visible;
            try{
                int cap=r.EdgeFor(image.width,image.height);
                int max=Math.Max(image.width,image.height);
                int Fit(int n)=>cap==0||cap>=max?n:2*((n*(cap&~1)+max)/(max*2));
                int w=Fit(image.width),h=Fit(image.height);
                double percent=100d*w*h/(image.width*image.height);
                RulePreview.Foreground=navy;
                RulePreview.Text=$"本张 {image.Geometry(0)} → {w} × {h}\n增益图 {w/2} × {h/2}    ·    保留 {percent:0.0}% 像素";
                if(r.EnhanceHighlights()){
                    if(w==image.width&&h==image.height)RulePreview.Text+="\n本张不缩小，高光优化不会生效。";
                    else if(image.profile==true)RulePreview.Text+="\n本张匹配高光优化所需的参数。";
                    else{
                        RulePreview.Foreground=amber;
                        RulePreview.Text+=image.profile==false?"\n本张参数不匹配，请关闭高光优化。":"\n未能核对高光参数，请先试算。";
                    }
                }
            }catch(ArgumentException ex){
                RulePreview.Foreground=amber;
                RulePreview.Text=ex.Message+"，会跳过本张。";
            }
        }
        InitialPlan.Visibility=Visibility.Collapsed;
        if(r.mode==2||!r.Valid()||Current is not {sizes.Length:4,size:>0} p||p.sizes[2]<=0)return;
        var (parts,reserve,room,budget)=r.Initial(p.size,p.sizes);
        InitialBars.ColumnDefinitions.Clear();InitialBars.Children.Clear();InitialParts.Children.Clear();
        InitialPlan.Visibility=Visibility.Visible;
        InitialTitle.Text="本张初始分配   ·   "+Exact(budget)+" MB";
        for(int i=0;i<4;i++){
            if(p.sizes[i]==0)continue;
            int col=InitialBars.ColumnDefinitions.Count;
            InitialBars.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(parts[i],GridUnitType.Star)});
            var rect=new Border{Background=trialColors[i],CornerRadius=new CornerRadius(3),Margin=new Thickness(1,0,1,0)};
            Grid.SetColumn(rect,col);InitialBars.Children.Add(rect);
            var label=new TextBlock{FontSize=12,Foreground=navy,TextWrapping=TextWrapping.Wrap};
            label.Inlines.Add(new System.Windows.Documents.Run("● "){Foreground=trialColors[i]});
            label.Inlines.Add(partsLabel[i]+$"  {parts[i]/1e6:0.000}"+((r.locked&(1<<i))!=0?"  锁定":""));
            InitialParts.Children.Add(label);
        }
        bool low=room<=0||r.Limit(p.size)<=budget-room;
        InitialNote.Foreground=low?amber:slate;
        bool shrink=false;
        try{
            int cap=r.EdgeFor(p.width,p.height);
            shrink=cap>0&&cap<Math.Max(p.width,p.height);
        }catch(ArgumentException){InitialNote.Text="本张无法满足所选尺寸。";return;}
        if(NoReduction(r,p.size,shrink)){
            InitialNote.Text="本张已小于目标，无需再次压缩。要继续减小可降低目标或缩图。";
            return;
        }
        InitialNote.Text=(budget!=r.Limit(p.size)?"初始预算限 0.5–64 MB。":
            low?"锁定项及封装已用完预算。":$"封装预留约 {reserve/1000d:0.0} kB，音频计入主视频。")+"实际大小请试算。";
    }
}
