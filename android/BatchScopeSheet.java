package studio.luma.live;

import android.app.Dialog;
import android.graphics.Color;
import android.graphics.drawable.ColorDrawable;
import android.graphics.drawable.GradientDrawable;
import android.text.InputType;
import android.view.View;
import android.widget.*;
import java.util.ArrayList;
import java.util.Locale;

/** Each page scrolls as a whole, including its controls on short displays. */
final class BatchScopeSheet {
    private final Home h;
    private final BatchTrial trial;
    private final Dialog dialog;
    private final LinearLayout body;
    private final ScrollView scroll;
    private final long ticket;
    private int page;
    static void open(Home h,BatchTrial trial){
        if(!h.currentTrial(trial)){
            if(!h.busy&&!h.closed){
                if(h.rehearsal==trial){h.trialMemory.clear();h.rehearsal=null;}
                h.status.setText("试算结果已失效，请重新批量试算");
            }
            return;
        }
        new BatchScopeSheet(h,trial,null);
    }
    static void review(Home h,BatchRetry retry){
        new BatchScopeSheet(h,retry.original,retry);
    }
    private BatchScopeSheet(Home home,BatchTrial measured,BatchRetry retry){
        h=home;trial=measured;ticket=trial.newSheet();
        dialog=new Dialog(h,android.R.style.Theme_Material_Light_Dialog_NoActionBar);
        long token=h.trialMemory.ticket();
        if(token!=0)dialog.setOnCancelListener(d->h.trialMemory.clear(token));
        LinearLayout root=h.stack(false);
        GradientDrawable glow=new GradientDrawable(GradientDrawable.Orientation.TL_BR,
            new int[]{0xffdef5ff,0xffebebff,0xffffeef7});
        glow.setCornerRadius(h.dp(28));glow.setStroke(h.dp(1),Color.WHITE);
        root.setBackground(glow);
        scroll=new ScrollView(h);
        body=h.stack(false);scroll.addView(body);
        root.addView(scroll,new LinearLayout.LayoutParams(-1,0,1));
        dialog.setContentView(root);
        dialog.getWindow().setBackgroundDrawable(new ColorDrawable(Color.TRANSPARENT));
        dialog.getWindow().setDimAmount(.34f);
        if(retry==null)choose();else result(retry);
        dialog.show();
        new Sheet(h,dialog,root,null,null,null);
    }
    private void title(String text){
        page++;
        body.removeAllViews();scroll.scrollTo(0,0);dialog.setTitle(text);
        h.add(body,h.label(text,22,true),-2,4);
    }
    private Button action(LinearLayout group,String label,boolean accent,Runnable click){
        final int shown=page;
        Button button=h.button(label,v->{
            if(h.background||shown!=page||!dialog.isShowing())return;
            if(!trial.ownsSheet(ticket)){dialog.dismiss();return;}
            click.run();
        });
        button.setSingleLine(false);
        h.style(button,accent);button.setMinHeight(h.dp(48));
        button.setPadding(h.dp(8),h.dp(9),h.dp(8),h.dp(9));
        h.add(group,button,-2,10);
        return button;
    }
    private static String volume(long bytes){
        return String.format(Locale.ROOT,"%.2f MB",bytes/1e6);
    }
    private void choose(){
        title("筛选另存");
        h.add(body,h.label("原选 "+trial.total()+" 张。排除未试算、失败和本轮重复项。",14,false),-2,7);
        long token=h.trialMemory.ticket();
        if(token!=0){
            Button release=action(body,"关闭暂存并释放内存",false,()->{h.trialMemory.clear(token);choose();});
            h.releaseButton=new java.lang.ref.WeakReference<>(release);
            h.add(body,h.label("仅复用本轮已核对的结果。未暂存的照片会重新编码。",13,false),-2,4);
        }
        int over=trial.overCount();
        if(over>0){
            action(body,"只重试超标项  ·  "+over+" 张  ›",true,this::retry);
        }
        for(BatchTrial.Scope scope:BatchTrial.Scope.values()){
            BatchTrial.Selection selected=trial.new Selection(scope);
            LinearLayout card=h.panel();h.add(body,card,-2,12);
            h.add(card,h.label(scope.label+"  ·  "+selected.size()+" 张",18,true),-2,0);
            if(selected.size()>0)h.add(card,h.label("试算合计 "+volume(selected.bytes),14,true),-2,4);
            h.add(card,h.label(scope.explanation,14,false),-2,5);
            Button button=action(card,selected.size()==0?"没有符合条件的照片":
                "选择「"+scope.label+"」  ›",false,()->confirm(selected));
            h.enable(button,selected.size()>0);
        }
        h.add(body,h.label("选定后还需确认。重新选片、改设置或重开应用会清除试算结果。",13,false),-2,12);
        action(body,"重新试算或处理全部…",false,()->{cancel();h.confirmAll();});
        action(body,"取消",false,this::cancel);
    }
    private void cancel(){h.trialMemory.clear();dialog.dismiss();}
    private void retry(){
        title("只重试超标项");
        h.add(body,h.label("原选 "+trial.total()+" 张，"+trial.overCount()+" 张超出近似目标。只试算，不保存。",15,true),-2,7);
        LinearLayout card=h.panel();h.add(body,card,-2,12);
        int[] modes={SizeRule.SHORT,0,SizeRule.SCALE,SizeRule.PIXELS};
        String[] labels={"短边","长边","边长比例","总像素","逐档缩小"};
        String[] values={"1536","2560","75","4","95 85 75"};
        String[] limits={"短边上限  ·  1 至 99999 px","长边上限  ·  1280 至 8192 px",
            "原长边的百分比  ·  0.001 至 100%","总像素上限  ·  0.001 至 999.999 MP",
            "大到小试，达标即停，可能更慢\n原片长边的 0.001 至 100%，最多三位小数。输入 2 至 6 档，用空格或 / 分隔，可带 %。"};
        int[] current={0};
        Button[] buttons=new Button[labels.length];
        TextView guide=h.label(limits[0],14,true);
        EditText field=new EditText(h);
        field.setSingleLine();field.setTextSize(21);field.setTextColor(Home.INK);
        field.setInputType(InputType.TYPE_CLASS_NUMBER|InputType.TYPE_NUMBER_FLAG_DECIMAL);
        field.setText(values[0]);field.setSelectAllOnFocus(true);field.setContentDescription(limits[0]);
        for(int row=0;row<3;row++){
            LinearLayout group=h.stack(true);h.add(card,group,-2,row==0?0:6);
            for(int col=0;col<2&&row*2+col<labels.length;col++){
                int k=row*2+col;
                Button button=h.button(labels[k],v->{
                    if(current[0]==k)return;
                    values[current[0]]=field.getText().toString();
                    h.style(buttons[current[0]],false);buttons[current[0]].setSelected(false);
                    current[0]=k;
                    h.style(buttons[k],true);buttons[k].setSelected(true);
                    // The numeric keyboard filters pasted separators and percent signs.
                    field.setInputType(k==4?InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS|
                        InputType.TYPE_TEXT_FLAG_MULTI_LINE:InputType.TYPE_CLASS_NUMBER|InputType.TYPE_NUMBER_FLAG_DECIMAL);
                    field.setSingleLine(k!=4);
                    field.setText(values[k]);field.setError(null);
                    field.setContentDescription(limits[k]);guide.setText(limits[k]);
                });
                buttons[k]=button;h.style(button,k==0);button.setSelected(k==0);
                button.setSingleLine(false);button.setMinHeight(h.dp(48));
                h.add(group,button,-2,col==0?0:6);
            }
        }
        h.add(card,guide,-2,12);h.add(card,field,-2,2);
        CheckBox hdr=new CheckBox(h);
        hdr.setText("高光优化");hdr.setTextColor(Home.INK);hdr.setTextSize(15);hdr.setMinHeight(h.dp(48));
        h.add(card,hdr,-2,4);
        h.add(card,h.label("此开关替换重试项原来的高光设置。开启后按缩小的主图重算增益图，参数不匹配会跳过。",13,false),-2,1);
        h.add(body,h.label("按原片等比缩小，长边至少 1280 px。体积目标、编码和音视频设置不变。",14,false),-2,12);
        h.add(body,h.label("已达标、按画质、未通过、未试算或重复的照片不变。主图或增益图已锁定、无法进一步缩小的也会跳过。",14,false),-2,6);
        action(body,"开始重试",true,()->{
            int k=current[0];
            String input=field.getText().toString();
            BatchRetry.Rule requested;
            try{requested=k==4?new BatchRetry.Rule(input,hdr.isChecked()):
                    new BatchRetry.Rule(modes[k],SizeRule.parse(input,k>=2),hdr.isChecked());}
            catch(IllegalArgumentException invalid){
                field.setError(k==4?invalid.getMessage():limits[k]+(k>=2?"，最多三位小数":"，请输入整数"));
                field.requestFocus();return;
            }
            dialog.dismiss();BatchRetry.start(h,trial,requested);
        });
        action(body,"返回筛选",false,this::choose);
        action(body,"取消",false,this::cancel);
    }
    private void result(BatchRetry retry){
        title("重试结果");
        LinearLayout card=h.panel();h.add(body,card,-2,12);
        h.add(card,h.label(retry.headline(),18,true),-2,0);
        h.add(card,h.label(retry.summary(),14,false),-2,6);
        h.add(body,h.label(retry.count()>0?"尚未保存照片。只采用勾选项的设置和试算，其余照片保持原样。":
            "尚未保存照片。本次没有可采用的方案，原试算和设置都已保留。",14,false),-2,12);
        new Review(retry);
    }
    /** Bound to this page only. A detached listener must never update a later review. */
    private final class Review {
        final BatchRetry retry;
        final int shown=page;
        final ArrayList<CheckBox> boxes=new ArrayList<>();
        TextView totals;
        Button apply,all,none;
        boolean syncing;
        Review(BatchRetry proposal){
            retry=proposal;
            if(retry.count()>0){
                LinearLayout selection=h.panel();h.add(body,selection,-2,12);
                totals=h.label("",16,true);
                totals.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
                h.add(selection,totals,-2,0);
                LinearLayout buttons=h.stack(true);h.add(selection,buttons,-2,8);
                all=action(buttons,"全选",false,()->select(true));
                none=action(buttons,"清空",false,()->select(false));
                apply=action(selection,"采用",true,()->{
                    if(retry.checkedCount()==0)return;
                    dialog.dismiss();retry.adopt(h);
                });
                update();
            }
            action(body,"换个尺寸重试",false,()->{retry.discard(h);retry();});
            action(body,"取消",false,()->{
                retry.discard(h);cancel();h.status.setText("未采用，原试算和设置未变");
            });
            h.add(body,h.label("按原选片编号",15,true),-2,14);
            for(BatchRetry.Entry row:retry.entries())entry(row);
            if(retry.count()>0)action(body,"返回勾选汇总",false,()->scroll.scrollTo(0,0));
        }
        void update(){
            int n=retry.checkedCount();
            totals.setText(retry.totals());
            apply.setText("采用 "+n+" 张");
            h.enable(apply,n>0);h.enable(all,n<retry.count());h.enable(none,n>0);
        }
        void select(boolean checked){
            syncing=true;
            try{
                retry.checkAll(checked);
                for(CheckBox box:boxes)box.setChecked(checked);
            }finally{syncing=false;}
            update();
        }
        void entry(BatchRetry.Entry row){
            int i=row.index;
            LinearLayout card=h.panel();h.add(body,card,-2,10);
            if(retry.eligible(i)){
                CheckBox box=new CheckBox(h);
                box.setSingleLine(false);box.setMinHeight(h.dp(48));
                box.setTextSize(16);box.setTextColor(Home.INK);
                box.setText(row.title());box.setChecked(retry.checked(i));
                box.setOnCheckedChangeListener((button,checked)->{
                    if(syncing||shown!=page||!dialog.isShowing())return;
                    retry.check(i,checked);update();
                });
                boxes.add(box);h.add(card,box,-2,0);
            }else h.add(card,h.label(row.title(),15,true),-2,0);
            h.add(card,h.label("原试算 "+BatchStats.bytes(trial.bytes(i))+"  ·  目标 "+BatchStats.bytes(trial.limit(i)),14,false),-2,5);
            String history=row.history();
            if(history.isEmpty())return;
            TextView details=h.label(history,14,false);
            if(retry.entries().size()>1){
                details.setVisibility(View.GONE);
                String what="第 "+(i+1)+" 张记录";
                Button more=h.button("查看"+what,v->{
                    if(shown!=page||!dialog.isShowing())return;
                    boolean open=details.getVisibility()!=View.VISIBLE;
                    details.setVisibility(open?View.VISIBLE:View.GONE);
                    ((Button)v).setText((open?"收起":"查看")+what);
                });
                more.setSingleLine(false);more.setMinHeight(h.dp(48));
                more.setPadding(h.dp(8),h.dp(9),h.dp(8),h.dp(9));
                h.add(card,more,-2,8);
            }
            h.add(card,details,-2,8);
        }
    }
    private boolean ready(boolean current){
        if(current&&trial.ownsSheet(ticket)&&!h.stopped&&!h.isFinishing()&&h.currentTrial(trial))return true;
        page++;
        dialog.dismiss();
        if(!h.closed&&!h.busy&&!h.stopped&&!h.isFinishing())
            h.status.setText("试算或选片已变化，请重新打开筛选另存");
        return false;
    }
    // A page holds at most six live checkboxes, even for a very large selection.
    // The editing state is separate from the immutable export snapshot.
    private final class Picker {
        static final int PAGE=6;
        final BatchTrial.Picking selection;
        final ArrayList<CheckBox> visible=new ArrayList<>();
        boolean remember,syncing;
        int first;
        TextView totals;
        Button all,none,next;
        Picker(BatchTrial.Selection range,boolean resume){
            selection=range.edit();remember=resume;
        }
        void show(int start){
            if(!ready(selection.current(trial))||start<0||start>=selection.size())return;
            first=start;
            title("挑选另存");
            int end=Math.min(first+PAGE,selection.size());
            boolean paged=selection.size()>PAGE;
            String info=selection.scope().label+"  ·  按原选片编号";
            if(paged)info+="  ·  第 "+(first/PAGE+1)+" / "+((selection.size()-1)/PAGE+1)+" 页";
            h.add(body,h.label(info,15,true),-2,5);
            LinearLayout summary=h.panel();h.add(body,summary,-2,10);
            totals=h.label("",16,true);
            totals.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
            h.add(summary,totals,-2,0);
            if(paged)h.add(summary,h.label("全选、清空和反选都作用于所有页。",13,false),-2,5);
            LinearLayout bar=h.stack(true);h.add(summary,bar,-2,6);
            all=action(bar,"全选",false,()->change(()->selection.all(true)));
            none=action(bar,"清空",false,()->change(()->selection.all(false)));
            action(bar,"反选",false,()->change(selection::invert));
            visible.clear();
            for(int p=first;p<end;p++)row(p);
            if(paged){
                LinearLayout nav=h.stack(true);h.add(body,nav,-2,4);
                Button prev=action(nav,"上一页",false,()->show(start-PAGE));
                Button more=action(nav,"下一页",false,()->show(end));
                h.enable(prev,first>0);h.enable(more,end<selection.size());
            }
            next=action(body,"下一步",true,()->{
                if(selection.count()==0||!ready(selection.current(trial)))return;
                confirm(selection.snapshot(),this,remember);
            });
            action(body,"更换范围",false,BatchScopeSheet.this::choose);
            action(body,"取消",false,BatchScopeSheet.this::cancel);
            update();
        }
        void row(int position){
            final int shown=page;
            LinearLayout card=h.panel();h.add(body,card,-2,8);
            CheckBox box=new CheckBox(h);
            box.setTextColor(Home.INK);box.setTextSize(16);
            box.setSingleLine(false);box.setMinHeight(h.dp(48));
            box.setText(selection.label(position));box.setChecked(selection.checked(position));
            box.setOnCheckedChangeListener((v,value)->{
                if(syncing||shown!=page||!dialog.isShowing()||!trial.ownsSheet(ticket))return;
                selection.set(position,value);update();
            });
            visible.add(box);h.add(card,box,-2,0);
        }
        void change(Runnable operation){
            operation.run();syncing=true;
            try{
                for(int i=0;i<visible.size();i++)
                    visible.get(i).setChecked(selection.checked(first+i));
            }finally{syncing=false;}
            update();
        }
        void update(){
            totals.setText(selection.summary());
            int count=selection.count();
            h.enable(all,count<selection.size());h.enable(none,count>0);
            next.setText("下一步  ·  "+count+" 张  ·  "+volume(selection.bytes()));
            h.enable(next,count>0);
        }
    }
    private void numbers(LinearLayout card,BatchTrial.Selection selected){
        final int chunk=18;
        TextView text=h.label(selected.numbers(0,chunk),15,true);
        h.add(card,text,-2,6);
        if(selected.size()<=chunk)return;
        text.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        LinearLayout nav=h.stack(true);h.add(card,nav,-2,4);
        class Pages {
            int first;
            final Button prev=action(nav,"上一组编号",false,()->show(first-chunk));
            final Button next=action(nav,"下一组编号",false,()->show(first+chunk));
            void show(int offset){
                if(offset<0||offset>=selected.size())return;
                first=offset;
                text.setText("第 "+(first/chunk+1)+" / "+((selected.size()-1)/chunk+1)+" 组\n"+selected.numbers(first,chunk));
                h.enable(prev,first>0);h.enable(next,first+chunk<selected.size());
            }
        }
        new Pages().show(0);
    }
    private void confirm(BatchTrial.Selection selected){
        confirm(selected,null,h.prefs.getBoolean("resume",false));
    }
    private void confirm(BatchTrial.Selection selected,Picker picker,boolean remember){
        if(!ready(selected.current(trial)))return;
        title(picker==null?"确认筛选另存":"确认所选照片");
        LinearLayout card=h.panel();h.add(body,card,-2,12);
        h.add(card,h.label(selected.scope.label,18,true),-2,0);
        h.add(card,h.label("试算合计 "+volume(selected.bytes),14,true),-2,4);
        h.add(card,h.label(selected.counts(),15,true),-2,8);
        if(picker!=null){
            numbers(card,selected);
            h.add(card,h.label(picker.selection.summary(),14,true),-2,6);
        }
        h.add(card,h.label(selected.scope.explanation,14,false),-2,6);
        h.add(card,h.label("未试算、失败和本轮重复项不入选。",14,false),-2,5);
        h.add(body,h.label("保存到 Pictures/Luma",16,true),-2,15);
        h.add(body,h.label("原片保留，副本额外占空间。逐张核对原片和结果，有变化会跳过。仅跳过已核实的同一原片和方案。请保持应用在前台。",14,false),-2,6);
        CheckBox resume=new CheckBox(h);
        resume.setSingleLine(false);
        resume.setText("记住进度，仅续做同一原片和方案");resume.setTextColor(Home.INK);resume.setTextSize(15);
        resume.setChecked(remember);
        resume.setMinHeight(h.dp(48));h.add(body,resume,-2,10);
        h.add(body,h.label("仅在本机记录副本编号和校验值，不保存试算清单。重新选片会清空单张设置，重试项需重新试算并重试到同一方案才能续做。不能保证全局去重。",13,false),-2,1);
        action(body,picker==null?"挑选另存":"返回编辑",false,()->{
            if(!ready(selected.current(trial)))return;
            Picker edit=picker==null?new Picker(selected,resume.isChecked()):picker;
            edit.remember=resume.isChecked();edit.show(edit.first);
        });
        action(body,"开始另存 "+selected.size()+" 张",true,()->{
            if(!ready(selected.current(trial)))return;
            page++;dialog.dismiss();h.filtered(resume.isChecked(),selected);
        });
        action(body,"更换范围",false,this::choose);
        action(body,"取消",false,this::cancel);
    }
}
