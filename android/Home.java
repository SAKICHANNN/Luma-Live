package studio.luma.live;

import android.app.*;
import android.content.*;
import android.graphics.*;
import android.graphics.drawable.*;
import android.net.Uri;
import android.os.Bundle;
import android.view.*;
import android.widget.*;

import java.io.*;
import java.util.*;
import java.util.concurrent.*;
import static studio.luma.live.Codec.*;
import static studio.luma.live.Recipe.*;
import static studio.luma.live.Imaging.preview;

public class Home extends Activity {
    static final int INK=0xff172948, NOTE=0xff40577a, BLUE=0xff3157e6;
    static final int[] COLORS={0xff325ee6,0xff9860e6,0xff0095ac,0xffdc6a90};
    final ExecutorService worker=Executors.newSingleThreadExecutor();
    final ArrayList<Uri> items=new ArrayList<>();
    // Start may reattach the same application-scoped receipts during recreation.
    Map<String,Storage.Receipt> saved=Collections.synchronizedMap(new HashMap<>());
    int index;
    LinearLayout expertSurface;
    TextView brand;
    int[] options,common;
    Map<Uri,int[]> individual=new HashMap<>();
    SharedPreferences prefs;
    // Preserve downgrade paths. Older installs can still read their last settings.
    String setting(String name){
        String key=name+"-045";
        return prefs.getString(prefs.contains(key)?key:name,"");
    }
    Storage files;
    boolean busy,cancellable,originalShown;
    volatile boolean cancelled,closed,paused;
    boolean inBatch,stopped;
    final Object pauseGate=new Object();
    TextView info,status,counter,heading,plan,amount,modeLabel,detail;
    Button choose,make,save,play,sub,prev,next,compare,tune,batch,preflight,stop,pause,report;
    final Button[] levels=new Button[4];
    ProgressBar bar;
    ScrollView scroll;
    ImageView photo;
    Live live,copy;
    Bitmap before,after;
    byte[] sourceHash,previewHash;
    int[] resultStats;
    int intact;
    Dialog dialog;
    Trials trials;
    BatchTrial rehearsal;
    final BatchTrial.Memory trialMemory=new BatchTrial.Memory();
    boolean background;
    private boolean protectSingle;
    private java.lang.ref.WeakReference<CheckBox> keepChoice;
    java.lang.ref.WeakReference<Button> releaseButton;
    Button trySizes;
    LinearLayout nav,clips,modes;
    Allocation budget;
    int dp(int n){return Math.round(n*getResources().getDisplayMetrics().density);}
    GradientDrawable glass(boolean accent){
        GradientDrawable d=new GradientDrawable(GradientDrawable.Orientation.TL_BR,accent?
            new int[]{0xff3481f6,0xff3750eb,0xff6953de}:new int[]{0xf5ffffff,0x92fbfdff,0xd3ffffff});
        d.setCornerRadius(dp(23));d.setStroke(dp(1),accent?0xbbf0fbff:0xffffffff);return d;
    }
    LinearLayout stack(boolean row){
        LinearLayout l=new LinearLayout(this);l.setOrientation(row?0:1);
        if(row)l.setGravity(Gravity.CENTER_VERTICAL);
        return l;
    }
    void add(LinearLayout l,View v,int height,int gap){
        boolean row=l.getOrientation()==0;
        LinearLayout.LayoutParams p=new LinearLayout.LayoutParams(row?0:-1,height<0?height:dp(height),row?1:0);
        if(row)p.leftMargin=dp(gap);else p.topMargin=dp(gap);
        l.addView(v,p);
    }
    TextView label(String s,int size,boolean bold){
        TextView v=new TextView(this);v.setText(s);v.setTextSize(size);v.setTextColor(bold?INK:NOTE);
        v.setTypeface(Typeface.create("sans-serif",bold?Typeface.BOLD:Typeface.NORMAL));
        v.setLineSpacing(dp(2),1);return v;
    }
    void style(Button b,boolean accent){
        b.setBackground(new RippleDrawable(android.content.res.ColorStateList.valueOf(0x263047a7),glass(accent),null));
        b.setTextColor(accent?Color.WHITE:INK);
    }
    Button button(String s,View.OnClickListener click){
        Button b=new Button(this);b.setText(s);b.setTextSize(14);b.setAllCaps(false);
        b.setMinimumWidth(0);b.setMinWidth(0);b.setMinimumHeight(0);b.setMinHeight(0);
        b.setPadding(dp(3),0,dp(3),0);b.setStateListAnimator(null);
        style(b,false);b.setOnClickListener(click);return b;
    }
    // Preserve the default row height, but allow enlarged text to wrap.
    int flexible(TextView text,int minDp){
        if(getResources().getConfiguration().fontScale<=1f)return minDp;
        text.setMinHeight(dp(minDp));
        return ViewGroup.LayoutParams.WRAP_CONTENT;
    }
    void action(LinearLayout row,Button button,int minDp,int gap){
        add(row,button,flexible(button,minDp),gap);
    }
    int textHeight(TextView text,int minDp){
        int height=flexible(text,minDp);
        return height<0?height:dp(height);
    }
    LinearLayout panel(){
        LinearLayout l=stack(false);l.setBackground(glass(false));l.setPadding(dp(14),dp(14),dp(14),dp(14));return l;
    }
    @Override public void onCreate(Bundle state){
        super.onCreate(state);
        files=new Storage(getApplicationContext());
        prefs=getSharedPreferences("recipes03",MODE_PRIVATE);
        common=decode(setting("current"));options=common;
        getWindow().getDecorView().setSystemUiVisibility(View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR|View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR);
        getWindow().setStatusBarColor(0xffc8e1ff);getWindow().setNavigationBarColor(0xffede8fe);
        FrameLayout root=new FrameLayout(this);
        ImageView air=new ImageView(this);air.setImageResource(R.drawable.air);air.setScaleType(ImageView.ScaleType.CENTER_CROP);
        root.addView(air,-1,-1);
        LinearLayout surface=expertSurface=stack(false);
        root.addView(surface,new FrameLayout.LayoutParams(-1,-1,Gravity.CENTER_HORIZONTAL));
        surface.setOnApplyWindowInsetsListener((v,in)->{
            v.setPadding(in.getSystemWindowInsetLeft(),in.getSystemWindowInsetTop(),in.getSystemWindowInsetRight(),in.getSystemWindowInsetBottom());return in;
        });
        scroll=new ScrollView(this);surface.addView(scroll,new LinearLayout.LayoutParams(-1,0,1));
        LinearLayout main=stack(false);scroll.addView(main);main.setPadding(dp(14),dp(9),dp(14),dp(14));
        LinearLayout header=stack(true);add(main,header,-2,0);
        ImageView icon=new ImageView(this);icon.setImageResource(R.drawable.luma);header.addView(icon,dp(38),dp(38));
        brand=label("Luma",27,true);
        add(header,brand,-2,9);
        choose=button("＋  选照片",v->pick());header.addView(choose,dp(111),textHeight(choose,48));
        LinearLayout top=panel();add(main,top,-2,12);
        FrameLayout stage=new FrameLayout(this);stage.setBackground(glass(false));stage.setClipToOutline(true);add(top,stage,188,0);
        photo=new ImageView(this);photo.setScaleType(ImageView.ScaleType.FIT_CENTER);photo.setImageResource(R.drawable.hero);
        stage.addView(photo,new FrameLayout.LayoutParams(dp(166),dp(125),Gravity.CENTER));
        photo.setOnClickListener(v->{if(!busy){if(live==null)pick();else enlarge();}});
        heading=label("让实况照片轻一点",19,true);add(top,heading,-2,10);
        info=label("选择 OPPO 实况 JPG，可一次选择多张。",14,false);add(top,info,-2,4);
        nav=stack(true);add(top,nav,-2,8);
        prev=button("上一张",v->load(index-1));next=button("下一张",v->load(index+1));
        counter=label("0 / 0",14,true);counter.setGravity(Gravity.CENTER);
        action(nav,prev,46,0);add(nav,counter,flexible(counter,46),0);action(nav,next,46,0);
        clips=stack(true);add(top,clips,-2,7);
        play=button("▶  主视频",v->movie(false));sub=button("▶  副视频",v->movie(true));
        compare=button("看原片",v->{originalShown=!originalShown;showPhoto();});
        action(clips,play,47,0);action(clips,sub,47,6);action(clips,compare,47,6);
        LinearLayout bottom=panel();add(main,bottom,-2,12);
        LinearLayout head=stack(true);add(bottom,head,-2,0);
        modeLabel=label("",15,true);add(head,modeLabel,-2,0);
        amount=label("",24,true);amount.setTextColor(BLUE);amount.setGravity(Gravity.END|Gravity.CENTER_VERTICAL);
        amount.setOnClickListener(v->{if(!busy)editSize();});
        head.addView(amount,dp(166),textHeight(amount,48));
        modes=stack(true);add(bottom,modes,-2,5);
        for(int i=0;i<4;i++){
            int k=i;
            levels[i]=button(new String[]{"2 MB","3 MB","4 MB","自定"}[i],v->{
                if(k==3){editSize();return;}
                int[] changed=options.clone();changed[TARGET]=(k+2)*1000000;changed[RATIO]=0;apply(changed);
            });
            action(modes,levels[i],47,i==0?0:5);
        }
        plan=label("",13,false);add(bottom,plan,-2,9);
        LinearLayout adjust=stack(true);add(bottom,adjust,-2,8);
        tune=button("压缩选项  ›",v->new Tuner(this));
        action(adjust,tune,47,0);
        trySizes=button("同图试算  ›",v->{
            if(busy||live==null)return;
            if(trials==null)trials=new Trials(this);
            trials.show();
        });
        action(adjust,trySizes,47,7);
        budget=new Allocation();add(bottom,budget,9,10);
        detail=label("",13,false);add(bottom,detail,-2,8);
        report=button("查看保留明细  ›",v->receipt());action(bottom,report,46,9);
        preflight=button("检查整批尺寸与设置  ·  不编码",v->ReviewSheet.start(this));action(main,preflight,48,12);
        batch=button("批量处理",v->confirmBatch());action(main,batch,48,7);
        add(main,label("仅在本机处理，副本存入 Pictures/Luma。保留文件内的声音、拍摄信息和可读取的位置。OPPO 相册兼容性待真机确认。",12,false),-2,11);
        LinearLayout dock=panel();
        LinearLayout.LayoutParams place=new LinearLayout.LayoutParams(-1,-2);
        place.setMargins(dp(12),dp(3),dp(12),dp(9));surface.addView(dock,place);
        status=label("原片只读  ·  先预览，再保存副本",13,true);
        status.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        add(dock,status,-2,0);
        bar=new ProgressBar(this,null,android.R.attr.progressBarStyleHorizontal);
        bar.setIndeterminate(true);add(dock,bar,6,6);
        LinearLayout actions=stack(true);add(dock,actions,-2,9);
        make=button("生成预览",v->compress());save=button("保存副本",v->publish());style(save,true);
        stop=button("取消处理",v->cancel());
        pause=button("暂停",v->{
            synchronized(pauseGate){paused=!paused;pauseGate.notifyAll();}
            pause.setText(paused?"继续":"暂停");
            status.setText(paused?"处理完当前照片后暂停":"正在继续…");
        });
        action(actions,make,49,0);action(actions,save,49,7);action(actions,stop,49,0);action(actions,pause,49,7);
        setContentView(root);update();
    }
    void editSize(){
        if(options[MODE]==2||options[RATIO]>0){new Tuner(this);return;}
        Tuner.size(this,options[TARGET],x->{int[] next=options.clone();next[TARGET]=x;next[RATIO]=0;apply(next);});
    }
    void enable(View v,boolean ok){v.setEnabled(ok);v.setAlpha(ok?1f:.48f);}
    static String key(byte[] hash,int[] o){return Arrays.toString(hash)+":"+serialize(o);}
    boolean singleSetting(){
        return items.size()>1 && individual.containsKey(items.get(index));
    }
    void apply(int[] updated){apply(updated,singleSetting());}
    void apply(int[] updated,boolean own){
        if(busy)return;
        own=own && items.size()>1;
        boolean changed=!Arrays.equals(updated,options);
        if(!changed && own==singleSetting())return;
        trialMemory.clear();
        rehearsal=null;
        options=updated.clone();
        if(own)individual.put(items.get(index),options);
        else{
            if(!items.isEmpty())individual.remove(items.get(index));
            common=options;
            prefs.edit().putString("current-045",serialize(common)).apply();
        }
        if(changed)reset();
        update();
        String scope=own?"仅本张":"统一设置";
        status.setText(live==null?"已记住选项  ·  请选择实况照片":scope+"已更新"+(changed?"，请重新预览":""));
    }
    void update(){
        boolean ok=!busy&&live!=null,working=busy&&cancellable;
        nav.setVisibility(items.size()>1?View.VISIBLE:View.GONE);
        clips.setVisibility(live==null?View.GONE:View.VISIBLE);
        sub.setVisibility(live!=null&&live.sub>0?View.VISIBLE:View.GONE);
        compare.setVisibility(copy==null?View.GONE:View.VISIBLE);
        batch.setVisibility(items.size()>1?View.VISIBLE:View.GONE);
        preflight.setVisibility(batch.getVisibility());enable(preflight,!busy);
        batch.setText("批量处理 "+items.size()+" 张"+(individual.isEmpty()?"…":"  ·  "+individual.size()+" 张单独设置"));
        choose.setText(items.isEmpty()?"＋  选照片":"重新选择");
        style(choose,items.isEmpty());
        photo.setContentDescription(live==null?"选择实况照片":"放大查看和比较照片");
        Storage.Receipt prior=copy==null?null:saved.get(key(sourceHash,options));
        enable(choose,!busy);enable(make,ok);enable(save,ok&&copy!=null);
        enable(prev,!busy&&index>0);enable(next,!busy&&index+1<items.size());
        enable(play,ok);enable(sub,ok&&live.sub>0);enable(compare,ok&&after!=null);
        enable(tune,!busy);enable(trySizes,ok);enable(amount,!busy);enable(batch,!busy);
        bar.setVisibility(busy?View.VISIBLE:View.GONE);
        make.setVisibility(working?View.GONE:View.VISIBLE);save.setVisibility(working?View.GONE:View.VISIBLE);
        stop.setVisibility(working?View.VISIBLE:View.GONE);enable(stop,!cancelled);
        pause.setVisibility(working&&inBatch?View.VISIBLE:View.GONE);
        pause.setText(paused?"继续":"暂停");enable(pause,!cancelled);
        make.setText(copy==null?"生成预览":"重新预览");
        save.setText(copy!=null&&files.awaiting(key(sourceHash,options))?"核对保存结果":
            prior==null?"保存副本":samePreview(prior)?"查看已存副本":"已有同方案副本");
        style(make,copy==null&&live!=null);
        boolean fixed=options[MODE]==2;
        modes.setVisibility(fixed?View.GONE:View.VISIBLE);
        modeLabel.setText(fixed?"按画质":options[MODE]==1?"严格上限":"目标大小");
        amount.setText(fixed?"质量设置  ›":sizeLabel(options));
        amount.setContentDescription(fixed?"调整画质":"自定大小 "+sizeLabel(options));
        int preset=options[RATIO]==0&&options[TARGET]%1000000==0?options[TARGET]/1000000-2:3;
        for(int i=0;i<4;i++){enable(levels[i],!busy);style(levels[i],i==(preset<0||preset>2?3:preset));}
        plan.setText((singleSetting()?"仅本张  ·  ":"")+summary(options));
        counter.setText(items.isEmpty()?"0 / 0":(index+1)+" / "+items.size());
        if(live!=null)showPhoto();
        budget.setVisibility(copy==null?View.GONE:View.VISIBLE);
        report.setVisibility(copy==null?View.GONE:View.VISIBLE);enable(report,ok&&copy!=null);
        budget.invalidate();
        detail.setTextColor(NOTE);
        if(copy==null){
            int n=lockedSize(options,live);
            String hint=geometry(options)+"  ·  10 位 HLG  ·  保留声音";
            if(n>0 && options[LOCKED]!=0)hint="锁定部分约 "+mb(n)+(fixed?"":"，其余部分自动分配");
            if(!fixed && options[RATIO]>0 && live!=null)hint="本张目标 "+mb(target(options,live.data.length))+"  ·  按原片比例";
            if(!fixed && live!=null && n>=target(options,live.data.length)){
                detail.setTextColor(0xff934117);
                hint="锁定部分约 "+mb(n)+"，已达目标，请调整保留项。";
            }
            detail.setText(hint);
        }else{
            detail.setText("主图 "+mb(copy.base)+"   ·   HDR "+mb(copy.gain)+"\n主视频 "+mb(copy.main)+(copy.sub==0?"":"   ·   副视频 "+mb(copy.sub)));
        }
    }
    final class Allocation extends View {
        final Paint paint=new Paint(Paint.ANTI_ALIAS_FLAG);
        final int[] measured;
        final int maximum;
        Allocation(){this(null,0);}
        Allocation(int[] parts,int limit){super(Home.this);measured=parts;maximum=limit;}
        @Override protected void onDraw(Canvas c){
            if(copy==null && measured==null)return;
            int[] parts=measured==null?copy.spans():measured;
            float total=measured==null?copy.base+copy.gain+copy.main+copy.sub:maximum;
            float x=0;
            for(int i=0;i<4;i++){
                float right=x+(float)parts[i]*getWidth()/total;
                paint.setColor(COLORS[i]);
                if(right>x+2)c.drawRoundRect(x,0,right-2,getHeight(),getHeight()/2f,getHeight()/2f,paint);
                x=right;
            }
        }
    }
    void showPhoto(){
        if(live==null)return;
        boolean src=originalShown||copy==null;
        photo.setImageBitmap(src?before:after);
        compare.setText(src?"看副本":"看原片");
        if(copy==null){
            heading.setText(mb(live.data.length)+"   ·   原片");
            info.setText("HDR 增益图  ·  "+(live.sub>0?"双视频":"单视频")+"  ·  点照片放大");
        }else{
            int savedPct=Math.round(100f*(live.data.length-copy.data.length)/live.data.length);
            heading.setText(mb(live.data.length)+"   →   "+mb(copy.data.length));
            info.setText((src?"原片":"副本")+"  ·  节省 "+savedPct+"%  ·  点照片对比细节");
        }
    }
    boolean samePreview(Storage.Receipt receipt){
        return receipt!=null && previewHash!=null && java.security.MessageDigest.isEqual(receipt.digest,previewHash);
    }
    void reset(){after=null;copy=null;previewHash=null;resultStats=null;intact=0;originalShown=false;if(live!=null)showPhoto();}
    void pick(){
        Intent i=new Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE).setType("image/jpeg");
        i.putExtra(Intent.EXTRA_ALLOW_MULTIPLE,true);i.putExtra(Intent.EXTRA_LOCAL_ONLY,true);
        try{startActivityForResult(i,10);}catch(ActivityNotFoundException e){status.setText("系统文件选择器不可用");}
    }
    @Override protected void onActivityResult(int req,int res,Intent data){
        super.onActivityResult(req,res,data);
        if(req!=10||res!=RESULT_OK||data==null)return;
        LinkedHashSet<Uri> uris=new LinkedHashSet<>();
        if(data.getClipData()!=null){
            ClipData c=data.getClipData();
            for(int i=0;i<c.getItemCount();i++){
                Uri candidate=c.getItemAt(i)==null?null:c.getItemAt(i).getUri();
                if(candidate==null){
                    status.setText("选片中有无法读取的项目，原清单未变。请重新选择");
                    return;
                }
                uris.add(candidate);
            }
        }else if(data.getData()!=null)uris.add(data.getData());
        if(uris.isEmpty())return;
        trialMemory.clear();
        rehearsal=null;
        individual.clear();items.clear();items.addAll(uris);load(0);
    }
    interface Work{Runnable run() throws Exception;}
    static String reason(Throwable e){
        // Provider and framework messages can contain a URI, path or location.
        if(e instanceof Storage.Notice)return e.getMessage();
        if(e instanceof IllegalArgumentException){
            String text=e.getMessage();
            if(text==null)return "无法处理这张照片，请重新选择";
            switch(text){
                case "原片或设置与试算时不同，已跳过。请重新试算":
                case "暂存结果的体积上限已变化，请重新试算":
                case "另存结果与试算不一致，已跳过。请重新试算":
                case "已有副本与本次试算不同，未重复另存。请先检查已有副本":
                case "同一原片有副本待核对，请先检查 Pictures/Luma":
                case "暂存已清空，本张未另存，请重试":
                case "高光参数不匹配，请试标准缩放":
                case "尺寸或锁定设置不兼容":
                case "本张设置不适合缩图":
                case "不支持此尺寸设置":
                case "不支持的尺寸设置":
                case "尺寸与锁定冲突或超出范围":
                case "原片不支持尺寸换算，请保留原分辨率":
                case "本张无法满足尺寸，缩图长边至少 1280 px，短边至少 32 px":
                case "无法安全核对照片尺寸，请改用原分辨率":
                case "未找到支持的图像尺寸":
                case "系统无法解码照片，请重新选择原片":
                case "系统解码尺寸与缩放设置不符，未保存":
                case "系统解码后的图像尺寸发生变化，未保存":
                case "系统未能按原参数识别副本增益图，未保存":
                case "不支持此实况格式，或文件不完整":
                case "照片的 XMP 信息不完整，已跳过":
                case "当前设置不会缩小文件，请降低目标或调整保留项":
                case "原图已经很小，未生成副本":
                case "已取消，未保存副本":
                case "已停止对比":
                case "重算结果已变化，请先重置三档再试":
                    return text;
            }
            if(text.matches("另存结果超过本张上限 [0-9]{1,3}(,[0-9]{3}){0,3} 字节，已跳过。请重新试算")||
               text.matches("按当前画质需 [0-9]{1,4}[.][0-9]{3} MB，超出上限。未保存，请提高上限或调整保留项。"))return text;
            return "无法处理这张照片，请重新选择";
        }
        if(e instanceof OutOfMemoryError)return "内存不足，请关闭其他应用后重试";
        if(e instanceof LinkageError)return "未能加载本机编码器，请使用完整的 64 位安装包";
        if(e instanceof SecurityException)return "读取授权已失效，请重新选择文件";
        if(e instanceof IOException)return "文件读写失败，请检查可用空间或重新选择照片";
        return "不支持此实况格式，或文件不完整";
    }
    void task(String msg,boolean cancel,Work action){
        task(msg,cancel,action,false);
    }
    void task(String msg,boolean cancel,Work action,boolean keepPreview){
        if(busy)return;
        busy=true;cancelled=false;cancellable=cancel;status.setText(msg);update();
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        worker.execute(()->{
            Runnable result;
            try{result=action.run();}
            catch(Exception|OutOfMemoryError|LinkageError e){
                trialMemory.clear();
                String why=reason(e);
                result=()->{
                    if(e instanceof Storage.Uncertain){
                        status.setText("保存结果待确认，请先检查 Pictures/Luma");
                        new AlertDialog.Builder(this).setTitle("请先检查副本").setMessage(why)
                            .setPositiveButton("知道了",null).show();
                    }else status.setText(why+(keepPreview?"。仍保留上次预览，设置未变":""));
                };
            }
            Runnable complete=result;
            runOnUiThread(()->{
                if(closed||isDestroyed())return;
                getWindow().clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
                busy=false;cancellable=false;inBatch=false;paused=false;complete.run();update();
            });
        });
    }
    void load(int n){
        if(busy||n<0||n>=items.size())return;
        trials=null;
        index=n;Uri uri=items.get(n);options=individual.getOrDefault(uri,common);live=null;before=null;sourceHash=null;reset();photo.setImageDrawable(null);
        heading.setText("第 "+(n+1)+" 张");info.setText("仅支持 OLive v2 格式");
        scroll.smoothScrollTo(0,0);
        task("正在检查实况结构…",false,()->{
            Live x=new Live(files.read(uri));Bitmap thumb=preview(x,4);
            byte[] hash=Storage.sha(x.data);
            return ()->{
                live=x;sourceHash=hash;before=thumb;photo.setLayoutParams(new FrameLayout.LayoutParams(-1,-1,Gravity.CENTER));
                status.setText("已读取原片  ·  可生成预览");
            };
        });
    }
    Codec encode(Live source,int[] recipe,String prefix){
        System.loadLibrary("luma");
        long[] last={0};
        return new Codec(source,recipe,(i,p)->{
            if(cancelled||closed)return false;
            long now=android.os.SystemClock.elapsedRealtime();
            if(now-last[0]>320){
                last[0]=now;
                String stage=i==4?"校验实况结构":i==2||i==3?(p>=86?"复核":"处理")+names[i]:"优化"+names[i];
                runOnUiThread(()->{if(!closed&&!cancelled&&!paused&&busy)status.setText(prefix+stage+"…");});
            }
            return true;
        });
    }
    void compress(){
        preparePreview(options.clone(),null,false);
    }
    void previewTrial(int[] recipe,Codec result){
        preparePreview(recipe,result,true);
    }
    void preparePreview(int[] recipe,Codec reusable,boolean fromTrial){
        final Live original=live;
        task("正在本机压缩，尚未保存…",true,()->{
            Codec result=reusable!=null?reusable:encode(original,recipe,"");
            Bitmap thumb=preview(result.output,4);
            Imaging.verify(before,thumb,original,result.output);
            String id=key(sourceHash,recipe);
            byte[] hash=Storage.sha(result.output.data);
            Storage.Receipt prior=saved.get(id);
            boolean verified=true;
            try{if(prior!=null&&!files.valid(prior))saved.remove(id);}
            catch(IllegalArgumentException unavailable){verified=false;}
            final boolean known=verified;
            return ()->{
                if(cancelled){status.setText(copy==null?"已取消，未保存副本":"已取消，仍保留上次预览，设置未变");return;}
                if(fromTrial)apply(recipe,items.size()>1);
                copy=result.output;previewHash=hash;after=thumb;originalShown=false;resultStats=result.stats;intact=result.intact;
                int limit=target(recipe,original.data.length);
                boolean over=recipe[MODE]==0&&copy.data.length>limit;
                Storage.Receipt match=saved.get(id);
                status.setText(files.awaiting(id)?"此前保存结果待确认，请先核对":
                    !known?"此前副本暂时无法核验，点右下角可重试":
                    over?"高于目标 "+BatchStats.bytes(copy.data.length-limit)+"  ·  已优先保留画质":
                    samePreview(match)?"这份预览已保存":match!=null?"已有同方案副本，与本次预览不同":"已复核 "+(result.stats[2]+result.stats[3])+" 帧  ·  可节省 "+mb(live.data.length-copy.data.length));
                scroll.smoothScrollTo(0,0);
            };
        },copy!=null);
    }
    void publish(){
        if(stopped||closed||busy||copy==null)return;
        String id=key(sourceHash,options);
        if(files.awaiting(id)){publish(false);return;}
        Storage.Receipt stored=saved.get(id);
        if(stored!=null&&!samePreview(stored)){
            new AlertDialog.Builder(this).setTitle("已有同方案副本")
                .setMessage("此前副本和本次预览的文件内容不同。另存预览会再占用 "+mb(copy.data.length)+"，两份都会保留。")
                .setPositiveButton("另存本次预览",(d,w)->publish(true))
                .setNeutralButton("查看已有副本",(d,w)->publish(false))
                .setNegativeButton("取消",null).show();
        }else publish(false);
    }
    void publish(boolean another){
        if(stopped||closed||busy||copy==null)return;
        Live candidate=copy;Uri original=items.get(index);String id=key(sourceHash,options);
        if(files.awaiting(id)){
            task("正在核对上次保存结果…",false,()->{
                Storage.Receipt recovered=files.reconcile(id,saved);
                return ()->status.setText(samePreview(recovered)?"已核实上次副本，未重复另存":
                    "上次副本已核实，与本次预览不同，未另存");
            });
            return;
        }
        Storage.Receipt stored=saved.get(id);
        if(stored!=null&&!another){
            task("正在核对此前保存的副本…",false,()->{
                if(!files.valid(stored)){
                    saved.remove(id);
                    return ()->status.setText("副本已变化或已移除，可重新另存");
                }
                return ()->{
                    status.setText("已核对副本  ·  "+stored.name);
                    try{
                        startActivity(new Intent(Intent.ACTION_VIEW).setDataAndType(stored.uri,"image/jpeg")
                            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION));
                    }catch(ActivityNotFoundException|SecurityException e){status.setText("请在 Pictures/Luma 中查看 "+stored.name);}
                };
            });
            return;
        }
        task("正在写入新文件并回读校验…",false,()->{
            if(stored!=null && !files.valid(stored)){
                saved.remove(id);
                return ()->status.setText("此前副本已变化或移除，请确认后再另存");
            }
            Storage.Receipt output=files.publish(id,original,sourceHash,candidate,()->closed);
            try{saved.put(id,output);}
            catch(OutOfMemoryError e){return ()->status.setText("副本已保存，内存不足，未记住进度");}
            return ()->status.setText("已保存并校验  ·  "+output.name);
        });
    }
    void receipt(){
        if(copy==null||resultStats==null)return;
        new ReceiptSheet(this,samePreview(saved.get(key(sourceHash,options))));
    }
    String modesLabel(){return Recipe.modes[options[MODE]]+(options[RATIO]>0?" "+options[RATIO]+"%":"");}
    void cancel(){
        trialMemory.clear();
        cancelled=true;enable(stop,false);enable(pause,false);
        synchronized(pauseGate){paused=false;pauseGate.notifyAll();}
        status.setText("正在停止，已保存的副本会保留");
    }
    void waitIfPaused(int count)throws InterruptedException{
        synchronized(pauseGate){
            if(paused&&!closed&&!cancelled)runOnUiThread(()->{
                if(paused&&!closed){getWindow().clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
                    status.setText("已暂停  ·  已处理 "+count+" 张");}
            });
            while(paused&&!closed&&!cancelled)pauseGate.wait();
        }
        runOnUiThread(()->{if(!closed&&busy)getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);});
    }
    void confirmBatch(){
        if(busy || items.size()<2)return;
        if(rehearsal!=null){BatchScopeSheet.open(this,rehearsal);return;}
        confirmAll();
    }
    void confirmAll(){
        if(busy || items.size()<2)return;
        CheckBox resume=new CheckBox(this);
        resume.setText("记住进度，仅续做同一原片和方案");resume.setTextColor(INK);resume.setTextSize(15);
        resume.setChecked(prefs.getBoolean("resume",false));
        LinearLayout controls=stack(false);controls.setPadding(dp(21),dp(4),dp(21),dp(7));
        add(controls,resume,-2,0);
        add(controls,label("仅在本机记录副本编号和校验值，不存照片路径。试算不使用此选项。",12,false),-2,2);
        CheckBox keep=new CheckBox(this);
        keepChoice=new java.lang.ref.WeakReference<>(keep);
        keep.setSaveEnabled(false);keep.setChecked(false);keep.setSingleLine(false);
        keep.setText("暂存试算结果（仅本轮前台内存）");keep.setTextColor(INK);keep.setTextSize(15);
        final long[] permission={0};
        keep.setOnCheckedChangeListener((v,yes)->{
            if(!yes)trialMemory.clear();
            permission[0]=yes?trialMemory.generation():0;
        });
        add(controls,keep,-2,4);
        add(controls,label("挑选另存时可复用部分结果。重试只复用已采用的项，退出前台或内存紧张时清空。",12,false),-2,1);
        String plan=(individual.isEmpty()?"":individual.size()+" 张使用单张设置")+
            (individual.size()==items.size()?"":(individual.isEmpty()?"":"\n")+"统一设置 "+
            (items.size()-individual.size())+" 张  ·  "+summary(common)+(common[MODE]==2?"":"  ·  "+sizeLabel(common)));
        BatchStart.show(this,controls,plan,
            ()->beginTrial(permission[0]),()->trialMemory.clear(),()->{
                if(stopped||closed||busy||background)return;
                prefs.edit().putBoolean("resume",resume.isChecked()).apply();
                batch(resume.isChecked(),false);
            });
    }
    void batch(boolean resume,boolean trial){
        if(background||stopped||closed||busy)return;
        trialMemory.clear();
        protectSingle=false;
        if(trials!=null)trials.release();
        runBatch(resume,trial,null);
    }
    void beginTrial(long permission){
        if(stopped||closed||busy||background)return;
        if(trials!=null&&permission==0)trials.release();
        int reserved=trials==null?0:trials.cachedBytes();
        // A full single-photo reservation leaves no reusable batch bytes. It
        // must still win over the subsequent filtered export's scratch space.
        protectSingle=reserved>0&&permission!=0;
        trialMemory.begin(permission,reserved);
        runBatch(false,true,null);
    }
    boolean currentTrial(BatchTrial candidate){
        return !busy&&!closed&&candidate!=null&&candidate==rehearsal&&
            candidate.matches(items,individual,common);
    }
    void filtered(boolean resume,BatchTrial.Selection selection){
        if(background||stopped||closed||busy)return;
        if(selection==null||!selection.current(rehearsal)||!currentTrial(rehearsal)){
            trialMemory.clear();
            status.setText("没有有效的筛选结果，请重新批量试算");return;
        }
        // Whole and hand-picked ranges share this gate. Same-plan receipts
        // still go through reconcile before any new output is created.
        for(int p=0;p<selection.size();p++){
            int i=selection.index(p);
            String id=rehearsal.measuredKey(i);
            if(!files.awaiting(id)&&files.awaitingSource(id)){
                status.setText("第 "+(i+1)+" 张有待核对的副本，请先检查 Pictures/Luma");
                return;
            }
        }
        prefs.edit().putBoolean("resume",resume).apply();
        if(trials!=null&&!protectSingle&&trialMemory.ticket()==0)trials.release();
        runBatch(resume,false,selection);
    }
    private void runBatch(boolean resume,boolean trial,BatchTrial.Selection selection){
        if(trial)rehearsal=null;
        ArrayList<Uri> sources=new ArrayList<>(items);
        ArrayList<int[]> recipes=new ArrayList<>();
        for(Uri uri:sources)recipes.add(individual.getOrDefault(uri,common).clone());
        int total=selection==null?sources.size():selection.size();
        final long token=trialMemory.ticket();
        inBatch=true;
        task(trial?"正在试算，不保存照片…":"准备批量另存…",true,()->{
            long started=android.os.SystemClock.elapsedRealtime();
            BatchStats stats=new BatchStats(total,trial);
            BatchTrial measured=trial?new BatchTrial(sources,recipes):null;
            if(selection!=null)stats.scope=selection.scope.label+"  ·  "+selection.counts();
            try(SavedCopies history=!trial&&resume?new SavedCopies(this):null){
                for(int position=0;position<total&&!cancelled&&!closed;position++){
                    waitIfPaused(position);
                    if(cancelled||closed)break;
                    int i=selection==null?position:selection.index(position);
                    Uri uri=sources.get(i);int[] recipe=recipes.get(i);
                    String prefix=(trial?"试算 ":"另存 ")+(position+1)+" / "+total+
                        (selection==null?"":"  ·  原第 "+(i+1)+" 张")+"  ·  ";
                    try{
                        if(token!=0)trialMemory.checkPressure();
                        Live x=new Live(files.read(uri));byte[] hash=Storage.sha(x.data);
                        if(selection!=null)selection.checkSource(position,uri,recipe,hash);
                        String id=key(hash,recipe);
                        if(trial){
                            if(stats.processed.contains(id)){stats.skipped++;continue;}
                        }else{
                            Storage.Receipt previous=files.reconcile(id,saved);
                            boolean reconciled=previous!=null;
                            if(previous==null)previous=saved.get(id);
                            boolean past=false;
                            if(previous==null && history!=null){
                                try{previous=history.lookup(id);}
                                catch(Exception first){
                                    if(cancelled||closed)break;
                                    try{previous=history.lookup(id);}
                                    catch(Exception retry){
                                        stats.missed++;
                                        stats.error(i,"暂时无法读取续做记录，未重复保存。请稍后重试");
                                        continue;
                                    }
                                }
                                past=previous!=null;
                            }
                            if(reconciled||files.valid(previous)){
                                if(selection!=null)selection.checkPrior(position,previous);
                                stats.skipped++;
                                if(past||reconciled)stats.recovered++;
                                try{
                                    saved.put(id,previous);
                                    if(!past&&history!=null && !history.remember(id,previous))stats.missed++;
                                }catch(OutOfMemoryError|LinkageError low){trialMemory.clear();stats.missed++;break;}
                                catch(Exception cache){stats.missed++;}
                                continue;
                            }
                            saved.remove(id);
                        }
                        if(closed||cancelled)break;
                        Live cached=selection==null||token==0?null:selection.take(trialMemory,token,position,x.data.length);
                        boolean reused=cached!=null;
                        Live result=reused?cached:encode(x,recipe,prefix).output;
                        if(cancelled||closed)break;
                        Imaging.checkPair(x,result);
                        if(cancelled||closed)break;
                        if(selection!=null)selection.checkOutput(position,result.data);
                        if(measured!=null)measured.measure(i,hash,x.data.length,result.data);
                        if(reused&&trialMemory.ticket()!=token)
                            throw new IllegalArgumentException("暂存已清空，本张未另存，请重试");
                        Storage.Receipt receipt=trial?null:files.publish(id,uri,hash,result,
                            ()->cancelled||closed||reused&&trialMemory.ticket()!=token);
                        // Record the commit before any optional cache or history I/O.
                        stats.record(i,id,x.data.length,result.data.length,recipe);
                        if(measured!=null&&token!=0)trialMemory.offer(token,measured,i,result,false);
                        if(reused)stats.reused++;
                        if(receipt!=null){
                            try{
                                saved.put(id,receipt);
                                if(history!=null && !history.remember(id,receipt))stats.missed++;
                            }catch(OutOfMemoryError|LinkageError low){trialMemory.clear();stats.missed++;break;}
                            catch(Exception cache){stats.missed++;}
                        }
                    }catch(Exception|OutOfMemoryError|LinkageError e){
                        if(e instanceof OutOfMemoryError||e instanceof LinkageError)trialMemory.clear();
                        if(e instanceof Storage.Uncertain){stats.uncertain(i,reason(e));break;}
                        if(cancelled||closed)break;
                        stats.error(i,e instanceof Storage.Stopped&&token!=0&&trialMemory.ticket()!=token
                            ?"暂存已清空，本张未另存，请重试":reason(e));
                        if(e instanceof Storage.Rejected || e instanceof OutOfMemoryError || e instanceof LinkageError)break;
                    }
                }
            }
            stats.elapsed=android.os.SystemClock.elapsedRealtime()-started;
            return ()->{
                if(trial)rehearsal=stats.finished>0?measured:null;
                if(cancelled||trial&&rehearsal==null)trialMemory.clear(token);
                String title=stats.title(cancelled);
                status.setText(title+(trial?"  ·  未保存照片":""));
                AlertDialog.Builder summary=new AlertDialog.Builder(this).setTitle(title)
                    .setMessage(stats.details()).setPositiveButton("完成",null);
                if(token!=0)summary.setOnCancelListener(d->trialMemory.clear(token));
                if(trial&&stats.finished>0)summary.setNegativeButton("筛选另存",(a,b)->BatchScopeSheet.open(this,measured));
                if(stats.attention>=0 && stats.attention!=index)summary.setNeutralButton(
                    "查看第 "+(stats.attention+1)+" 张",(a,b)->load(stats.attention));
                summary.show();
            };
        });
    }
    void enlarge(){
        final Live x=live,y=copy;
        task("正在准备对比…",false,()->{
            int scale=Runtime.getRuntime().maxMemory()>=380000000L?1:2;
            Bitmap a=preview(x,scale),b=y==null?null:preview(y,scale);
            if(b!=null)Imaging.verify(a,b,x,y);
            return ()->{status.setText(Imaging.description(b==null?a:b)+"  ·  HDR 观感以设备为准");Viewer.compare(this,a,b,scale);};
        });
    }
    void movie(boolean secondary){
        if(live==null||busy)return;
        boolean original=copy==null||originalShown;
        Live x=original?live:copy;
        Viewer.play(this,x,secondary,(original?"原片":"副本")+"  ·  "+(secondary?"副视频":"主视频"));
    }
    @Override public void onBackPressed(){
        if(busy&&cancellable)cancel();
        else super.onBackPressed();
    }
    @Override protected void onStart(){
        super.onStart();stopped=false;
    }
    @Override protected void onResume(){
        super.onResume();background=false;
    }
    // Main-thread invalidation only. Keep the active picker and its page intact.
    private void releaseBatchMemory(){
        trialMemory.clear();
        CheckBox keep=keepChoice==null?null:keepChoice.get();
        if(keep!=null&&keep.isChecked())keep.setChecked(false);
        Button release=releaseButton==null?null:releaseButton.get();
        if(release!=null){release.setText("暂存已清空");enable(release,false);}
        releaseButton=null;
    }
    @Override protected void onPause(){
        background=true;releaseBatchMemory();super.onPause();
    }
    @Override public void onLowMemory(){
        releaseBatchMemory();super.onLowMemory();
    }
    @Override public void onTrimMemory(int level){
        releaseBatchMemory();super.onTrimMemory(level);
    }
    @Override protected void onStop(){
        stopped=true;releaseBatchMemory();
        if(dialog!=null)dialog.dismiss();
        super.onStop();
    }
    @Override protected void onDestroy(){
        closed=true;cancelled=true;trialMemory.clear();
        synchronized(pauseGate){pauseGate.notifyAll();}
        if(dialog!=null)dialog.dismiss();worker.shutdown();super.onDestroy();
    }
}
