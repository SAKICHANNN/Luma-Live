package studio.luma.live;

import android.content.res.ColorStateList;
import android.graphics.*;
import android.graphics.drawable.GradientDrawable;
import android.view.*;
import android.widget.*;
import static studio.luma.live.SimpleBatch.*;

/** One page for a single photo or a whole selection, with one main action per state. */
final class SimplePage extends SimpleStyle {
    private final FrameLayout layer;
    private final ScrollView scroll;
    private final LinearLayout content;
    private final SimpleMenus menus;
    private TextView counter,progressLine,progressHelp;
    private Button play,halt;
    private ProgressBar progress;
    private ImageView picture;
    private boolean showingCopy,previewFailed;
    private SimpleBatch mixed;
    private String caption,spoken;

    SimplePage(Start home,FrameLayout parent){
        super(home);
        menus=new SimpleMenus(h);
        layer=new FrameLayout(h);
        layer.setBackground(new GradientDrawable(GradientDrawable.Orientation.TL_BR,
                new int[]{0x5cefffff,0x64f2f4ff,0x55fffaff}));
        layer.setOnApplyWindowInsetsListener((v,in)->{
            v.setPadding(in.getSystemWindowInsetLeft(),in.getSystemWindowInsetTop(),
                         in.getSystemWindowInsetRight(),in.getSystemWindowInsetBottom());
            return in;
        });
        parent.addView(layer,-1,-1);
        scroll=new ScrollView(h){
            @Override protected void onMeasure(int w,int height){
                int allowed=Math.min(MeasureSpec.getSize(w),dp(540));
                super.onMeasure(MeasureSpec.makeMeasureSpec(allowed,MeasureSpec.EXACTLY),height);
            }
        };
        scroll.setFillViewport(true);scroll.setVerticalScrollBarEnabled(false);
        scroll.setOverScrollMode(View.OVER_SCROLL_IF_CONTENT_SCROLLS);
        layer.addView(scroll,new FrameLayout.LayoutParams(-1,-1,Gravity.CENTER_HORIZONTAL));
        content=col();content.setGravity(Gravity.CENTER_HORIZONTAL);
        scroll.addView(content,new FrameLayout.LayoutParams(-1,-2));
    }
    void hide(){layer.setVisibility(View.GONE);closeSheet();}
    void show(){layer.setVisibility(View.VISIBLE);layer.requestApplyInsets();}
    void closeSheet(){menus.close();}
    void more(){menus.more();}
    void confirmProfessional(){menus.confirmProfessional();}
    void confirmDiscard(SimpleFiles expected){menus.confirmDiscard(expected);}
    void waiting(){
        start(false);
        space(content,20,1);
        block(content,heading("正在核对上一轮结果"),0);
        note("请稍候，核对完成后就能继续选择照片。",16);
        space(content,20,1);
    }
    private boolean shortView(){return h.getResources().getConfiguration().screenHeightDp<665;}
    private int compact(int usual,int small){return shortView()?small:usual;}
    private void start(boolean showMenu){
        h.surface++;
        closeSheet();
        content.removeAllViews();
        picture=null;play=null;counter=null;mixed=null;caption=spoken=null;
        int side=h.getResources().getConfiguration().screenWidthDp<360?17:23;
        content.setPadding(dp(side),dp(compact(12,6)),dp(side),dp(compact(22,12)));
        block(content,header(showMenu,h::more),0);
        scroll.scrollTo(0,0);
    }
    private void note(String s,int gap){
        if(s!=null&&!s.isEmpty())block(content,label(s,14,SOFT,false),gap);
    }
    void empty(String msg){
        start(true);
        space(content,18,1.2f);
        int ht=compact(226,170);
        fixed(content,art(ht),-1,ht,0);
        TextView title=heading("给实况照片瘦身");
        title.setTextSize(h.getResources().getConfiguration().screenWidthDp<355?26:30);
        block(content,title,20);
        block(content,label("支持 OPPO 实况照片，可以一次选多张。",15,SOFT,false),12);
        note(msg,15);
        space(content,32,1.6f);
        block(content,button("选择照片",ACTION,h::choosePhotos),0);
        fixed(content,safety("只在本机处理，原片保持不变"),-1,-2,18);
    }

