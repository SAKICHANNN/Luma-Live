package studio.luma.live;

import android.app.Dialog;
import android.graphics.Color;
import android.graphics.drawable.ColorDrawable;
import android.view.*;
import android.widget.*;
import static studio.luma.live.SimpleBatch.*;

/** Short optional sheets. The workflow never requires opening one. */
final class SimpleMenus extends SimpleStyle {
    private Dialog open;
    private LinearLayout list;

    SimpleMenus(Start home){super(home);}
    @Override Button button(String text,int kind,Runnable run){
        final Dialog sheet=open;
        return super.button(text,kind,()->{
            if(sheet!=null&&sheet==open&&sheet.isShowing())run.run();
        });
    }
    void close(){
        if(open!=null){Dialog old=open;open=null;old.dismiss();}
    }
    private void panel(String title){
        close();
        Dialog d=new Dialog(h);
        open=d;
        d.requestWindowFeature(Window.FEATURE_NO_TITLE);
        d.setCanceledOnTouchOutside(true);
        d.setOnDismissListener(x->{if(open==d)open=null;});
        ScrollView area=new ScrollView(h){
            @Override protected void onMeasure(int w,int m){
                super.onMeasure(MeasureSpec.makeMeasureSpec(Math.min(MeasureSpec.getSize(w),dp(500)),
                        MeasureSpec.EXACTLY),m);
            }
        };
        android.graphics.drawable.GradientDrawable sheet=glass(30);
        sheet.setColors(new int[]{0xfffeffff,0xffeff4ff,0xfffaf8ff});
        area.setBackground(sheet);
        area.setClipToOutline(true);
        list=col();list.setPadding(dp(21),dp(19),dp(21),dp(18));
        area.addView(list,-1,-2);
        TextView name=heading(title);name.setTextSize(22);
        block(list,name,0);
        d.setContentView(area);
        d.setTitle(title);
        Window w=d.getWindow();
        w.setBackgroundDrawable(new ColorDrawable(Color.TRANSPARENT));
        w.setGravity(Gravity.CENTER);
        w.setDimAmount(.35f);
        w.getDecorView().setPadding(dp(14),dp(16),dp(14),dp(16));
    }
    private void show(String cancel){
        block(list,button(cancel,GLASS,this::close),16);
        if(h.closed||h.stopped||h.background||h.isFinishing()||h.isDestroyed()){close();return;}
        open.show();
        open.getWindow().setLayout(-2,-2);
    }
    private void row(String text,String sub,boolean checked,Runnable action){
        Button b=button(sub==null?text:text+"\n"+sub,CLEAR,()->{close();action.run();});
        b.setTextColor(checked?BLUE:INK);
        b.setTextSize(16);
        b.setSelected(checked);
        b.setGravity(Gravity.START|Gravity.CENTER_VERTICAL);
        b.setCompoundDrawablesWithIntrinsicBounds(null,null,new Glyph(checked?6:1,checked?BLUE:SOFT),null);
        block(list,b,7);
    }
    private void copy(String msg){
        TextView line=label(msg,15,SOFT,false);
        line.setGravity(Gravity.START);
        block(list,line,12);
    }
    void targets(int target){
        panel("选择照片大小");
        String[] levels={"更省空间","日常推荐","多留细节"};
        for(int k=0;k<3;k++){
            final int n=k+2;
            row(levels[k]+"     约 "+n+" MB",null,n*MB==target,()->h.changeTarget(n*MB));
        }
        copy("选得越大，通常能保留越多细节。实际大小因画面而异。");
        show("取消");
    }
    void more(){
        panel("更多");
        row("使用帮助",null,false,this::help);
        row("专业模式",null,false,()->h.enterProfessional(false));
        show("完成");
    }
    void help(){
        panel("第一次用 Luma");
        copy("选一两张 OPPO 实况原片，看看预计大小，再点「保存副本」。处理时请保持 Luma 在前台。");
        copy("日常建议每张约 3 MB。我们保留照片尺寸、声音和拍摄信息，尽力留住实况与 HDR。压缩会损失一些细节，副本也可能含有拍摄位置。");
        copy("副本会出现在相册的 Luma 文件夹，占用额外空间。请先核对实况播放、声音和亮度，保留原片及独立备份。不同手机的相册表现可能不同。");
        copy("本次打开期间会跳过已保存的照片。重新打开后请先检查相册，避免重复保存。");
        copy("只想改大小，点照片下方的大小即可。需要精确大小、画质对比或逐张调整时，可以从「更多」进入专业模式。");
        show("知道了");
    }
    void confirmDiscard(SimpleFiles expected){
        panel("要放弃这次选择吗？");
        copy("返回首页后需要重新选照片。原片和已保存的副本都会保留。");
        block(list,button("继续处理",ACTION,this::close),18);
        block(list,button("放弃这次选择",CLEAR,()->{close();h.discard(expected);}),8);
        if(h.closed||h.stopped||h.background||h.isFinishing()||h.isDestroyed()){close();return;}
        open.show();
        open.getWindow().setLayout(-2,-2);
    }
    void confirmProfessional(){
        panel("切换到专业模式");
        copy("要把新选的照片带过去吗？这会替换专业模式里的待处理列表和单张设置。已保存的照片不会改变。");
        block(list,button("带上新照片",ACTION,()->{close();h.enterProfessional(true);}),18);
        show("取消");
    }
    void details(SimpleBatch b){
        panel("照片处理情况");
        Totals t=b.stats();
        SimpleFiles job=h.inspected();
        copy(job!=null&&job.batch==b&&job.rechecking()?
                "这次只检查剩余的 "+b.requested+" 张，按本次检查顺序重新编号。":
                "本次检查 "+b.requested+" 张。编号按本次检查顺序排列。");
        // Group adjacent indices. A large selection should not allocate a
        // separate Android view for every skipped file, or clip the last ones.
        java.util.Map<State,StringBuilder> groups=new java.util.LinkedHashMap<>();
        for(int k=0;k<b.items.size();){
            int first=k;
            State state=b.items.get(k++).state;
            while(k<b.items.size()&&b.items.get(k).state==state)k++;
            if(state==State.SAVED || state==State.READY&&!b.started()&&!b.interrupted&&t.check==0)continue;
            StringBuilder line=groups.computeIfAbsent(state,key->new StringBuilder());
            if(line.length()!=0)line.append("、");
            line.append(first+1);
            if(k>first+1)line.append("–").append(k);
        }
        for(java.util.Map.Entry<State,StringBuilder> group:groups.entrySet()){
            State state=group.getKey();
            String why=state==State.READY?"没有保存，可以重新选择":state.hint;
            copy(why+"\n第 "+group.getValue()+" 张");
        }
        int unchecked=b.requested-b.items.size();
        if(unchecked>0)copy("还有 "+unchecked+" 张没有检查。");
        if(t.check>0)copy("请先查看相册的 Luma 文件夹，确认副本是否已经保存。");
        show("完成");
    }
}
