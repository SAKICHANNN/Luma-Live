package studio.luma.live;

import android.app.*;
import android.graphics.*;
import android.content.pm.ActivityInfo;
import android.media.*;
import android.view.*;
import android.widget.*;

final class Viewer {
    static void followTitle(Home h,FrameLayout frame,View below,FrameLayout.LayoutParams layout){
        if(h.getResources().getConfiguration().fontScale<=1f)return;
        View badge=frame.findViewWithTag("luma.compare.badge");
        int margin=layout.topMargin;
        badge.addOnLayoutChangeListener((v,l,t,r,b,ol,ot,or,ob)->{
            int top=margin+Math.max(0,b-t-h.dp(55));
            if(layout.topMargin!=top){layout.topMargin=top;below.setLayoutParams(layout);}
        });
    }
    static Dialog screen(Home h,FrameLayout root,String label){
        Dialog d=new Dialog(h,android.R.style.Theme_Material_NoActionBar_Fullscreen);
        h.dialog=d;
        root.setBackgroundColor(0xff090f1c);
        root.setOnApplyWindowInsetsListener((v,in)->{
            v.setPadding(in.getSystemWindowInsetLeft(),in.getSystemWindowInsetTop(),
                in.getSystemWindowInsetRight(),in.getSystemWindowInsetBottom());
            return in;
        });
        TextView badge=h.label(label,14,true);
        badge.setTextColor(Color.WHITE);badge.setGravity(Gravity.CENTER);
        badge.setTag("luma.compare.badge");
        badge.setAccessibilityHeading(true);
        int bh=h.flexible(badge,55);
        FrameLayout.LayoutParams p=new FrameLayout.LayoutParams(-1,bh<0?bh:h.dp(bh),Gravity.TOP);
        p.topMargin=h.dp(8);root.addView(badge,p);
        Button dismiss=h.button("完成",v->d.dismiss());h.style(dismiss,true);
        dismiss.setContentDescription("完成，返回上一页");
        FrameLayout.LayoutParams close=new FrameLayout.LayoutParams(h.dp(104),h.dp(48),Gravity.BOTTOM|Gravity.CENTER_HORIZONTAL);
        close.bottomMargin=h.dp(16);root.addView(dismiss,close);
        d.setContentView(root);d.setOnDismissListener(v->{if(h.dialog==d)h.dialog=null;});
        return d;
    }
    static void compare(Home h,Bitmap a,Bitmap b,int sample){
        compare(h,a,b,sample,null,null,null,null,null);
    }
    static void compare(Home h,Bitmap a,Bitmap b,int sample,String left,String right,String firstInfo,String secondInfo,Runnable back){
        FrameLayout f=new FrameLayout(h);
        Split image=new Split(h,a,b);f.addView(image,-1,-1);
        String pair=back==null?(b==null?"原片":"原片     │     副本"):left+"     │     "+right;
        if(back!=null)image.setContentDescription("左侧"+left+"，右侧"+right+"。拖动对比分界线，双指缩放");
        String title=pair+(sample==1?"   ·   全分辨率":sample==2?"   ·   半尺寸预览":"   ·   缩小预览");
        boolean layers=Imaging.has(a)&&(b==null || Imaging.has(b));
        Display screen=h.getWindow().getDecorView().getDisplay();
        boolean hdr=layers && screen!=null && screen.isHdr();
        Dialog d=screen(h,f,title+(hdr?"":layers?"   ·   SDR 屏幕":"   ·   SDR 预览"));
        if(back!=null)d.setOnDismissListener(v->{
            if(h.dialog==d)h.dialog=null;
            if(!h.closed&&!h.stopped&&!h.isFinishing()&&!h.isDestroyed())back.run();
        });
        if(back!=null){
            LinearLayout sizes=h.stack(true);
            for(String text:new String[]{firstInfo,secondInfo}){
                TextView value=h.label(text,12,false);
                value.setTextColor(0xffe5edff);
                value.setGravity(Gravity.CENTER);
                android.graphics.drawable.GradientDrawable glass=new android.graphics.drawable.GradientDrawable();
                glass.setCornerRadius(h.dp(16));
                glass.setColor(0xc91e2b46);
                glass.setStroke(h.dp(1),0x33ffffff);value.setBackground(glass);
                h.add(sizes,value,h.flexible(value,48),4);
            }
            FrameLayout.LayoutParams row=new FrameLayout.LayoutParams(-1,-2,Gravity.TOP);
            row.setMargins(h.dp(12),h.dp(hdr?117:66),h.dp(16),0);f.addView(sizes,row);
            followTitle(h,f,sizes,row);
            f.addOnLayoutChangeListener((v,l,t,r,bt,ol,ot,or,ob)->{
                int available=bt-t-v.getPaddingTop()-v.getPaddingBottom();
                sizes.setVisibility(available<h.dp(hdr?625:490)?View.GONE:View.VISIBLE);
            });
        }
        if(hdr){
            Window window=d.getWindow();
            window.setColorMode(ActivityInfo.COLOR_MODE_HDR);
            Button toggle=h.button("HDR  ·  切到 SDR",v->{
                boolean next=window.getColorMode()!=ActivityInfo.COLOR_MODE_HDR;
                window.setColorMode(next?ActivityInfo.COLOR_MODE_HDR:ActivityInfo.COLOR_MODE_DEFAULT);
                ((Button)v).setText(next?"HDR  ·  切到 SDR":"SDR  ·  切到 HDR");
                image.invalidate();
            });
            FrameLayout.LayoutParams r=new FrameLayout.LayoutParams(h.dp(158),h.dp(46),Gravity.TOP|Gravity.CENTER_HORIZONTAL);
            r.topMargin=h.dp(75);f.addView(toggle,r);
            followTitle(h,f,toggle,r);
        }
        TextView hint=h.label((b==null?"":"拖动分隔线   ·   ")+"双指缩放   ·   双击复位",13,false);
        hint.setGravity(Gravity.CENTER);hint.setTextColor(Color.WHITE);
        int hh=h.flexible(hint,42);
        FrameLayout.LayoutParams p=new FrameLayout.LayoutParams(-1,hh<0?hh:h.dp(hh),Gravity.BOTTOM);p.bottomMargin=h.dp(68);f.addView(hint,p);
        d.show();
    }
    static final class Split extends View {
        final Bitmap a,b;
        final Paint brush=new Paint(Paint.ANTI_ALIAS_FLAG|Paint.FILTER_BITMAP_FLAG);
        final ScaleGestureDetector pinch;
        final GestureDetector taps;
        float zoom=1,panX,panY,border=.5f,lastX,lastY;
        boolean divider=false,single=false,reset=false,dragging=false;
        float downX,downY;
        final int slop;
        final int handle;
        Split(Home h,Bitmap a,Bitmap b){
            super(h);this.a=a;this.b=b;handle=h.dp(12);
            slop=android.view.ViewConfiguration.get(h).getScaledTouchSlop();
            setContentDescription(b==null?"双指缩放照片":"左侧原片，右侧副本。拖动对比分界线，双指缩放");
            pinch=new ScaleGestureDetector(h,new ScaleGestureDetector.SimpleOnScaleGestureListener(){
                @Override public boolean onScale(ScaleGestureDetector d){
                    float next=Math.min(10,Math.max(1,zoom*d.getScaleFactor()));
                    float x=d.getFocusX()-getWidth()/2f,y=d.getFocusY()-getHeight()/2f;
                    panX=x-(x-panX)*next/zoom;panY=y-(y-panY)*next/zoom;zoom=next;
                    invalidate();return true;
                }
            });
            taps=new GestureDetector(h,new GestureDetector.SimpleOnGestureListener(){
                @Override public boolean onDown(MotionEvent e){return true;}
                @Override public boolean onDoubleTap(MotionEvent e){
                    reset=true;zoom=1;panX=panY=0;border=.5f;invalidate();return true;
                }
            });
        }
        @Override public boolean onTouchEvent(MotionEvent e){
            int action=e.getActionMasked();
            if(action==MotionEvent.ACTION_DOWN){reset=false;single=true;dragging=false;}
            pinch.onTouchEvent(e);taps.onTouchEvent(e);
            float x=e.getX(),y=e.getY();
            if(action==MotionEvent.ACTION_DOWN){
                lastX=downX=x;lastY=downY=y;
                divider=b!=null&&(zoom==1||Math.abs(x-border*getWidth())<handle*2);
            }
            if(reset||action==MotionEvent.ACTION_CANCEL||action==MotionEvent.ACTION_POINTER_DOWN||
               action==MotionEvent.ACTION_POINTER_UP||pinch.isInProgress()||e.getPointerCount()!=1)single=false;
            // A release can be the only event carrying the final coordinate.
            // Do not treat a tap, a second finger or a cancelled gesture as a drag.
            if(single&&getWidth()>0&&(action==MotionEvent.ACTION_MOVE||action==MotionEvent.ACTION_UP)){
                if(!dragging)dragging=divider?Math.abs(x-downX)>slop:Math.hypot(x-downX,y-downY)>slop;
                if(dragging){
                    if(divider)border=Math.max(.02f,Math.min(.98f,x/getWidth()));
                    else{panX+=x-lastX;panY+=y-lastY;}
                    lastX=x;lastY=y;invalidate();
                }
            }
            if(action==MotionEvent.ACTION_UP)single=false;
            return true;
        }
        @Override protected void onDraw(Canvas c){
            int w=getWidth(),h=getHeight();
            float fit=Math.min((float)w/a.getWidth(),h*.78f/a.getHeight())*zoom;
            float x=a.getWidth()*fit*.5f,y=a.getHeight()*fit*.5f;
            float maxX=Math.max(0,x-w*.5f),maxY=Math.max(0,y-h*.39f);
            panX=Math.min(maxX,Math.max(-maxX,panX));panY=Math.min(maxY,Math.max(-maxY,panY));
            RectF dest=new RectF(w*.5f+panX-x,h*.47f+panY-y,w*.5f+panX+x,h*.47f+panY+y);
            c.drawBitmap(a,null,dest,brush);
            if(b==null)return;
            float at=w*border;
            c.save();c.clipRect(at,0,w,h);c.drawBitmap(b,null,dest,brush);c.restore();
            brush.setColor(Color.WHITE);brush.setStrokeWidth(3);
            c.drawLine(at,Math.max(h*.08f,dest.top),at,Math.min(h*.86f,dest.bottom),brush);
            c.drawCircle(at,h*.47f,handle,brush);
            brush.setColor(Home.BLUE);brush.setStrokeWidth(3);
            c.drawLine(at-handle*.2f,h*.47f-handle*.4f,at-handle*.2f,h*.47f+handle*.4f,brush);
            c.drawLine(at+handle*.2f,h*.47f-handle*.4f,at+handle*.2f,h*.47f+handle*.4f,brush);
        }
    }
    static boolean foreground(Home h){
        return !h.closed&&!h.stopped&&!h.background&&!h.isChangingConfigurations()&&!h.isFinishing()&&!h.isDestroyed();
    }
    static boolean current(Home h,Dialog d){
        return foreground(h)&&h.dialog==d&&d.isShowing();
    }
    // Dialog dismissal is delivered later. Only the old player owns its callbacks and resources.
    static boolean openPlayer(Home h,Dialog d,View callbacks,Runnable dispose){
        class Owner implements Application.ActivityLifecycleCallbacks,View.OnAttachStateChangeListener {
            boolean ended;
            void finish(){
                if(ended)return;
                ended=true;
                callbacks.removeOnAttachStateChangeListener(this);
                h.unregisterActivityLifecycleCallbacks(this);
                if(h.dialog==d)h.dialog=null;
                dispose.run();
            }
            void leave(){
                finish();
                try{d.dismiss();}catch(RuntimeException ignored){}
            }
            // Cancel View posts before its handler goes away, even if onDismiss is still queued.
            public void onViewDetachedFromWindow(View v){finish();}
            public void onViewAttachedToWindow(View v){}
            public void onActivityPaused(Activity a){if(a==h)leave();}
            public void onActivityStopped(Activity a){if(a==h)leave();}
            public void onActivityDestroyed(Activity a){if(a==h)leave();}
            public void onActivityCreated(Activity a,android.os.Bundle b){}
            public void onActivityStarted(Activity a){}
            public void onActivityResumed(Activity a){}
            public void onActivitySaveInstanceState(Activity a,android.os.Bundle b){}
        }
        Owner owner=new Owner();
        d.setOnDismissListener(v->owner.finish());
        if(!foreground(h)||h.dialog!=d){owner.finish();return false;}
        h.registerActivityLifecycleCallbacks(owner);
        callbacks.addOnAttachStateChangeListener(owner);
        try{d.show();return true;}
        catch(RuntimeException unavailable){
            owner.leave();
            if(foreground(h))Toast.makeText(h.getApplicationContext(),"无法打开预览，请到手机相册查看。",Toast.LENGTH_SHORT).show();
            return false;
        }
    }
    static void release(MediaPlayer mp){
        if(mp!=null)try{mp.release();}catch(RuntimeException ignored){}
    }
    private static void playbackText(TextView badge,SurfaceView video,String title,String hint,String action){
        badge.setText(title+"  ·  "+hint);
        video.setContentDescription(action+title+"实况");
    }
    static void play(Home h,Live x,boolean sub,String title){
        if(!foreground(h))return;
        if(!OfflinePlayer.supportsMain10()){new OfflinePlayer(h,x,sub,title);return;}
        final MediaPlayer player;
        try{player=new MediaPlayer();}
        catch(RuntimeException unavailable){new OfflinePlayer(h,x,sub,title);return;}
        FrameLayout root=new FrameLayout(h);
        SurfaceView video=new SurfaceView(h);
        video.setFocusable(true);
        video.setContentDescription("正在打开"+title+"实况");
        root.addView(video,new FrameLayout.LayoutParams(-1,-1,Gravity.CENTER));
        Dialog d=screen(h,root,title+"  ·  正在打开实况…");
        TextView badge=root.findViewWithTag("luma.compare.badge");
        badge.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        boolean[] state={false,false,false,false}; // prepared, retiring, rendered, configured
        Runnable failed=()->{
            if(state[1]||!current(h,d))return;
            state[1]=true; // Error, timeout and video-info callbacks can all arrive together.
            try{d.dismiss();}catch(RuntimeException unavailable){return;}
            if(foreground(h)&&(h.dialog==null||h.dialog==d))new OfflinePlayer(h,x,sub,title);
        };
        Runnable timeout=()->{if(!state[2]&&!state[1])failed.run();};
        video.getHolder().addCallback(new SurfaceHolder.Callback(){
            public void surfaceCreated(SurfaceHolder holder){
                if(state[1]||!current(h,d))return;
                try{
                    player.setDisplay(holder);
                    if(state[3])return;
                    state[3]=true;
                    player.setDataSource(OfflinePlayer.source(x,sub));
                    player.setOnInfoListener((mp,what,extra)->{
                        if(state[1]||!current(h,d))return false;
                        if(what==MediaPlayer.MEDIA_INFO_VIDEO_RENDERING_START)state[2]=true;
                        if(what==MediaPlayer.MEDIA_INFO_VIDEO_NOT_PLAYING)root.post(failed);
                        return false;
                    });
                    root.postDelayed(timeout,3000);
                    player.setOnErrorListener((mp,a,b)->{failed.run();return true;});
                    player.setOnCompletionListener(mp->{
                        if(!state[1]&&current(h,d))playbackText(badge,video,title,"轻触画面重播","重播");
                    });
                    player.setOnPreparedListener(mp->{
                        if(state[1]||!current(h,d))return;
                        try{
                            int w=mp.getVideoWidth(),ht=mp.getVideoHeight();
                            if(w<=0||ht<=0){failed.run();return;}
                            float fit=Math.min((float)root.getWidth()/w,(root.getHeight()*.78f)/ht);
                            video.setLayoutParams(new FrameLayout.LayoutParams(Math.round(w*fit),Math.round(ht*fit),Gravity.CENTER));
                            state[0]=true;mp.start();
                            playbackText(badge,video,title,"轻触画面暂停","暂停");
                        }catch(RuntimeException unavailable){failed.run();}
                    });
                    player.prepareAsync();
                }catch(RuntimeException e){failed.run();}
            }
            public void surfaceDestroyed(SurfaceHolder s){
                if(state[1])return;
                try{
                    if(state[0]&&player.isPlaying()){
                        player.pause();
                        if(current(h,d))playbackText(badge,video,title,"已暂停，轻触继续","继续播放");
                    }
                    player.setDisplay(null);
                }catch(RuntimeException unavailable){if(current(h,d))root.post(failed);}
            }
            public void surfaceChanged(SurfaceHolder s,int i,int w,int h){}
        });
        video.setOnClickListener(v->{
            if(!state[0]||state[1]||!current(h,d))return;
            try{
                if(player.isPlaying()){
                    player.pause();
                    playbackText(badge,video,title,"已暂停，轻触继续","继续播放");
                }else{
                    player.start();
                    playbackText(badge,video,title,"轻触画面暂停","暂停");
                }
            }catch(RuntimeException unavailable){failed.run();}
        });
        openPlayer(h,d,root,()->{
            state[1]=true;
            root.removeCallbacks(timeout);root.removeCallbacks(failed);
            release(player);
        });
    }
}
