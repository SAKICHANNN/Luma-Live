package studio.luma.live;

import android.app.Dialog;
import android.graphics.*;
import android.media.*;
import android.os.SystemClock;
import android.view.*;
import android.widget.*;
import java.util.ArrayList;
import java.lang.ref.WeakReference;

/** Buffered, bounded SDR monitor for devices that cannot render Main 10.
 * Uses the original AAC via MediaPlayer. Does not write any file or change the export. */
final class OfflinePlayer implements Runnable {
    final Home h;
    final Live clip;
    final boolean sub;
    final Dialog dialog;
    final ImageView picture;
    final TextView note;
    final ArrayList<Bitmap> images=new ArrayList<>();
    final ArrayList<Integer> times=new ArrayList<>();
    MediaPlayer audio;
    volatile boolean closed;
    boolean playing,ready;
    private boolean paused,resumeAudio;
    int end,position,last=-1;
    long start;
    String state;
    private final Runnable soundTimeout=()->{if(current()&&!ready)silent();};
    private boolean current(){return !closed&&Viewer.current(h,dialog);}
    private native void frames(byte[] data,int offset,int length,boolean primary);
    static MediaDataSource source(Live x,boolean sub){
        int base=sub?x.second:x.video,len=sub?x.sub:x.main;
        return new MediaDataSource(){
            @Override public long getSize(){return len;}
            @Override public int readAt(long pos,byte[] b,int start,int size){
                if(size==0)return 0;
                if(pos<0||pos>=len)return -1;
                int n=Math.min(size,len-(int)pos);
                System.arraycopy(x.data,base+(int)pos,b,start,n);
                return n;
            }
            @Override public void close(){}
        };
    }
    static boolean supportsMain10(){
        try{
            for(MediaCodecInfo codec:new MediaCodecList(MediaCodecList.REGULAR_CODECS).getCodecInfos()){
                if(codec.isEncoder())continue;
                for(String type:codec.getSupportedTypes())if(type.equalsIgnoreCase("video/hevc"))
                    for(MediaCodecInfo.CodecProfileLevel p:codec.getCapabilitiesForType(type).profileLevels)
                        if(p.profile==MediaCodecInfo.CodecProfileLevel.HEVCProfileMain10 ||
                           p.profile==MediaCodecInfo.CodecProfileLevel.HEVCProfileMain10HDR10 ||
                           p.profile==MediaCodecInfo.CodecProfileLevel.HEVCProfileMain10HDR10Plus)return true;
            }
        }catch(RuntimeException ignored){}
        return false;
    }
    OfflinePlayer(Home h,Live x,boolean secondary,String title){
        this.h=h;clip=x;sub=secondary;
        FrameLayout root=new FrameLayout(h);
        picture=new ImageView(h);picture.setScaleType(ImageView.ScaleType.FIT_CENTER);
        picture.setFocusable(true);
        picture.setContentDescription("正在准备实况");
        root.addView(picture,-1,-1);
        dialog=Viewer.screen(h,root,title+" · 预览亮度可能不同\n请在手机相册核对 HDR 效果");
        note=h.label("正在准备实况…",14,false);
        note.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        note.setGravity(Gravity.CENTER);note.setTextColor(Color.WHITE);
        int height=h.flexible(note,48);
        FrameLayout.LayoutParams p=new FrameLayout.LayoutParams(-1,height<0?height:h.dp(height),Gravity.BOTTOM);
        p.bottomMargin=h.dp(68);root.addView(note,p);
        picture.setOnClickListener(v->{
            if(!ready||!current())return;
            if(playing){
                playing=false;paused=true;
                resumeAudio=pauseAudio();
                picture.removeCallbacks(this);
                hint("已暂停，轻触继续","继续播放实况");return;
            }
            play();
        });
        if(!Viewer.openPlayer(h,dialog,picture,()->{
            closed=true;ready=false;playing=false;
            picture.removeCallbacks(this);picture.removeCallbacks(soundTimeout);
            releaseAudio();
            picture.setImageDrawable(null);
        }))return;
        WeakReference<OfflinePlayer> queued=new WeakReference<>(this);
        try{
            h.worker.execute(()->{
                OfflinePlayer player=queued.get();
                if(player!=null)player.decode();
            });
        }catch(RuntimeException unavailable){if(current())failed();}
    }
    private void decode(){
        if(closed||h.closed)return;
        Live x=clip;
        try{
            System.loadLibrary("luma");
            frames(x.data,sub?x.second:x.video,sub?x.sub:x.main,!sub);
            h.runOnUiThread(()->{
                if(!current())return;
                if(images.isEmpty()||images.size()!=times.size())failed();
                else prepareSound();
            });
        }catch(Exception|OutOfMemoryError|LinkageError e){
            h.runOnUiThread(()->{if(current())failed();});
        }
    }
    void hint(String text,String description){
        picture.setContentDescription(description);note.setText(text);
    }
    void failed(){
        picture.setClickable(false);
        hint("无法播放，请到手机相册查看。","无法播放实况");
    }
    void releaseAudio(){
        MediaPlayer old=audio;audio=null;Viewer.release(old);
    }
    boolean pauseAudio(){
        try{
            if(audio!=null&&audio.isPlaying()){audio.pause();return true;}
        }catch(RuntimeException unavailable){silent();}
        return false;
    }
    boolean addFrame(int[] pixels,int w,int height,int angle,int millis,int total){
        if(closed || h.closed)return false;
        Bitmap b=Bitmap.createBitmap(pixels,w,height,Bitmap.Config.RGB_565);
        if(angle!=0){
            Matrix m=new Matrix();m.postRotate(angle);
            Bitmap rotated=Bitmap.createBitmap(b,0,0,w,height,m,false);
            if(rotated!=b)b.recycle();
            b=rotated;
        }
        images.add(b);times.add(millis);end=total;
        if(images.size()==1){
            Bitmap first=b;
            h.runOnUiThread(()->{if(current())picture.setImageBitmap(first);});
        }
        return !closed;
    }
    void prepareSound(){
        if(sub){state="这段没有声音";ready=true;play();return;}
        try{
            audio=new MediaPlayer();
            audio.setDataSource(source(clip,false));
            audio.setOnPreparedListener(mp->{if(current()&&audio==mp){picture.removeCallbacks(soundTimeout);state="原音";ready=true;play();}});
            audio.setOnErrorListener((mp,a,b)->{if(current()&&audio==mp)silent();return true;});
            audio.prepareAsync();
            picture.postDelayed(soundTimeout,3500);
        }catch(RuntimeException e){silent();}
    }
    void silent(){
        picture.removeCallbacks(soundTimeout);
        releaseAudio();
        state="声音暂不可用";
        if(!current())return;
        if(!ready){ready=true;play();}
        else if(playing)hint(state+" · 轻触暂停","暂停实况");
    }
    void play(){
        // A pause on the final still can be inside the movie's remaining sound.
        boolean resume=paused;
        paused=false;
        if(!resume)position=0;
        start=SystemClock.elapsedRealtime()-position;
        if(audio!=null&&(!resume||resumeAudio)){
            try{
                if(!resume)audio.seekTo(0);
                audio.start();
            }catch(RuntimeException e){silent();}
        }
        playing=true;hint(state+" · 轻触暂停","暂停实况");run();
    }
    @Override public void run(){
        if(!playing||!current())return;
        long elapsed=SystemClock.elapsedRealtime()-start;
        position=(int)elapsed;
        // JNI supplies video stts duration only. Let the original movie finish,
        // holding the last frame within the existing 500 ms clock watchdog.
        boolean movieRunning=false;
        try{
            if(audio!=null && elapsed<end+500 && audio.isPlaying()){
                position=audio.getCurrentPosition();
                movieRunning=true;
            }
        }catch(RuntimeException unavailable){silent();}
        int i=0;
        while(i+1<times.size() && times.get(i+1)<=position)i++;
        if(last!=i){picture.setImageBitmap(images.get(i));last=i;}
        if(position>=end&&!movieRunning){
            playing=false;pauseAudio();
            hint(state+" · 轻触重播","重播实况");
        }else picture.postOnAnimation(this);
    }
}
