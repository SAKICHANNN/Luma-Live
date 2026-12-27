package studio.luma.live;

import android.app.Dialog;
import android.graphics.*;
import android.graphics.drawable.*;
import android.net.Uri;
import android.os.SystemClock;
import android.view.*;
import android.widget.*;
import java.util.ArrayList;
import java.util.Locale;
import static studio.luma.live.BatchPlan.*;

/** Explicit, cancellable pass over documents selected in the picker. Reads
 * one file at a time and never delegates to the encoder or open-for-write APIs.
 */
final class ReviewSheet extends BaseAdapter {
    static void start(Home h){
        if(h.busy||h.items.size()<2)return;
        ArrayList<Uri> sources=new ArrayList<>(h.items);
        ArrayList<int[]> plans=new ArrayList<>();
        for(Uri uri:sources)plans.add(h.individual.getOrDefault(uri,h.common).clone());
        if(h.trials!=null)h.trials.release();
        h.inBatch=true;
        h.task("检查整批设置，只读原片…",true,()->{
            ArrayList<BatchPlan> rows=new ArrayList<>();
            long last=0;
            for(int i=0;i<sources.size()&&!h.closed&&!h.cancelled;i++){
                if(h.paused)h.waitIfPaused(i);
                if(h.closed||h.cancelled)break;
                long now=SystemClock.elapsedRealtime();
                if(i==0||now-last>=300){
                    last=now;
                    String status="只读检查  "+(i+1)+" / "+sources.size()+"  ·  不编码、不另存";
                    h.runOnUiThread(()->{if(h.busy&&!h.closed&&!h.cancelled&&!h.paused)h.status.setText(status);});
                }
                try{
                    rows.add(new BatchPlan(i,plans.get(i),new Live(h.files.read(sources.get(i)))));
                }catch(Exception|OutOfMemoryError ex){
                    rows.add(new BatchPlan(i,Home.reason(ex)));
                    if(ex instanceof OutOfMemoryError)break;
                }
            }
            return ()->{
                boolean all=rows.size()==sources.size();
                String line=(all?"预检完成":"预检停止")+"  ·  "+rows.size()+" / "+sources.size()+" 张  ·  未保存照片";
                h.status.setText(line);
                if(!rows.isEmpty())new ReviewSheet(h,rows,sources.size());
            };
        });
    }
    private final ArrayList<BatchPlan> source,visible=new ArrayList<>();
    private final Home h;
    private final Button[] filters=new Button[3];
    private final ListView list;
    private final TextView empty;
    private final Dialog dialog;
    ReviewSheet(Home home,ArrayList<BatchPlan> rows,int total){
        source=rows;h=home;
        dialog=new Dialog(h,android.R.style.Theme_Material_Light_Dialog_NoActionBar);
        LinearLayout root=h.stack(false);
        GradientDrawable bg=new GradientDrawable(GradientDrawable.Orientation.TL_BR,
            new int[]{0xffe3f5ff,0xffebecff,0xfffff1fc});
        bg.setCornerRadius(h.dp(30));bg.setStroke(h.dp(1),Color.WHITE);
        root.setBackground(bg);
        int attention=0,smaller=0,kept=0,blocked=0;
        long bytes=0;
        for(BatchPlan entry:source){
            if(entry.state!=READY)attention++;
            if(entry.state==BLOCKED)blocked++;
            else if(entry.smaller)smaller++;else kept++;
            bytes+=entry.bytes;
        }
        TextView title=h.label("整批预检    "+rows.size()+" / "+total+" 张",20,true);
        boolean large=h.getResources().getConfiguration().fontScale>1.3f;
        LinearLayout intro=large?h.stack(false):root;
        h.add(intro,title,-2,1);
        String line="缩图 "+smaller+"   ·   原尺寸 "+kept+"   ·   不适用 "+blocked+
            "\n已读取 "+String.format(Locale.ROOT,"%.2f MB",bytes/1e6)+"。点一张查看或改设置。未编码，实际大小与兼容性请试算。";
        TextView stats=h.label(line,13,false);
        h.add(intro,stats,-2,6);
        View heading=title,summaryBox=stats;
        if(large){
            // Keep the full explanation scrollable without consuming the list.
            ScrollView scroller=new ScrollView(h){
                @Override protected void onMeasure(int w,int height){
                    int cap=Math.min(MeasureSpec.getSize(height),h.dp(112));
                    super.onMeasure(w,MeasureSpec.makeMeasureSpec(cap,MeasureSpec.AT_MOST));
                }
            };
            scroller.addView(intro);
            h.add(root,scroller,-2,0);
            heading=scroller;summaryBox=null;
        }
        LinearLayout bar=h.stack(true);h.add(root,bar,large?-2:46,9);
        String[] labels={"全部","需留意 "+attention,"缩图 "+smaller};
        for(int i=0;i<3;i++){
            int k=i;
            filters[i]=h.button(labels[i],v->select(k));
            filters[i].setTextSize(13);
            if(!large){
                filters[i].setSingleLine(true);
                filters[i].setAutoSizeTextTypeUniformWithConfiguration(10,13,1,android.util.TypedValue.COMPLEX_UNIT_SP);
            }
            h.add(bar,filters[i],large?h.flexible(filters[i],46):46,k==0?0:5);
        }
        FrameLayout pane=new FrameLayout(h);
        root.addView(pane,new LinearLayout.LayoutParams(-1,0,1));
        list=new ListView(h);list.setDivider(new ColorDrawable(Color.TRANSPARENT));
        list.setDividerHeight(h.dp(8));list.setPadding(0,h.dp(9),0,h.dp(9));
        list.setScrollBarStyle(View.SCROLLBARS_OUTSIDE_OVERLAY);
        list.setAdapter(this);
        list.setOnItemClickListener((parent,item,pos,id)->{
            int index=visible.get(pos).index;dialog.dismiss();
            if(index!=h.index)h.load(index);else if(h.live!=null)new Tuner(h);
        });
        empty=h.label("本次未发现此类照片",14,true);empty.setGravity(Gravity.CENTER);
        pane.addView(list,-1,-1);pane.addView(empty,-1,-1);list.setEmptyView(empty);
        h.add(root,h.button("完成",v->dialog.dismiss()),47,3);
        select(attention>0?1:0);
        dialog.setContentView(root);dialog.setTitle("整批预检");
        dialog.getWindow().setBackgroundDrawable(new ColorDrawable(Color.TRANSPARENT));
        dialog.getWindow().setDimAmount(.33f);dialog.show();
        new Sheet(h,dialog,root,heading,summaryBox,null);
    }
    void select(int which){
        for(int i=0;i<3;i++){filters[i].setSelected(i==which);h.style(filters[i],i==which);}
        visible.clear();
        for(BatchPlan p:source)if(which==0||which==1&&p.state!=READY||which==2&&p.smaller&&p.state!=BLOCKED)visible.add(p);
        notifyDataSetChanged();list.setSelection(0);
    }
    @Override public int getCount(){return visible.size();}
    @Override public BatchPlan getItem(int position){return visible.get(position);}
    @Override public long getItemId(int position){return getItem(position).index;}
    @Override public View getView(int position,View recycled,ViewGroup parent){
        LinearLayout card;
        if(recycled instanceof LinearLayout)card=(LinearLayout)recycled;
        else{
            card=h.panel();h.add(card,h.label("",14,true),-2,0);
            h.add(card,h.label("",14,true),-2,4);
            h.add(card,h.label("",13,false),-2,4);
        }
        BatchPlan entry=getItem(position);
        TextView tag=(TextView)card.getChildAt(0),size=(TextView)card.getChildAt(1),note=(TextView)card.getChildAt(2);
        String state=entry.state==BLOCKED?"不适用":entry.state==CAUTION?"需留意":entry.smaller?"缩图":"原尺寸";
        tag.setText("第 "+(entry.index+1)+" 张   ·   "+state+(entry.goal.isEmpty()?"":"   ·   "+entry.goal));
        tag.setTextColor(entry.state==BLOCKED?0xffa53536:entry.state==CAUTION?0xff8d4710:0xff235ab8);
        size.setVisibility(entry.description.isEmpty()?View.GONE:View.VISIBLE);
        size.setText(entry.description);
        note.setText(entry.note);
        return card;
    }
}
