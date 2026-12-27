package studio.luma.live;

import android.app.Dialog;
import android.graphics.Color;
import android.graphics.drawable.ColorDrawable;
import android.graphics.drawable.GradientDrawable;
import android.text.SpannableStringBuilder;
import android.text.Spanned;
import android.text.style.ForegroundColorSpan;
import android.view.View;
import android.widget.*;
import java.util.*;
import static studio.luma.live.Codec.*;
import static studio.luma.live.Recipe.*;

/** Bound to one loaded original, discarded on navigation. No URI or storage writer. */
final class Trials {
    private final Home h;
    private final int[][] plans;
    private final boolean[] enabled={true,true,true};
    private final Row[] rows=new Row[3];
    private final int cacheLimit=(int)Math.min(16000000L,Runtime.getRuntime().maxMemory()/16);
    private static final class Row {
        int bytes,photo,gain,frames;
        int[] parts;
        PhotoSize still;
        String gainMap;
        boolean over;
        byte[] digest;
        String error;
        Codec cache;
        Row(String message){error=message;}
        Row(Codec x,int[] opt,int original)throws Exception{
            digest=Storage.sha(x.output.data);
            Live data=x.output;
            still=PhotoSize.of(data);
            gainMap=PhotoSize.gainLabel(data);
            bytes=data.data.length;parts=data.spans();
            photo=x.stats[0];gain=x.stats[1];frames=x.stats[2]+x.stats[3];
            over=opt[MODE]==0 && bytes>target(opt,original);
        }
    }
    private static final int SIZES=0,SHARES=1,PIXELS=2,JPEG=3;
    private static final String[] JPEG_NAMES={"标准","自适应","余量精修"};
    private final int group;
    private final int[] basis;
    private final boolean[] custom=new boolean[3];
    private boolean edited;
    Trials(Home home){this(home,SIZES);}
    private Trials(Home home,int kind){
        h=home;group=kind;basis=h.options.clone();
        plans=kind==JPEG?jpegTrials(basis):kind==SHARES?Recipe.splitTrials(basis):kind==PIXELS?
              Recipe.pixelTrials(basis,PhotoSize.of(h.live)):Recipe.trials(basis);
    }
    private void group(Dialog d,int kind,boolean reset){
        if(group==kind && !reset && Arrays.equals(basis,h.options))return;
        Runnable replace=()->{
            int k=kind;
            if(k==PIXELS&&(h.options[LOCKED]&3)!=0 || k==SHARES&&h.options[MODE]==2 ||
                    k==JPEG&&!canPolish(h.options))k=SIZES;
            final Trials next;
            try{next=new Trials(h,k);}
            catch(IllegalArgumentException e){
                android.widget.Toast.makeText(h,e.getMessage(),android.widget.Toast.LENGTH_LONG).show();
                return;
            }
            d.dismiss();release();h.trials=next;next.show();
        };
        if(edited || rows[0]!=null || rows[1]!=null || rows[2]!=null){
            new android.app.AlertDialog.Builder(h).setTitle("重新设置三档？")
                .setMessage("当前的试算数据和本页编辑将清空。已保存的照片和方案不变。")
                .setNegativeButton("取消",null).setPositiveButton("重设",(a,b)->replace.run()).show();
        }else replace.run();
    }
    void release(){
        for(Row r:rows)if(r!=null)r.cache=null;
    }
    int cachedBytes(){
        int used=0;
        for(Row r:rows)if(r!=null&&r.cache!=null)used+=r.bytes;
        return used;
    }
    private int pending(){
        int n=0;
        for(int i=0;i<3;i++)if(enabled[i] && (rows[i]==null || rows[i].error!=null))n++;
        return n;
    }
    private static String quality(int q){return q==0?"原码流":q<0?"自适应":"Q"+q;}
    private TextView legend(){
        TextView label=h.label("",12,false);
        SpannableStringBuilder s=new SpannableStringBuilder();
        for(int i=0;i<(h.live.sub==0?3:4);i++){
            if(i>0)s.append("   ");
            int pos=s.length();s.append("● ");
            s.setSpan(new ForegroundColorSpan(Home.COLORS[i]),pos,pos+1,Spanned.SPAN_EXCLUSIVE_EXCLUSIVE);
            s.append(i==1?"增益图":names[i]);
        }
        label.setText(s);
        return label;
    }
    private String description(int[] o,boolean reducing){
        String mode=o[MODE]==2?"CRF "+o[VIDEO]:"QP ≤ "+o[VIDEO];
        return "主图 "+o[PHOTO]+"  ·  增益 "+o[GAIN]+"  ·  "+mode+
            (fitHdr(o)&&reducing?"  ·  高光优化":"")+(polish(o)?"  ·  余量精修":"")+(o[LOCKED]==0?"":"  ·  锁定 "+Integer.bitCount(o[LOCKED])+" 项");
    }
    private boolean done(int index){
        return rows[index]!=null && rows[index].error==null;
    }
    // Compare in memory. A comparison never applies parameters or hands a
    // source URI to a writer. Only the separate "采用" action changes settings.
    private android.graphics.Bitmap frame(int index,Live original,int sample)throws Exception{
        if(h.cancelled||h.closed)throw new IllegalArgumentException("已停止对比");
        if(index<0)return Imaging.preview(original,sample);
        Row row=rows[index];
        Codec x=row.cache;
        if(x==null){
            x=h.encode(original,plans[index],"重算 "+(char)('A'+index)+"  ·  ");
            if(!java.security.MessageDigest.isEqual(row.digest,Storage.sha(x.output.data)))
                throw new IllegalArgumentException("重算结果已变化，请先重置三档再试");
        }
        return Imaging.preview(x.output,sample);
    }
    private static String side(int i){return i<0?"原片":"方案 "+(char)('A'+i);}
    private String details(int slot){
        PhotoSize nativeSize=slot<0?PhotoSize.of(h.live):rows[slot].still;
        long bytes=slot<0?h.live.data.length:rows[slot].bytes;
        return nativeSize+String.format(Locale.ROOT,"\n%.3f MB",bytes/1e6);
    }
    private void compare(Dialog d,int left,int right){
        if(!done(right) || left>=0&&!done(left) || h.busy)return;
        final Live source=h.live;
        d.dismiss();
        h.task("正在准备对比，不会应用设置…",true,()->{
            try{
                Runtime r=Runtime.getRuntime();
                long free=r.maxMemory()-r.totalMemory()+r.freeMemory();
                PhotoSize dims=PhotoSize.of(source);
                int sample=r.maxMemory()>=380000000L?1:2;
                long available=Math.max(12000000L,free/2);
                while(sample<4 && (long)dims.w*dims.h*12/(sample*sample)>available)sample*=2;
                final int scale=sample;
                android.graphics.Bitmap a=frame(left,source,scale);
                android.graphics.Bitmap b=frame(right,source,scale);
                return ()->{
                    if(h.closed||h.stopped||source!=h.live||h.trials!=this)return;
                    h.status.setText(h.cancelled?"已停止对比，设置未变":"仅对比，未应用设置或保存照片");
                    if(h.cancelled)show();
                    else Viewer.compare(h,a,b,scale,side(left),side(right),details(left),details(right),this::show);
                };
            }catch(Exception|OutOfMemoryError|LinkageError e){
                if(e instanceof OutOfMemoryError)release();
                String reason=h.cancelled?"已停止对比，设置未变":Home.reason(e);
                return ()->{
                    h.status.setText(reason);
                    if(!h.stopped&&!h.closed){
                        Toast.makeText(h,reason,Toast.LENGTH_LONG).show();
                        show();
                    }
                };
            }
        });
    }
    private void pairs(Dialog d,LinearLayout body){
        LinearLayout links=h.stack(true);
        int n=0;
        for(int first=0;first<3;first++)for(int second=first+1;second<3;second++){
            if(!done(first)||!done(second))continue;
            int left=first,right=second;
            Button b=h.button((char)('A'+left)+" 对 "+(char)('A'+right),v->compare(d,left,right));
            b.setContentDescription("对比"+side(left)+" 和"+side(right));
            h.add(links,b,h.flexible(b,46),n++==0?0:6);
        }
        if(n>0){
            h.add(body,h.label("拖动分隔线看两张照片，原有设置不变。",13,false),-2,9);
            h.add(body,links,-2,6);
        }
    }
    private void tabs(LinearLayout body,Dialog d,PhotoSize original){
        LinearLayout tabs=h.stack(true);
        h.add(body,tabs,-2,9);
        boolean fixed=h.options[MODE]==2;
        boolean locked=(h.options[LOCKED]&3)!=0;
        boolean small=original.longer()<=1282;
        String[] titles={fixed?"比画质":"比大小","比分配","比像素","比编码"};
        boolean expanded=h.getResources().getConfiguration().fontScale>1.15f;
        int drawn=0;
        for(int i=0;i<titles.length;i++){
            if(i==SHARES && fixed && group!=SHARES)continue;
            if(i==JPEG && !canPolish(h.options) && group!=JPEG)continue;
            if(expanded&&drawn==2){
                tabs=h.stack(true);
                h.add(body,tabs,-2,6);
            }
            int k=i;
            Button btn=h.button(titles[k],v->group(d,k,false));
            btn.setSelected(group==i);
            h.style(btn,group==i);
            btn.setTextSize(13);
            if(k==PIXELS&&(locked||small)||k==SHARES&&fixed||k==JPEG&&!canPolish(h.options))h.enable(btn,false);
            h.add(tabs,btn,h.flexible(btn,46),tabs.getChildCount()==0?0:5);
            drawn++;
        }
        String hint=locked?"主图或增益图已锁定，解锁后可比像素。":small?"长边太短，无法比较三档像素。":"";
        if(group==PIXELS && hint.isEmpty())hint="照片和增益图同步缩放，实况视频保留原尺寸。";
        if(group==SHARES && hint.isEmpty())hint="目标相同，依次比较重照片、均衡和重实况。";
        if(group==JPEG)hint="相同目标与视频参数。C 档在有余量时尝试精修，结果可能与 B 相同。";
        if(custom[0]||custom[1]||custom[2])hint="各档使用当前所示的独立设置。";
        if(!Arrays.equals(basis,h.options))hint="当前设置已改变。可保留这组结果，或按新设置重置三档。";
        if(!hint.isEmpty())h.add(body,h.label(hint,13,false),-2,6);
    }
    void show(){
        if(h.busy || h.closed || h.stopped || h.trials!=this || h.live==null || h.isFinishing())return;
        PhotoSize original;
        try{original=PhotoSize.of(h.live);}
        catch(IllegalArgumentException e){h.status.setText(Home.reason(e));return;}
        Dialog d=new Dialog(h,android.R.style.Theme_Material_Light_Dialog_NoActionBar);
        LinearLayout root=h.stack(false);
        GradientDrawable glow=new GradientDrawable(GradientDrawable.Orientation.TL_BR,
            new int[]{0xffdef5ff,0xffebebff,0xffffeef7});
        glow.setCornerRadius(h.dp(28));glow.setStroke(h.dp(1),Color.WHITE);
        root.setBackground(glow);root.setPadding(h.dp(16),h.dp(12),h.dp(16),h.dp(14));
        LinearLayout top=h.stack(true);h.add(root,top,-2,0);
        h.add(top,h.label("同图试算",22,true),-2,0);
        Button reset=h.button("重置三档",v->group(d,group,true));
        int resetHeight=h.flexible(reset,45);
        top.addView(reset,h.dp(95),resetHeight<0?resetHeight:h.dp(resetHeight));
        ScrollView scroll=new ScrollView(h);
        LinearLayout body=h.stack(false);scroll.addView(body);
        root.addView(scroll,new LinearLayout.LayoutParams(-1,0,1));
        h.add(body,h.label("原片 "+mb(h.live.data.length)+"  ·  各档独立压缩，试算不保存照片。",13,false),-2,8);
        tabs(body,d,original);
        pairs(d,body);
        int maximum=1;
        for(Row r:rows)if(r!=null)maximum=Math.max(maximum,r.bytes);
        if(maximum>1)h.add(body,legend(),-2,6);
        int count=pending();
        Button start=h.button("试算 "+count+" 档",v->{
            if(pending()==0)return;
            d.dismiss();run();
        });
        if(count==0)start.setVisibility(View.GONE);
        h.style(start,true);
        for(int i=0;i<3;i++){
            int k=i;String name=String.valueOf((char)('A'+k));
            int[] plan=plans[i];
            Row result=rows[i];
            LinearLayout card=h.panel();h.add(body,card,-2,10);
            LinearLayout header=h.stack(true);h.add(card,header,-2,0);
            if(result==null || result.error!=null){
                CheckBox check=new CheckBox(h);
                check.setButtonTintList(android.content.res.ColorStateList.valueOf(Home.BLUE));
                check.setContentDescription("试算方案 "+name);check.setChecked(enabled[k]);
                check.setOnCheckedChangeListener((button,on)->{
                    enabled[k]=on;edited=true;
                    int n=pending();start.setText("试算 "+n+" 档");
                    start.setVisibility(n==0?View.GONE:View.VISIBLE);
                });
                header.addView(check,h.dp(35),h.dp(46));
            }
            String kind=group==JPEG&&!custom[k]?JPEG_NAMES[k]+"  ":group==SHARES&&!custom[k]?new String[]{"重照片","均衡","重实况"}[k]+"  ":"";
            int cap=0;
            try{cap=SizeRule.cap(plan,original);}catch(IllegalArgumentException e){cap=-1;}
            String variant=cap<0?"尺寸不适用":cap==0?"原分辨率":original.fit(cap).longer()+" px";
            String display=group==PIXELS&&!custom[k]?
                variant+"  ·  "+trialLabel(plan):kind+trialLabel(plan);
            TextView title=h.label(name+"    "+display,16,true);
            if(Arrays.equals(h.options,plan))title.setTextColor(Home.BLUE);
            h.add(header,title,-2,0);
            Button edit=h.button("编辑",v->new Tuner(h,plans[k],values->{
                if(!Arrays.equals(values,plans[k])){custom[k]=true;edited=true;rows[k]=null;plans[k]=values;enabled[k]=true;}
                d.dismiss();show();
            }));
            edit.setContentDescription("编辑方案 "+name);header.addView(edit,h.dp(56),h.dp(45));
            if(group==PIXELS || SizeRule.resizing(plan)){
                String sizes=done(k)?"主图 "+result.still+"  ·  增益图 "+result.gainMap:cap<0?"本张无法达到所选尺寸":"主图 "+original.fit(cap);
                if(SizeRule.active(plan))sizes+="  ·  "+SizeRule.label(plan);
                h.add(card,h.label(sizes,13,false),-2,4);
            }
            if(result==null || result.error!=null){
                h.add(card,h.label(description(plan,cap>0&&cap<original.longer()),13,false),-2,4);
                String info=speeds[plan[SPEED]]+"编码"+(plan[MODE]==2?"":"  ·  视频 "+plan[MOTION]+"%  ·  照片中增益 "+plan[HDR]+"%");
                if(Arrays.equals(h.options,plan))info+="  ·  当前";
                h.add(card,h.label(info,12,false),-2,3);
                if(result!=null){
                    TextView why=h.label(result.error,13,false);why.setTextColor(0xff913818);h.add(card,why,-2,6);
                }
            }else{
                String size=String.format(Locale.ROOT,"%.3f MB   ·   减少 %.1f%%",result.bytes/1e6,
                    100.0*(1-(double)result.bytes/h.live.data.length));
                TextView value=h.label(size,18,true);
                value.setTextColor(result.over?0xff904318:Home.BLUE);
                h.add(card,value,-2,3);
                h.add(card,h.new Allocation(result.parts,maximum),8,10);
                h.add(card,h.label("主图 "+quality(result.photo)+"  ·  增益 "+quality(result.gain)+"  ·  "+result.frames+" 帧",13,false),-2,8);
                if(result.over){
                    TextView why=h.label("高出目标 "+BatchStats.bytes(result.bytes-target(plan,h.live.data.length))+"，已优先保留画质",13,false);
                    why.setTextColor(0xff904318);h.add(card,why,-2,5);
                }
                LinearLayout actions=h.stack(true);h.add(card,actions,-2,9);
                Button originalButton=h.button("对比原片",v->compare(d,-1,k));
                originalButton.setContentDescription("对比原片与方案 "+name);
                h.add(actions,originalButton,h.flexible(originalButton,46),0);
                Button choose=h.button("采用 "+name,v->{
                    d.dismiss();h.previewTrial(plan.clone(),result.cache);
                });
                choose.setContentDescription("采用方案 "+name+" 并回主页预览");h.style(choose,true);
                h.add(actions,choose,h.flexible(choose,46),6);
                if(result.cache==null)h.add(card,h.label("需重算后查看或采用。",12,false),-2,4);
            }
        }
        h.add(body,h.label((h.items.size()>1?"采用后仅改变本张的设置。":"采用后会记住该方案。")+
            "试算结果仅在当前照片内有效。",12,false),-2,10);
        LinearLayout bottom=h.stack(true);h.add(root,bottom,-2,12);
        h.add(bottom,h.button("关闭",v->d.dismiss()),48,0);
        h.add(bottom,start,48,7);
        d.setContentView(root);
        d.getWindow().setBackgroundDrawable(new ColorDrawable(Color.TRANSPARENT));
        d.getWindow().setDimAmount(.34f);d.show();
        new Sheet(h,d,root,null,null,null);
    }
    private void run(){
        final Live source=h.live;
        h.trialMemory.clear();
        h.task("正在试算，不保存照片…",true,()->{
            int used=cachedBytes(),completed=0;
            for(int i=0;i<3 && !h.cancelled && !h.closed;i++){
                if(!enabled[i] || rows[i]!=null && rows[i].error==null)continue;
                int[] plan=plans[i];
                try{
                    Codec x=null;
                    for(int j=0;j<3;j++)if(rows[j]!=null && Arrays.equals(plan,plans[j]))x=rows[j].cache;
                    if(x==null)x=h.encode(source,plan,"试算 "+(char)('A'+i)+"  ·  ");
                    if(h.cancelled || h.closed)break;
                    Imaging.checkPair(source,x.output);
                    if(h.cancelled || h.closed)break;
                    Row r=new Row(x,plan,source.data.length);
                    if(r.bytes<=cacheLimit-used){r.cache=x;used+=r.bytes;}
                    rows[i]=r;completed++;
                }catch(Exception|OutOfMemoryError|LinkageError e){
                    if(h.cancelled || h.closed)break;
                    rows[i]=new Row(Home.reason(e));
                    if(e instanceof OutOfMemoryError || e instanceof LinkageError){release();break;}
                }
            }
            int finished=completed;
            return ()->{
                h.status.setText((h.cancelled?"已停止":"本次完成 "+finished+" 档")+"  ·  试算未保存照片");
                show();
            };
        });
    }
}
