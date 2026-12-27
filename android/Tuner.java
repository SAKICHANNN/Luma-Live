package studio.luma.live;

import android.app.*;
import android.content.DialogInterface;
import android.graphics.*;
import android.graphics.drawable.*;
import android.text.InputType;
import android.view.*;
import android.widget.*;
import java.util.Arrays;
import static studio.luma.live.Codec.*;
import static studio.luma.live.Recipe.*;

final class Tuner {
    final Home h;
    final Dialog d;
    final LinearLayout root,body;
    final ScrollView scroll;
    final Button[] tabs=new Button[4];
    LibraryPage library;
    final TextView summary;
    final Button apply;
    AllocationView estimate;
    // Short-lived input fields belong to this edit only, never to saved presets.
    SizingPane.Draft sizes;
    int[] o;
    int tab;
    boolean own;
    interface Edited {void accept(int[] values);}
    final Edited trial;
    Tuner(Home h){this(h,h.options,null);}
    Tuner(Home h,int[] initial,Edited trial){
        this.h=h;this.trial=trial;o=initial.clone();own=trial==null && h.singleSetting();
        d=new Dialog(h,android.R.style.Theme_Material_Light_Dialog_NoActionBar);
        root=h.stack(false);
        GradientDrawable bg=new GradientDrawable(GradientDrawable.Orientation.TL_BR,
            new int[]{0xffe6f6ff,0xffebebff,0xfffff1fb});
        bg.setCornerRadius(h.dp(30));bg.setStroke(h.dp(1),Color.WHITE);
        root.setBackground(bg);root.setPadding(h.dp(16),h.dp(14),h.dp(16),h.dp(13));
        LinearLayout title=h.stack(true);h.add(root,title,-2,0);
        h.add(title,h.label(trial==null?"压缩选项":"试算方案",22,true),-2,2);
        Button reset=h.button("恢复默认",v->{o=defaults();page(0);});
        int rh=h.flexible(reset,46);
        title.addView(reset,h.dp(94),rh<0?rh:h.dp(rh));
        LinearLayout bar=h.stack(true);h.add(root,bar,-2,h.getResources().getConfiguration().fontScale>1.3f?4:10);
        String[] names={"目标","画质","分配","方案库"};
        for(int i=0;i<tabs.length;i++){
            int k=i;
            tabs[i]=h.button(names[i],v->page(k));
            h.add(bar,tabs[i],h.flexible(tabs[i],46),i==0?0:5);
        }
        Button compactReset=h.button("恢复默认",v->{o=defaults();page(0);});
        compactReset.setVisibility(View.GONE);h.add(bar,compactReset,h.flexible(compactReset,46),5);
        scroll=new ScrollView(h);body=h.stack(false);scroll.addView(body);
        root.addView(scroll,new LinearLayout.LayoutParams(-1,0,1));
        summary=h.label("",13,true);h.add(root,summary,-2,7);
        LinearLayout bottom=h.stack(true);h.add(root,bottom,-2,10);
        apply=h.button("应用设置",v->{
            if(trial==null)h.apply(o,own);else trial.accept(o.clone());
            d.dismiss();
        });h.style(apply,true);
        h.action(bottom,h.button("取消",v->d.dismiss()),49,0);h.action(bottom,apply,49,8);
        d.setContentView(root);
        d.getWindow().setBackgroundDrawable(new ColorDrawable(Color.TRANSPARENT));
        d.getWindow().setDimAmount(.34f);d.setCanceledOnTouchOutside(true);
        d.show();
        new Sheet(h,d,root,title,summary,compactReset);
        page(0);
    }
    void page(int n){
        tab=n;estimate=null;body.removeAllViews();scroll.scrollTo(0,0);
        for(int i=0;i<tabs.length;i++){
            h.style(tabs[i],i==n);tabs[i].setSelected(i==n);
        }
        if(n==0)recipe();else if(n==1)quality();else if(n==2)allocation();else{
            if(library==null)library=new LibraryPage(this);
            library.show();
        }
        refresh();
    }
    void refresh(){
        if(estimate!=null)estimate.update(o);
        int locked=lockedSize(o,h.live);
        boolean over=h.live!=null && o[MODE]!=2 && locked>=target(o,h.live.data.length);
        boolean all=o[LOCKED]==15;
        h.enable(apply,!all);
        boolean compactOwn=trial==null && own && h.getResources().getConfiguration().fontScale>1.3f;
        apply.setText(trial!=null?"用于试算":compactOwn?"仅改本张":own?"仅应用到本张":"应用设置");
        apply.setContentDescription(compactOwn?"仅应用到本张":null);
        summary.setTextColor(over||all?0xff973c19:Home.INK);
        String size=o[MODE]==2?"按画质":sizeLabel(o);
        if(o[RATIO]!=0 && o[MODE]!=2 && h.live!=null)size+=" ≈ "+mb(target(o,h.live.data.length));
        summary.setText(all?"所有内容均已锁定，请至少允许压缩一项":over?"锁定部分约 "+mb(locked)+"，已达到目标":
            size+"   ·   "+(o[LOCKED]==0?geometry(o):"锁定 "+Integer.bitCount(o[LOCKED])+" 项")+"   ·   "+(polish(o)?"余量精修":o[THREADS]+" 线程"));
    }
    void title(String text){h.add(body,h.label(text,16,true),-2,17);}
    void note(String text){h.add(body,h.label(text,13,false),-2,6);}
    interface Pick{void choose(int i);}
    void choices(String[] txt,int selected,Pick action){
        LinearLayout row=h.stack(true);h.add(body,row,-2,9);
        for(int i=0;i<txt.length;i++){
            int k=i;
            Button b=h.button(txt[i],v->action.choose(k));
            b.setTextSize(txt.length>3?13:14);h.style(b,i==selected);h.add(row,b,h.flexible(b,47),i==0?0:5);
        }
    }
    void slider(String label,int which,String suffix,int low){
        LinearLayout row=h.stack(true);h.add(body,row,-2,13);
        h.add(row,h.label(label,15,true),-2,0);
        TextView value=h.label(o[which]+suffix+"  ›",16,true);value.setTextColor(Home.BLUE);value.setGravity(Gravity.CENTER);
        value.setBackground(h.glass(false));value.setContentDescription("点按输入"+label);
        row.addView(value,h.dp(78),h.textHeight(value,39));
        SeekBar sb=new SeekBar(h);sb.setMax(max[which]-low);sb.setProgress(o[which]-low);
        sb.setContentDescription(label);sb.setProgressTintList(android.content.res.ColorStateList.valueOf(Home.BLUE));
        sb.setThumbTintList(android.content.res.ColorStateList.valueOf(Home.BLUE));
        sb.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener(){
            public void onStartTrackingTouch(SeekBar s){}
            public void onStopTrackingTouch(SeekBar s){}
            public void onProgressChanged(SeekBar s,int x,boolean user){
                if(user){o[which]=x+low;value.setText(o[which]+suffix+"  ›");refresh();}
            }
        });
        value.setOnClickListener(v->{
            numeric(h,label,o[which],low,max[which],suffix,n->{
                o[which]=n;sb.setProgress(n-low);value.setText(n+suffix+"  ›");refresh();
            });
        });
        h.add(body,sb,42,0);
    }
    void recipe(){
        if(trial!=null)note("仅修改本档试算方案，原有压缩设置不变。");
        else if(h.items.size()>1){
            choices(new String[]{"统一设置","仅本张"},own?1:0,i->{
                if((i==1)==own)return;
                own=i==1;if(!own)o=h.common.clone();page(0);
            });
            note(own?"本张使用独立方案。切回统一设置可取消。":"适用于没有单独设置的照片，单独设置仅保留在本次选片中。");
        }
        title("压缩方式");
        choices(modes,o[MODE],i->{
            boolean before=polish(o);
            mode(o,i);
            if(before&&!polish(o))Toast.makeText(h,"按画质压缩时已关闭余量精修",Toast.LENGTH_SHORT).show();
            page(0);
        });
        note(new String[]{"接近设定大小，画质下限优先，成品可能略大。","超过上限就停止。不会为达标删帧、去掉声音或切成 SDR。","使用指定的 JPEG 质量和视频 CRF，不限制副本大小。"}[o[MODE]]);
        if(o[MODE]!=2){
            choices(new String[]{"固定 MB","按原片比例"},o[RATIO]==0?0:1,i->{o[RATIO]=i==0?0:30;page(0);});
            if(o[RATIO]==0){
                Button target=h.button("目标大小      "+number(o[TARGET])+" MB     ›",v->size(h,o[TARGET],n->{o[TARGET]=n;page(0);}));
                h.action(body,target,48,10);
            }else{
                slider("保留原大小的比例",RATIO,"%",5);
                note("每张单独计算。编码范围为 0.5 至 64 MB，严格模式仍核对实际百分比上限。");
            }
            h.action(body,h.button("按相册总容量换算  ›",v->budget()),47,8);
        }
        title("原样保留");
        note("保留勾选项的原码流。主图的长度和位置仍会更新。锁定主图或增益图时自动恢复原分辨率。");
        int[] lengths=h.live==null?null:h.live.spans();
        for(int i=0;i<4;i++){
            int k=i;
            CheckBox c=new CheckBox(h);c.setTextColor(Home.INK);c.setTextSize(15);
            c.setText(names[i]+(lengths==null?"":lengths[i]==0?"    本张不含此项":"    "+mb(lengths[i])));
            c.setChecked((o[LOCKED]&(1<<i))!=0);
            c.setOnCheckedChangeListener((b,on)->{
                if(on)o[LOCKED]|=1<<k;else o[LOCKED]&=~(1<<k);
                if(polish(o)&&!canPolish(o)){
                    o[ADAPTIVE]&=3;
                    Toast.makeText(h,"两层图像均已锁定，已关闭余量精修",Toast.LENGTH_SHORT).show();
                }
                if(on && k<=1 && SizeRule.resizing(o)){
                    originalSize(o);
                    Toast.makeText(h,"已恢复原分辨率",Toast.LENGTH_SHORT).show();
                }
                refresh();
            });
            h.action(body,c,47,0);
        }
        title("快捷方案");
        note(trial==null?"可存两套设置，加载后点「应用设置」生效。":"可以加载已保存的设置进行比较。");
        for(int i=1;i<=2;i++){
            final String key="slot"+i;
            boolean stored=h.prefs.contains(key+"-045")||h.prefs.contains(key);
            LinearLayout row=h.stack(true);h.add(body,row,-2,7);
            Button load=h.button(stored?"加载方案 "+i:"空方案 "+i,v->{o=decode(h.setting(key));page(0);});
            h.enable(load,stored);h.action(row,load,48,0);
            int slot=i;
            Button save=h.button(stored?"更新方案":"存入这里",v->{
                Runnable store=()->{h.prefs.edit().putString(key+"-045",serialize(o)).apply();page(0);Toast.makeText(h,"已存入方案 "+slot,Toast.LENGTH_SHORT).show();};
                if(stored)new AlertDialog.Builder(h).setTitle("更新方案 "+slot+"？").setMessage("将用面板中的设置替换这个方案。")
                    .setNegativeButton("取消",null).setPositiveButton("更新",(a,b)->store.run()).show();
                else store.run();
            });
            h.action(row,save,48,6);
        }
        LinearLayout shareRow=h.stack(true);h.add(body,shareRow,-2,9);
        Button copy=h.button("复制方案码",v->{
            if(o[LOCKED]==15){Toast.makeText(h,"请至少允许压缩一项",Toast.LENGTH_SHORT).show();return;}
            android.content.ClipboardManager manager=h.getSystemService(android.content.ClipboardManager.class);
            try{
                if(manager==null)throw new IllegalStateException();
                manager.setPrimaryClip(android.content.ClipData.newPlainText("Luma",share(o)));
                Toast.makeText(h,"已复制压缩设置",Toast.LENGTH_SHORT).show();
            }catch(RuntimeException e){Toast.makeText(h,"系统剪贴板暂不可用",Toast.LENGTH_SHORT).show();}
        });
        h.action(shareRow,copy,48,0);
        h.action(shareRow,h.button("导入方案码",v->importRecipe()),48,6);
        note("可在 Windows 和安卓间复制方案码，只含压缩参数。");
    }
    void quality(){
        boolean fixed=o[MODE]==2;
        title("静态照片尺寸");
        if((o[LOCKED]&3)==0)new SizingPane(this).show();
        else note("已锁定图像。调整尺寸前请在「目标」里解除主图和增益图的锁定。");
        if(!fixed && (o[LOCKED]&3)!=3){
            title("照片编码");
            choices(new String[]{"标准","自适应","余量精修"},polish(o)?2:o[ADAPTIVE]&1,i->{
                jpeg(o,i);int y=scroll.getScrollY();page(1);scroll.post(()->scroll.scrollTo(0,y));
            });
            note(polish(o)?"有余量时，再试一次主图或增益图编码。只保留整体误差更低的候选，局部高光仍可能变化。更费时，不改变视频参数。":
                (o[ADAPTIVE]&1)==0?"标准 JPEG 使用统一质量档位。":"自适应 JPEG 会按画面细节分配空间，放不下时沿用标准编码。");
        }
        title(fixed?"指定画质":"最低画质");
        note(fixed?"JPEG 数字越大越精细。视频 CRF 越低，画质和体积通常越高。":"JPEG 低于下限时不再减小。视频 QP 上限越低，越优先保留细节。");
        if((o[LOCKED]&1)==0)slider(fixed?"主图质量":"主图质量下限",PHOTO,"",40);
        if((o[LOCKED]&2)==0)slider(fixed?"增益图质量":"增益图质量下限",GAIN,"",40);
        if((o[LOCKED]&12)!=12)slider(fixed?"视频 CRF":"视频 QP 上限",VIDEO,"",12);
        if(o[LOCKED]!=0)note("原样保留的部分不受这些设置影响。");
        title("视频编码速度");
        choices(speeds,o[SPEED],i->{o[SPEED]=i;int y=scroll.getScrollY();page(1);scroll.post(()->scroll.scrollTo(0,y));});
        note("精细模式对运动进行更多分析，耗时会增加。");
        slider("编码工作线程",THREADS,"",1);
        note("线程较多时手机可能更热。解码、界面和校验会额外使用系统线程。");
    }
    void allocation(){
        if(o[MODE]==2){
            title("画质决定文件大小");
            note("在「目标」里选择接近目标或严格上限后，可分配主图、增益图与视频的空间。");
            return;
        }
        if(h.live!=null){
            estimate=new AllocationView(h,h.live);
            h.add(body,estimate.root,-2,12);
        }
        title("优先保留");
        int match=-1;
        for(int i=0;i<shares.length;i++)if(o[MOTION]==shares[i][0] && o[HDR]==shares[i][1] && o[GAIN]==shares[i][2] && o[MAIN]==0)match=i;
        choices(styles,match,i->{Recipe.style(o,i);page(2);});
        note("预设会同步调整视频占比、增益图占比和增益图质量下限。");
        slider("视频占总体积",MOTION,"%",10);
        slider("增益图占照片部分",HDR,"%",5);
        title("双视频分配");
        choices(new String[]{"按原片比例","自定主视频占比"},o[MAIN]==0?0:1,i->{o[MAIN]=i==0?0:70;page(2);});
        if(o[MAIN]!=0)slider("主视频占视频部分",MAIN,"%",10);
        note("百分比为初始分配。锁定项、画质下限和码流实际大小会影响最终结果。单视频照片无需分配副视频。");
    }
    void budget(){
        LinearLayout box=h.stack(false);
        box.setPadding(h.dp(22),h.dp(7),h.dp(22),h.dp(9));
        EditText storage=new EditText(h),count=new EditText(h);
        storage.setSingleLine();count.setSingleLine();
        storage.setInputType(InputType.TYPE_CLASS_NUMBER|InputType.TYPE_NUMBER_FLAG_DECIMAL);
        count.setInputType(InputType.TYPE_CLASS_NUMBER);
        storage.setHint("例如 15");storage.setTextColor(Home.INK);count.setTextColor(Home.INK);
        storage.setContentDescription("可用容量 GB");count.setContentDescription("计划照片张数");
        int total=h.items.size();
        int except=h.individual.size()-(h.singleSetting()?1:0);
        int affected=trial!=null||own?1:total-except;
        if(total>0)count.setText(Integer.toString(affected));
        count.setHint("例如 5000");
        String scope=trial!=null?"只用于本档试算，不会更改整批设置。":
            own?"仅用于本张，其余 "+(total-1)+" 张的上限不变。":
            total>1?"本次统一设置适用 "+affected+" 张"+(except>0?"。另有 "+except+" 张保留单独设置，需另计空间。":"。"):"";
        if(!scope.isEmpty())h.add(box,h.label(scope,13,true),-2,0);
        h.add(box,h.label("给这些副本留多少 GB？",14,true),-2,6);
        h.add(box,storage,50,0);
        h.add(box,h.label("计划压缩几张照片？",14,true),-2,7);
        h.add(box,count,50,0);
        TextView value=h.label("",15,true);
        h.add(box,value,-2,8);
        h.add(box,h.label("按填写的张数均分，只应用每张上限。未计原片和临时空间。超出上限会跳过。",13,false),-2,5);
        ScrollView body=new ScrollView(h);body.addView(box);
        AlertDialog dialog=new AlertDialog.Builder(h).setTitle("相册预算").setView(body)
            .setNegativeButton("取消",null).setPositiveButton("使用上限",null).create();
        dialog.setOnShowListener(v->{
            Button set=dialog.getButton(DialogInterface.BUTTON_POSITIVE);
            Runnable update=()->{
                int q=splitBudget(storage.getText().toString(),count.getText().toString());
                boolean mismatch=total>0&&!Integer.toString(affected).equals(count.getText().toString());
                value.setText(q==0?"每张需在 0.5–64 MB 之间":"每张最多 "+number(q)+" MB"+
                    (mismatch?"\n计划张数与本次适用的 "+affected+" 张不同":""));
                value.setTextColor(q==0?Home.INK:Home.BLUE);
                set.setEnabled(q!=0);
            };
            android.text.TextWatcher watch=new android.text.TextWatcher(){
                public void beforeTextChanged(CharSequence s,int start,int number,int after){}
                public void onTextChanged(CharSequence s,int start,int before,int count){}
                public void afterTextChanged(android.text.Editable text){update.run();}
            };
            count.addTextChangedListener(watch);storage.addTextChangedListener(watch);
            set.setOnClickListener(b->{
                int q=splitBudget(storage.getText().toString(),count.getText().toString());
                if(q==0)return;
                mode(o,1);o[RATIO]=0;o[TARGET]=q;dialog.dismiss();page(0);
            });
            update.run();
        });
        dialog.show();
    }
    void importRecipe(){
        EditText input=new EditText(h);
        input.setHint("粘贴 LUMA3 至 LUMA7 方案码");input.setTextSize(15);input.setMaxLines(4);
        input.setFilters(new android.text.InputFilter[]{new android.text.InputFilter.LengthFilter(128)});
        input.setInputType(InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS);
        LinearLayout content=h.stack(false);
        content.setPadding(h.dp(22),h.dp(8),h.dp(22),0);h.add(content,input,68,0);
        AlertDialog prompt=new AlertDialog.Builder(h).setTitle("导入方案码").setView(content)
            .setMessage("粘贴 Luma 方案码，核对参数后点应用。")
            .setPositiveButton("载入",null).setNegativeButton("取消",null).create();
        prompt.setOnShowListener(v->prompt.getButton(DialogInterface.BUTTON_POSITIVE).setOnClickListener(b->{
            int[] read=fromShare(input.getText().toString());
            if(read==null){input.setError("请检查方案码的版本和完整性");return;}
            o=read;prompt.dismiss();page(0);
        }));
        prompt.show();
    }
    static void size(Home h,int initial,Pick choose){
        numeric(h,"自定大小 · MB",initial,500000,64000000,"MB",choose);
    }
    static void numeric(Home h,String title,int initial,int low,int high,String unit,Pick choose){
        boolean mbUnit=unit.equals("MB");
        String range=mbUnit?"0.5 到 64 MB，最多三位小数。1 MB 按 1,000,000 字节计算。":
            "请输入 "+low+unit+" 到 "+high+unit+" 之间的整数。";
        EditText e=new EditText(h);
        e.setSingleLine();e.setInputType(InputType.TYPE_CLASS_NUMBER|(mbUnit?InputType.TYPE_NUMBER_FLAG_DECIMAL:0));
        e.setText(mbUnit?number(initial):Integer.toString(initial));e.setSelectAllOnFocus(true);
        e.setTextSize(24);e.setTextColor(Home.INK);e.setGravity(Gravity.CENTER);
        LinearLayout content=h.stack(false);
        content.setPadding(h.dp(22),h.dp(6),h.dp(22),0);h.add(content,e,56,0);
        AlertDialog d=new AlertDialog.Builder(h).setTitle(title).setMessage(range)
            .setView(content).setPositiveButton("确定",null).setNegativeButton("取消",null).create();
        d.setOnShowListener(v->{
            d.getButton(DialogInterface.BUTTON_POSITIVE).setOnClickListener(b->{
                String value=e.getText().toString().trim();
                int n=mbUnit?parseSize(value):value.matches("[0-9]{1,5}")?Integer.parseInt(value):0;
                if(n<low||n>high){e.setError(mbUnit?"请输入 0.5 至 64，最多三位小数":range);return;}
                d.dismiss();choose.choose(n);
            });
            e.setOnEditorActionListener((x,id,event)->{d.getButton(DialogInterface.BUTTON_POSITIVE).performClick();return true;});
            e.requestFocus();e.selectAll();
        });
        d.getWindow().setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_STATE_ALWAYS_VISIBLE);
        d.show();
    }
}