    void progress(boolean write,int total){
        start(false);
        space(content,12,1);
        int ht=compact(174,112);
        fixed(content,art(ht),-1,ht,0);
        progressLine=heading(write?"正在保存副本":"正在检查照片");
        progressLine.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        block(content,progressLine,20);
        progress=new ProgressBar(h,null,android.R.attr.progressBarStyleHorizontal);
        progress.setProgressTintList(ColorStateList.valueOf(BLUE));
        progress.setProgressBackgroundTintList(ColorStateList.valueOf(0x30ffffff));
        progress.setMax(1000);
        progress.setIndeterminate(!write);
        fixed(content,progress,-1,12,20);
        counter=label("",16,INK,true);block(content,counter,10);
        progressHelp=label(write?"请保持 Luma 在前台，原片不会改动。":"正在确认哪些照片可以变小。",14,SOFT,false);
        block(content,progressHelp,10);
        space(content,22,1);
        halt=button(write?"停止保存":"停止检查",GLASS,h::stopJob);
        block(content,halt,0);
        progressValue(1,total,0);
    }
    void progressValue(int i,int total,int percent){
        if(total<1)return;
        counter.setText("第 "+i+" 张，共 "+total+" 张");
        progress.setProgress((int)((100L*(i-1)+percent)*10/total),true);
    }
    void stopping(){
        if(halt==null)return;
        halt.setVisibility(View.INVISIBLE);
        progressLine.setText("正在停止");
        progressHelp.setText("已保存的副本会保留。");
    }

    private void preview(int n,boolean saved){
        showingCopy=saved;
        FrameLayout box=new FrameLayout(h);
        box.setBackground(glass(28));box.setClipToOutline(true);
        box.setElevation(dp(5));box.setOutlineSpotShadowColor(0xff7990d0);
        picture=new ImageView(h);
        picture.setScaleType(ImageView.ScaleType.FIT_CENTER);
        final long ticket=h.surface;
        picture.setOnClickListener(v->{if(h.accepts(ticket))expand();});
        picture.setContentDescription(saved?"放大副本，对比原片":"放大原片");
        picture.setFocusable(true);
        box.addView(picture,-1,-1);
        play=button("播放实况",GLASS,h::play);
        play.setTextSize(13);
        play.setPadding(dp(13),dp(4),dp(15),dp(4));
        play.setCompoundDrawablesWithIntrinsicBounds(new Glyph(5,INK),null,null,null);
        play.setCompoundDrawablePadding(dp(2));
        FrameLayout.LayoutParams ctl=new FrameLayout.LayoutParams(-2,-2,Gravity.CENTER_HORIZONTAL|Gravity.BOTTOM);
        ctl.bottomMargin=dp(10);box.addView(play,ctl);
        if(n>1){
            for(int side:new int[]{-1,1}){
                FrameLayout.LayoutParams p=new FrameLayout.LayoutParams(dp(48),dp(48),Gravity.CENTER_VERTICAL|
                        (side<0?Gravity.START:Gravity.END));
                p.leftMargin=p.rightMargin=dp(6);
                box.addView(arrow(side==1,()->h.nextPhoto(side)),p);
            }
        }
        counter=label("",13,SOFT,false);
        counter.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        int ht=compact(213,157);
        fixed(content,box,-1,ht,0);
        block(content,counter,8);
    }
    private void expand(){
        SimpleFiles job=h.inspected();
        Item selected=h.selected();
        if(job!=null&&selected!=null)SimpleDetail.open(h,job,selected,showingCopy);
    }
    private static String positionLabel(int i,int n,boolean saved){
        return (saved?"副本":"原片")+(n>1?"，第 "+(i+1)+" 张，共 "+n+" 张":"");
    }
    private int checkedNumber(int i,int n,boolean saved){
        Item current=h.selected();
        if(current!=null)return current.index+1;
        // A scan can finish before the screen is active. Never guess an index
        // if some saved rows have no preview receipt.
        State visible=!saved?State.READY:mixed.count(State.SAVED)>0?State.SAVED:State.REMEMBERED;
        if(visible==State.SAVED&&mixed.count(State.REMEMBERED)==n)return 0;
        if(mixed.count(visible)==n)
            for(Item row:mixed.items)if(row.state==visible&&i--==0)return row.index+1;
        return 0;
    }
    void showPosition(int i,int n,boolean saved,boolean loading){
        if(picture==null)return;
        if(!loading){
            picture.setImageDrawable(null);
            previewFailed=false;
            String kind=saved?"副本":"原片";
            spoken=positionLabel(i,n,saved);
            caption=kind+(n>1?"   "+(i+1)+" / "+n:"");
            if(mixed!=null){
                int number=checkedNumber(i,n,saved);
                String order=number>0?"本次检查第 "+number+" 张":"";
                caption=(number>0?order+" · ":"")+kind+(n>1?"预览 "+(i+1)+" / "+n:"");
                spoken=(number>0?order+"，":"")+kind+(n>1?"预览第 "+(i+1)+" 张，共 "+n+" 张":"");
            }
            counter.setContentDescription(spoken);
            counter.setText(caption);
        }
        play.setEnabled(false);
        play.setContentDescription((loading?"正在打开实况，":"正在读取")+spoken);
        play.setText(loading?"正在打开…":"正在读取…");
    }
    void image(Bitmap image){
        if(picture==null)return;
        if(image==null){cannotOpen();return;}
        picture.setImageBitmap(image);playable();
    }
    void playable(){
        if(play==null)return;
        if(previewFailed){counter.setContentDescription(spoken);counter.setText(caption);previewFailed=false;}
        play.setContentDescription(showingCopy?"播放副本实况":"播放原片实况");
        play.setText("播放实况");play.setEnabled(true);
    }
    static String openHelp(boolean copy){
        return copy?"请到相册找 Luma，或用文件管理打开 Pictures/Luma。":"请确认原片还在手机上，再重新选择。";
    }
    void cannotOpen(){
        if(play==null)return;
        previewFailed=true;
        String help=openHelp(showingCopy);
        counter.setContentDescription(spoken+"，预览失败。"+help);
        counter.setText(caption+"\n"+help);
        play.setContentDescription("预览失败");
        play.setText("预览失败");
        play.setEnabled(false);
    }
    private View comparison(Totals t,boolean done){
        return new Sizes(t,done);
    }

