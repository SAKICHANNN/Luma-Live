package studio.luma.live;

import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.RectF;
import android.text.SpannableString;
import android.text.style.ForegroundColorSpan;
import android.view.View;
import android.widget.LinearLayout;
import android.widget.TextView;
import java.util.Locale;
import static studio.luma.live.Codec.*;

final class AllocationView {
    final LinearLayout root;
    private final TextView heading,note;
    private final TextView[] lines=new TextView[4];
    private final Strip strip;
    private final int[] sizes;
    private final int source;
    private final PhotoSize photo;
    AllocationView(Home h,Live file){
        sizes=file.spans();source=file.data.length;
        PhotoSize dimensions;
        try{dimensions=PhotoSize.of(file);}catch(IllegalArgumentException error){dimensions=null;}
        photo=dimensions;
        root=h.panel();
        heading=h.label("",14,true);h.add(root,heading,-2,0);
        strip=new Strip(h);h.add(root,strip,10,9);
        for(int row=0;row<2;row++){
            LinearLayout pair=h.stack(true);h.add(root,pair,-2,6);
            for(int j=0;j<2;j++){
                int i=2*row+j;if(sizes[i]==0)continue;
                lines[i]=h.label("",13,true);
                h.add(pair,lines[i],-2,j*3);
            }
        }
        note=h.label("",12,false);h.add(root,note,-2,7);
    }
    void update(int[] o){
        Allocation a=new Allocation(o,source,sizes);
        heading.setText("本张初始分配   ·   "+Recipe.number(a.budget)+" MB");
        strip.values=a.component;strip.invalidate();
        for(int i=0;i<4;i++)if(lines[i]!=null){
            String name=i==1?"增益图":Recipe.names[i];
            String label="● "+name+"  "+String.format(Locale.ROOT,"%.3f",a.component[i]/1e6);
            if((o[LOCKED]&(1<<i))!=0)label+="  锁定";
            SpannableString text=new SpannableString(label);
            text.setSpan(new ForegroundColorSpan(Home.COLORS[i]),0,1,0);
            lines[i].setText(text);
        }
        if(photo!=null){
            try{
                int edge=SizeRule.cap(o,photo);
                if(BatchPlan.noReduction(o,a.budget,source,edge>0&&edge<photo.longer())){
                    note.setText("本张已小于目标，无需再次压缩。要继续减小可降低目标或缩图。");
                    note.setTextColor(Home.NOTE);return;
                }
            }catch(IllegalArgumentException error){
                note.setText("本张尺寸无法满足，请查看画质选项。");
                note.setTextColor(0xff903711);return;
            }
        }
        int nominal=target(o,source);
        boolean noBudget=a.room<=0||nominal<=a.budget-a.room;
        String reason=noBudget?(o[MODE]==1?"保留项及封装已用完预算，严格上限可能跳过。":"预算不足，成品可能超出目标。"):
            "另预留封装约 "+String.format(Locale.ROOT,"%.1f kB",a.reserve/1000.0)+"。音频计入主视频。";
        if(nominal!=a.budget)reason="本张比例目标为 "+Recipe.number(nominal)+" MB。初始分配限制在 0.5 至 64 MB。";
        note.setText(reason+" 实际大小请用试算确认。");
        note.setTextColor(noBudget?0xff903711:Home.NOTE);
    }
    static final class Strip extends View{
        final Paint paint=new Paint(Paint.ANTI_ALIAS_FLAG);
        final Path crop=new Path();
        int[] values;
        Strip(Home h){super(h);setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO);}
        @Override protected void onDraw(Canvas c){
            int w=getWidth(),h=getHeight();if(values==null||w<=0||h<=0)return;
            int total=0;for(int n:values)total+=n;
            if(total<=0)return;
            crop.rewind();crop.addRoundRect(new RectF(0,0,w,h),h/2f,h/2f,Path.Direction.CW);
            c.save();c.clipPath(crop);
            int used=0;
            for(int i=0;i<4;i++){
                paint.setColor(Home.COLORS[i]);
                float x=w*(used/(float)total);used+=values[i];
                c.drawRect(x,0,w*(used/(float)total),h,paint);
            }
            c.restore();
        }
    }
}
