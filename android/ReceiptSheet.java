package studio.luma.live;

import android.app.Dialog;
import android.graphics.*;
import android.graphics.drawable.*;
import android.text.SpannableString;
import android.text.style.ForegroundColorSpan;
import android.view.*;
import android.widget.*;
import java.util.Locale;
import static studio.luma.live.Codec.*;
import static studio.luma.live.Recipe.*;

/** Display the actual container, with no file I/O or gallery requests. */
final class ReceiptSheet {
    final Home h;
    final int[] a,b;
    final LinearLayout body;
    ReceiptSheet(Home home,boolean saved){
        h=home;
        Live src=h.live,dst=h.copy;
        int[] o=h.options;
        a=src.spans();b=dst.spans();
        int before=src.data.length,after=dst.data.length;
        Dialog dialog=new Dialog(h,android.R.style.Theme_Material_Light_Dialog_NoActionBar);
        LinearLayout root=h.stack(false);
        GradientDrawable bg=new GradientDrawable(GradientDrawable.Orientation.TL_BR,
            new int[]{0xffe1f5ff,0xffe7eaff,0xfffff0fa});
        bg.setCornerRadius(h.dp(30));bg.setStroke(h.dp(1),Color.WHITE);
        root.setBackground(bg);
        ScrollView scroll=new ScrollView(h);
        body=h.stack(false);scroll.addView(body);
        root.addView(scroll,new LinearLayout.LayoutParams(-1,0,1));
        LinearLayout head=h.stack(true);h.add(body,head,-2,0);
        h.add(head,h.label("保留明细",21,true),-2,1);
        TextView badge=h.label(saved?"已另存并回读":"预览",13,true);
        badge.setTextColor(saved?0xff11604f:0xff2851a9);head.addView(badge);
        LinearLayout top=h.panel();h.add(body,top,-2,10);
        LinearLayout numbers=h.stack(true);h.add(top,numbers,-2,0);
        h.add(numbers,h.label(precise(after)+" MB",25,true),-2,0);
        int diff=before-after;
        TextView reduction=h.label(String.format(Locale.ROOT,"%s %.1f%%",diff>=0?"减少":"增加",100.*Math.abs(diff)/before),14,true);
        reduction.setTextColor(diff>=0?0xff135a50:0xff923519);
        numbers.addView(reduction);
        String target=o[MODE]==2?"按画质":h.modesLabel()+"  "+number(target(o,before))+" MB";
        h.add(top,h.label(mb(before)+" 原片   ·   "+target,13,false),-2,2);
        if(o[MODE]==0&&after>target(o,before))
            h.add(top,h.label("超出目标 "+BatchStats.bytes(after-target(o,before)),13,true),-2,4);
        AllocationView.Strip strip=new AllocationView.Strip(h);
        strip.values=new int[]{b[0],b[1],b[2],b[3]};
        h.add(top,strip,10,12);
        int extra=after;
        for(int i=0;i<4;i++){
            extra-=b[i];
            if(a[i]>0)component(top,i);
        }
        h.add(top,h.label(String.format(Locale.ROOT,"副本共 %,d 字节，含其他封装 %,d 字节",after,extra),12,false),-2,11);
        LinearLayout facts=h.panel();h.add(body,facts,-2,10);
        PhotoSize p=PhotoSize.of(src),q=PhotoSize.of(dst);
        String size=p.same(q)?"原分辨率  "+p:"主图  "+p+"  →  "+q;
        h.add(facts,h.label(size,14,true),-2,0);
        h.add(facts,h.label("增益图  "+PhotoSize.gainLabel(dst)+"  ·  "+Imaging.description(h.after),13,true),-2,4);
        if(polish(o))h.add(facts,h.label("已选余量精修。可用同图试算的「比编码」核对它与自适应档的实际差异。",13,false),-2,5);
        if(fitHdr(o))h.add(facts,h.label(p.same(q)?"本张未缩小，无需高光优化":"已按主图亮度优化 HDR 高光",13,false),-2,5);
        h.add(facts,h.label("保留 AAC 声音、封面信息和原时间轴。声音计入主视频。",13,false),-2,5);
        String state=saved?"另存时已通过 SHA-256 回读校验。":"这份预览尚未保存。";
        h.add(body,h.label(state+"系统相册识别与 HDR 观感仍需在真机确认。",12,false),-2,10);
        Button close=h.button("完成",v->dialog.dismiss());h.style(close,true);h.add(root,close,48,9);
        dialog.setContentView(root);dialog.setTitle("保留明细");
        dialog.getWindow().setBackgroundDrawable(new ColorDrawable(Color.TRANSPARENT));
        dialog.getWindow().setDimAmount(.32f);dialog.setCanceledOnTouchOutside(true);
        dialog.show();new Sheet(h,dialog,root,null,null,null);
    }
    String precise(int n){return String.format(Locale.ROOT,"%.3f",n/1e6);}
    void component(LinearLayout panel,int i){
        boolean kept=(h.intact&(1<<i))!=0;
        int value=h.resultStats[i];
        String method=kept?"原码流":i<2?value<0?"自适应 · 下限 "+(-value):"JPEG "+value:"10 位 HLG";
        if(i>=2)method+="  ·  "+value+" 帧";
        LinearLayout line=h.stack(true);h.add(panel,line,-2,10);
        SpannableString title=new SpannableString("●  "+names[i]);
        title.setSpan(new ForegroundColorSpan(Home.COLORS[i]),0,1,0);
        TextView name=h.label("",14,true);name.setText(title);h.add(line,name,-2,0);
        String sizes=precise(a[i])+"  →  "+precise(b[i])+" MB";
        TextView n=h.label(sizes,13,true);
        n.setGravity(Gravity.END);
        line.addView(n,new LinearLayout.LayoutParams(-2,-2));
        h.add(panel,h.label(method,12,false),-2,1);
    }
}