    /** Keep both values readable, including at 200% system text size. */
    private final class Sizes extends LinearLayout {
        final TextView[] titles=new TextView[2], amounts=new TextView[2];
        final LinearLayout[] columns=new LinearLayout[2];
        final TextView arrow=label("→",22,SOFT,false);
        int mode=-1;

        Sizes(Totals t,boolean done){
            super(h);
            setGravity(Gravity.CENTER);
            setBaselineAligned(false);
            for(int i=0;i<2;i++){
                titles[i]=label(i==0?"原片":done?"副本另占":"预计另占",13,SOFT,false);
                amounts[i]=label(size(i==0?t.before:t.after),23,i==0?INK:done?GREEN:BLUE,true);
                columns[i]=col();
                columns[i].setGravity(Gravity.CENTER_VERTICAL);
                columns[i].setBaselineAligned(false);
                block(columns[i],titles[i],0);block(columns[i],amounts[i],4);
                addView(columns[i],-1,-2);
                if(i==0){
                    arrow.setMinWidth(dp(32));
                    arrow.setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO);
                    addView(arrow,-2,-2);
                }
            }
        }
        private int width(TextView v){
            return (int)Math.ceil(android.text.Layout.getDesiredWidth(v.getText(),v.getPaint()))+dp(2);
        }
        @Override protected void onMeasure(int w,int hSpec){
            int available=MeasureSpec.getSize(w);
            int a=Math.max(width(titles[0]),width(titles[1]));
            int b=Math.max(width(amounts[0]),width(amounts[1]));
            int across=2*Math.max(a,b)+Math.max(dp(32),width(arrow))+dp(8);
            int next=available>=across?0:available>=a+b+dp(12)?1:2;
            if(next!=mode){
                mode=next;
                boolean rows=mode==1;
                setOrientation(mode==0?HORIZONTAL:VERTICAL);
                arrow.setVisibility(mode==0?VISIBLE:GONE);
                for(int i=0;i<2;i++){
                    LinearLayout col=columns[i];
                    col.setOrientation(rows?HORIZONTAL:VERTICAL);
                    LayoutParams c=(LayoutParams)col.getLayoutParams();
                    c.width=mode==0?0:-1;c.weight=mode==0?1:0;c.topMargin=mode==0||i==0?0:dp(8);
                    LayoutParams left=(LayoutParams)titles[i].getLayoutParams();
                    left.width=rows?0:-1;left.weight=rows?1:0;
                    titles[i].setGravity(rows?Gravity.START|Gravity.CENTER_VERTICAL:Gravity.CENTER);
                    LayoutParams right=(LayoutParams)amounts[i].getLayoutParams();
                    right.width=rows?-2:-1;right.topMargin=rows?0:dp(4);
                    amounts[i].setGravity(rows?Gravity.END|Gravity.CENTER_VERTICAL:Gravity.CENTER);
                    col.forceLayout();
                }
            }
            super.onMeasure(w,hSpec);
        }
    }
    private static String issueText(SimpleBatch b,Totals t){
        StringBuilder lines=new StringBuilder();
        int prior=b.count(State.REMEMBERED),other=b.count(State.OTHER);
        int skipped=t.skipped-prior-other;
        // When nothing new is ready, the heading already counts earlier copies.
        if(prior>0&&(b.started()||b.interrupted||t.ready>0||t.check>0))part(lines,"本次已存过 "+prior+" 张");
        if(other>0)part(lines,"不支持 "+other+" 张");
        if(skipped>0)part(lines,"跳过 "+skipped+" 张");
        if(t.errors>0)part(lines,(b.started()?"失败 ":b.count(State.READ)==t.errors?"无法读取 ":"无法处理 ")+t.errors+" 张");
        if(t.check>0)part(lines,"待确认 "+t.check+" 张");
        if(t.unread>0)part(lines,(b.started()?"未处理 ":"未检查 ")+t.unread+" 张");
        return lines.length()==0?"查看详情":lines.toString();
    }
    private void issues(SimpleBatch b,Totals t){
        if(t.detailCount()==0)return;
        String lines=issueText(b,t);
        Button detail=button(lines+"  ›",CLEAR,()->menus.details(b));
        detail.setContentDescription(lines.equals("查看详情")?lines:lines+"，查看详情");
        detail.setTextSize(14);
        block(content,detail,2);
    }
    private static void part(StringBuilder s,String text){
        if(s.length()>0)s.append(" · ");
        s.append(text);
    }
    private void target(SimpleBatch b){
        String title="每张约 "+b.target()/MB+" MB";
        Button choose=button(title,GLASS,()->menus.targets(b.target()));
        choose.setCompoundDrawablesWithIntrinsicBounds(null,null,new Glyph(3,INK),null);
        choose.setCompoundDrawablePadding(dp(6));
        choose.setContentDescription(title+"，调整大小");
        choose.setPadding(dp(19),dp(7),dp(14),dp(7));
        fixed(content,choose,-2,-2,compact(16,10));
    }
    private String nothing(SimpleBatch b,Totals t){
        if(t.check>0)return "请先检查相册";
        if(b.interrupted&&!b.started())return "检查已停止";
        if(b.started())return t.unread>0&&t.errors==0?"保存已停止":"这次没有保存副本";
        if(b.count(State.READ)==b.requested)return "没有读到照片";
        if(t.errors>0&&b.count(State.SMALL)==0&&b.count(State.REMEMBERED)==0)return "有照片无法处理";
        if(b.count(State.SMALL)==b.requested)return "照片已经够小了";
        if(b.count(State.REMEMBERED)>0)return "本次已存过 "+b.count(State.REMEMBERED)+" 张";
        if(b.count(State.OTHER)==b.requested)return "没找到支持的实况照片";
        return "这次没有可压缩的照片";
    }
    private String reason(SimpleBatch b,Totals t){
        if(t.check>0)return "有副本还不能确认，请先到相册的 Luma 文件夹核对。";
        if(b.count(State.STORAGE)>0)return t.saved>0?"部分副本没能写入，请先核对相册，再检查剩余空间。":State.STORAGE.hint+"。";
        if(b.count(State.BUSY)>0)return t.saved>0?"内存不足，请先核对相册，再少选几张重试。":State.BUSY.hint+"。";
        if(b.interrupted&&!b.started())return "没有写入任何照片，可以重新选择。";
        if(!b.started()&&b.count(State.READ)==b.requested)return "请先确认原片在手机上，再重新选择。";
        if(b.count(State.CHANGED)>0)return "有原片已变动，请重新选择。";
        if(b.count(State.LARGE)>0)return "暂不支持超过 80 MB 的照片。";
        if(!b.started()&&b.count(State.REMEMBERED)>0)return "仅本次跳过已存照片，重新打开后请先核对相册。";
        if(!b.started()&&b.count(State.OTHER)>0)return "请选择 OPPO 相机拍摄的实况原图，转发后可能无法处理。";
        if(b.count(State.SMALL)>0&&!b.started())return "照片已不超过目标大小，会自动跳过。";
        if(b.started()&&t.unread>0)return t.unread==1?"这张照片没有保存，可以重新选择。":"没有处理完的照片可以重新选择。";
        if(b.requested==1)return b.items.get(0).state.hint+"。";
        return "点开详情，查看每张照片的情况。";
    }
    private String guidance(SimpleBatch b,Totals t,String msg,boolean ready){
        // Keep safety notices from Start, including unknown writes after a restart.
        if(t.check>0)return reason(b,t)+(t.ready==0||msg==null||msg.isEmpty()?"":"\n"+msg);
        if(msg!=null&&!msg.isEmpty())return msg;
        if(b.count(State.STORAGE)>0||b.count(State.BUSY)>0)return reason(b,t);
        if(t.saved>0){
            if(t.unread>0)return "已停止，请先核对相册。检查剩余照片不会自动保存。";
            return "原片已保留，请到相册的 Luma 文件夹检查实况播放。";
        }
        if(b.started()&&t.unread>0&&t.errors==0)return "还没保存，检查剩余照片不会自动保存。";
        if(ready){
            if(b.count(State.CHANGED)>0||b.count(State.LARGE)>0||b.count(State.REMEMBERED)>0)return reason(b,t);
            return "存到相册的 Luma 文件夹，原片不变。";
        }
        return reason(b,t);
    }
    void summary(SimpleBatch b,Totals t,String msg,int n,boolean saved){
        start(true);
        boolean ready=!b.started()&&!b.interrupted&&t.ready>0&&t.check==0;
        boolean done=t.saved>0;
        space(content,compact(18,10),1);
        if(n>0){
            if(n<b.requested)mixed=b;
            preview(n,saved);
        }
        else{
            int ht=compact(145,116);
            fixed(content,art(ht),-1,ht,0);
        }
        String title=ready?(t.detailCount()>0?"可压缩 "+t.ready+" 张照片":t.ready+" 张实况照片"):done?"已保存 "+t.saved+" 张副本":nothing(b,t);
        TextView heading=heading(title);
        heading.setTextSize(title.length()>10?23:26);
        block(content,heading,compact(18,11));
        if(ready||done){
            block(content,comparison(t,done),compact(18,10));
            if(done){
                if(t.smaller()>0)block(content,label("副本小了 "+t.smaller()+"%",15,GREEN,true),10);
            }else target(b);
        }else if(!b.started()&&!b.interrupted&&t.check==0&&b.count(State.SMALL)>0)target(b);
        issues(b,t);
        space(content,10,1);
        note(guidance(b,t,msg,ready),0);
        final SimpleFiles review=h.reviewCandidate(b);
        if(review!=null){
            Button check=button("检查剩余照片",ACTION,()->h.reviewRemaining(review));
            check.setContentDescription("检查剩余照片，不会自动保存");
            block(content,check,12);
            if((done||saved)&&n>0)block(content,button("对比原片",GLASS,this::expand),8);
            block(content,button("重新选择",CLEAR,h::choosePhotos),4);
        }else if(ready){
            block(content,button(t.ready==1?"保存副本":"保存 "+t.ready+" 张副本",ACTION,h::saveCopies),12);
            block(content,button("重新选择",CLEAR,h::choosePhotos),4);
        }else if((done||saved)&&n>0){
            block(content,button("对比原片",ACTION,this::expand),12);
            block(content,button("再选照片",CLEAR,h::choosePhotos),4);
        }else{
            block(content,button("重新选择",ACTION,h::choosePhotos),12);
            block(content,safety("原片保持不变"),15);
        }
    }
}
