package studio.luma.live;

import android.content.*;
import android.graphics.Bitmap;
import android.net.Uri;
import android.os.Bundle;
import android.view.*;
import android.widget.*;

import java.util.*;
import java.util.concurrent.atomic.AtomicLong;
import java.util.concurrent.CountDownLatch;
import java.lang.ref.WeakReference;
import static studio.luma.live.SimpleBatch.*;

/**
 * A new launch always starts with one action and a fresh 3 MB recommendation.
 * The advanced surface retains its own recipes. Only read grants and verified
 * in-memory save receipts are shared, in this activity's serial worker.
 */
public final class Start extends Home {
    private static final int PICK=60;
    private SimplePage page;
    private SimpleFiles job;
    private SimpleFiles.Stop operation;
    private boolean saving,front,advanced,selecting;
    private int target=3*MB;
    private List<Uri> pending;
    private boolean invalidPick;
    private final AtomicLong generation=new AtomicLong();
    private int position;
    private final ArrayList<Item> previewItems=new ArrayList<>();
    private boolean output;
    private String message="";
    private boolean loadingMovie;
    private boolean restoring,retiring,unknownCopies;
    private long shieldUntil;
    long surface;
    private static final String VERIFY="上次可能已保存部分照片。请先到相册的 Luma 文件夹核对，只选择还没保存的照片。";

    // Activity recreation only. No Activity, input URI, selection, preview or photo bytes.
    // Storage holds the application's resolver. Receipt URIs only identify new outputs.
    private static final class Handoff {
        final Storage store;
        final Map<String,Storage.Receipt> receipts;
        final CountDownLatch finished=new CountDownLatch(1);
        final int target;
        final boolean unknown;
        Handoff(Start old){
            store=old.files;receipts=old.saved;target=old.target;unknown=old.unknownCopies;
        }
    }
    // Wait off the UI thread. A second recreation queues its own signal AFTER this
    // wait, so a chain of rotations cannot overtake an older write.
    private static final class WaitForPrevious implements Runnable {
        final CountDownLatch done;
        final WeakReference<Start> owner;
        WaitForPrevious(Handoff prior,Start current){
            done=prior.finished;owner=new WeakReference<>(current);
        }
        public void run(){
            boolean interrupted=false;
            for(;;){
                try{done.await();break;}
                catch(InterruptedException stop){interrupted=true;}
            }
            if(interrupted)Thread.currentThread().interrupt();
            Start current=owner.get();
            if(current!=null&&!current.closed)current.runOnUiThread(()->{
                Start h=owner.get();
                if(h!=null&&!h.closed&&!h.retiring){
                    h.restoring=false;h.resumeSession();h.display();h.acceptSelection();
                }
            });
        }
    }
    @Override public Object onRetainNonConfigurationInstance(){
        retiring=true;surface++;generation.incrementAndGet();
        if(operation!=null)operation.request();
        Handoff next=new Handoff(this);
        worker.execute(next.finished::countDown);
        return next;
    }
    private void resumeSession(){
        if(files.hasPending())message="还有副本待确认。请先检查相册，重新选择原片后会再次核对。";
        else if(!saved.isEmpty())message="请重新选择照片，本次已保存的副本会先核对。";
    }
    private String notice(){
        return unknownCopies?(message.isEmpty()?VERIFY:message+"\n"+VERIFY):message;
    }
    boolean accepts(long ticket){return ticket==surface&&active()&&!advanced;}
    // Do not let the second down/up of a rapid double tap land on the new
    // stop, preview, review or save control. Back and keyboard remain available.
    @Override public boolean dispatchTouchEvent(MotionEvent event){
        if(!advanced&&event.getDownTime()<shieldUntil)return true;
        return super.dispatchTouchEvent(event);
    }
    private void protectNextScreen(){shieldUntil=android.os.SystemClock.uptimeMillis()+450L;}

    @Override public void onCreate(Bundle bundle){
        super.onCreate(bundle);
        brand.setText("‹  专业模式");
        brand.setContentDescription("专业模式，点按返回简洁模式");
        brand.setTextSize(17);
        brand.setMinimumHeight(dp(48));
        brand.setGravity(Gravity.CENTER_VERTICAL);
        brand.setClickable(true);
        brand.setFocusable(true);
        brand.setOnClickListener(v->simple());
        expertSurface.setVisibility(View.GONE);
        page=new SimplePage(this,(FrameLayout)expertSurface.getParent());
        if(bundle!=null){
            selecting=bundle.getBoolean("simplePicking",false);
            int prior=bundle.getInt("simpleTarget",3*MB);
            if(prior==2*MB||prior==4*MB)target=prior;
            unknownCopies=bundle.getBoolean("simpleSaving",false)||bundle.getBoolean("simplePrior",false);
        }
        Object retained=getLastNonConfigurationInstance();
        if(retained instanceof Handoff){
            Handoff prior=(Handoff)retained;
            files=prior.store;saved=prior.receipts;target=prior.target;unknownCopies=prior.unknown;
            if(prior.finished.getCount()!=0){
                restoring=true;page.waiting();worker.execute(new WaitForPrevious(prior,this));return;
            }
            resumeSession();
        }
        display();
    }
    @Override protected void onSaveInstanceState(Bundle bundle){
        super.onSaveInstanceState(bundle);
        bundle.putBoolean("simplePicking",selecting);
        if(target!=3*MB)bundle.putInt("simpleTarget",target);
        if(unknownCopies||!saved.isEmpty())bundle.putBoolean("simplePrior",true);
        bundle.putBoolean("simpleSaving",saving||restoring||files.hasPending()||
                operation==null&&job!=null&&job.batch.stats().check>0);
    }
    private boolean active(){return front&&!restoring&&!retiring&&!closed&&!stopped&&!isFinishing()&&!isDestroyed();}
    private boolean idle(){return active()&&!busy&&!advanced&&operation==null&&!selecting&&dialog==null&&!loadingMovie;}
    private static boolean readable(Uri u){return u!=null&&"content".equalsIgnoreCase(u.getScheme());}
    void choosePhotos(){
        if(!idle())return;
        Intent i=new Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE)
            .setType("image/jpeg").putExtra(Intent.EXTRA_ALLOW_MULTIPLE,true)
            .putExtra(Intent.EXTRA_LOCAL_ONLY,true).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        selecting=true;
        try{startActivityForResult(i,PICK);}
        catch(RuntimeException unavailable){
            selecting=false;message="无法打开文件选择器，请稍后重试。";display();
        }
    }
    @Override protected void onActivityResult(int req,int result,Intent data){
        if(req!=PICK){super.onActivityResult(req,result,data);return;}
        if(!selecting)return;
        selecting=false;
        if(result!=RESULT_OK||data==null||closed||advanced||operation!=null)return;
        try{
            List<Uri> chosen=new ArrayList<>();
            ClipData clip=data.getClipData();
            if(clip!=null)for(int n=0;n<clip.getItemCount();n++)chosen.add(clip.getItemAt(n).getUri());
            else chosen.add(data.getData());
            if(chosen.isEmpty())throw new IllegalArgumentException();
            for(Uri u:chosen)if(!readable(u))throw new IllegalArgumentException();
            pending=chosen;
        }catch(RuntimeException malformed){invalidPick=true;}
        acceptSelection();
    }
    private void acceptSelection(){
        if(!idle())return;
        if(invalidPick){invalidPick=false;message="没有读到照片，请重新选择。";display();}
        if(pending==null)return;
        List<Uri> uris=pending;
        pending=null;
        job=new SimpleFiles(files,saved,uris,target);
        position=0;
        begin(false);
    }
    void saveCopies(){
        if(!idle()||job==null)return;
        SimpleBatch b=job.batch;
        if(!b.complete()||b.interrupted||b.started()||b.count(State.READY)==0||b.stats().check>0)return;
        protectNextScreen();
        begin(true);
    }
    SimpleFiles reviewCandidate(SimpleBatch shown){
        return job!=null&&job.batch==shown&&job.canReview()?job:null;
    }
    void reviewRemaining(SimpleFiles expected){
        if(!idle()||job==null||job!=expected||!job.canReview())return;
        try{
            SimpleFiles next=job.review();
            protectNextScreen();job=next;target=next.batch.target();position=0;
        }catch(OutOfMemoryError low){
            message="内存不足，请少选几张照片重试。";display();return;
        }
        begin(false);
    }
    private void begin(boolean write){
        generation.incrementAndGet();
        message="";
        SimpleFiles.Stop gate=new SimpleFiles.Stop();
        operation=gate;saving=write;
        SimpleFiles captured=job;
        int total=write?captured.batch.count(State.READY):captured.batch.requested;
        page.progress(write,total);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        // Slow provider I/O may outlive the screen. Only retain the ledger and stop gate.
        WeakReference<Start> owner=new WeakReference<>(this);
        worker.execute(()->{
            boolean failed=false;
            long[] tick={0};
            SimpleFiles.Progress updates=(i,n,p)->{
                long now=android.os.SystemClock.elapsedRealtime();
                if(p!=100&&now-tick[0]<130)return;
                tick[0]=now;
                Start host=owner.get();
                if(host!=null&&!host.closed)host.runOnUiThread(()->{
                    Start h=owner.get();
                    if(h!=null&&!h.closed&&!h.retiring&&h.operation==gate&&gate.active())
                        h.page.progressValue(i,n,p);
                });
            };
            try{
                if(write)captured.save(gate,updates);
                else captured.scan(gate,updates);
            }catch(RuntimeException|OutOfMemoryError|LinkageError e){
                captured.batch.interrupted=true;
                failed=true;
            }
            final boolean failure=failed;
            Start host=owner.get();
            if(host==null||host.closed)return;
            host.runOnUiThread(()->{
                Start h=owner.get();
                if(h==null||h.closed||h.retiring||h.operation!=gate)return;
                h.operation=null;h.saving=false;
                h.getWindow().clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
                if(failure)h.message=write?"保存中断，请先在相册中核对副本。":"没有检查完，请少选几张重试。";
                h.display();
            });
        });
    }
    void stopJob(){
        if(operation==null)return;
        operation.request();
        page.stopping();
    }
    void changeTarget(int n){
        if(!idle()||job==null||job.batch.started())return;
        job.batch.target(n);target=n;position=0;display();
    }
    private void display(){
        if(closed||restoring||retiring||operation!=null||advanced)return;
        loadingMovie=false;
        generation.incrementAndGet();
        previewItems.clear();
        if(job==null){page.empty(notice());return;}
        SimpleBatch b=job.batch;
        Totals t=b.stats();
        output=t.saved>0;
        for(Item i:b.items)if(output?i.state==State.SAVED&&job.copy(i)!=null:i.state==State.READY)previewItems.add(i);
        if(previewItems.isEmpty()&&t.check==0){
            for(Item i:b.items)if(i.state==State.REMEMBERED)previewItems.add(i);
            output=!previewItems.isEmpty();
        }
        if(b.interrupted&&!b.started())previewItems.clear();
        if(position>=previewItems.size())position=0;
        String note=b.started()?message:notice();
        if(job.rechecking()&&!b.started()&&!b.interrupted&&t.check==0&&t.ready>0)
            note="还有 "+t.ready+" 张可以保存，请核对后再保存。"+(note.isEmpty()?"":"\n"+note);
        if(t.check>0&&t.ready>0&&message.isEmpty()&&!b.started()&&!b.interrupted&&job.canReview()&&job.pendingAgain())
            note="只想先处理其他照片，点“重新选择”，别选待确认的照片。"+(note.isEmpty()?"":"\n"+note);
        page.summary(b,t,note,previewItems.size(),output);
        if(!previewItems.isEmpty())preview(false);
    }
    void nextPhoto(int direction){
        if(!idle()||previewItems.size()<2)return;
        position=(position+direction+previewItems.size())%previewItems.size();
        preview(false);
    }
    SimpleFiles inspected(){return idle()?job:null;}
    Item selected(){return idle()&&!previewItems.isEmpty()?previewItems.get(position):null;}
    void play(){if(idle()&&!previewItems.isEmpty())preview(true);}
    private void preview(boolean movie){
        final long token=generation.incrementAndGet();
        SimpleFiles source=job;
        Item item=previewItems.get(position);
        boolean savedView=output;
        if(movie)loadingMovie=true;
        page.showPosition(position,previewItems.size(),output,movie);
        WeakReference<Start> owner=new WeakReference<>(this);
        AtomicLong current=generation;
        worker.execute(()->{
            if(token!=current.get()||owner.get()==null)return;
            Bitmap bitmap=null;Live clip=null;
            try{
                Live x=source.open(item,savedView);
                if(movie)clip=x;
                else bitmap=Imaging.preview(x,4);
            }catch(Exception|OutOfMemoryError|LinkageError e){/* keep the ledger and the other photos available */}
            final Bitmap image=bitmap;
            final Live playback=clip;
            Start host=owner.get();
            if(host==null||host.closed||token!=current.get()){
                if(image!=null)image.recycle();
                return;
            }
            host.runOnUiThread(()->{
                Start h=owner.get();
                if(h==null||h.closed||token!=current.get()||source!=h.job||h.advanced){
                    if(image!=null)image.recycle();
                    return;
                }
                h.loadingMovie=false;
                if(!movie){h.page.image(image);return;}
                h.page.playable();
                if(!h.active())return;
                if(playback==null){h.page.cannotOpen();return;}
                try{Viewer.play(h,playback,false,savedView?"副本":"原片");}
                catch(RuntimeException|OutOfMemoryError|LinkageError err){h.page.cannotOpen();}
            });
        });
    }
    void more(){if(idle())page.more();}
    void enterProfessional(boolean replace){
        if(!idle())return;
        ArrayList<Uri> transfer=new ArrayList<>();
        if(job!=null&&!job.batch.started()&&job.batch.complete()&&!job.batch.interrupted&&job.batch.stats().check==0){
            for(Item i:job.batch.items)if(i.state==State.READY||i.state==State.SMALL)
                transfer.add(job.original(i));
        }
        boolean changed=!transfer.isEmpty()&&!transfer.equals(items);
        if(changed&&!items.isEmpty()&&!replace){
            page.confirmProfessional();
            return;
        }
        generation.incrementAndGet();
        advanced=true;surface++;
        page.hide();
        expertSurface.setVisibility(View.VISIBLE);
        expertSurface.requestApplyInsets();
        if(changed){
            trialMemory.clear();
            rehearsal=null;trials=null;individual.clear();
            items.clear();items.addAll(transfer);
            load(0);
        }
    }
    private void simple(){
        if(!advanced||!active())return;
        if(busy){if(cancellable)cancel();return;}
        advanced=false;
        trialMemory.clear();
        expertSurface.setVisibility(View.GONE);
        page.show();
        if(job!=null&&!job.batch.started()&&!job.batch.interrupted&&job.batch.complete()){
            job=job.rescan();position=0;begin(false);
        }else display();
    }
    @Override public void onBackPressed(){
        if(advanced){simple();return;}
        if(operation!=null){stopJob();return;}
        if(loadingMovie){generation.incrementAndGet();loadingMovie=false;page.playable();return;}
        if(job!=null){
            if(!idle())return;
            if(job.batch.count(State.READY)>0||job.batch.started()&&job.canReview()&&job.batch.stats().check==0)
                page.confirmDiscard(job);
            else discard(job);
            return;
        }
        super.onBackPressed();
    }
    void discard(SimpleFiles expected){
        if(!idle()||expected==null||job!=expected)return;
        job=null;message="";position=0;target=3*MB;
        display();
    }
    @Override protected void onResume(){
        super.onResume();
        front=true;
        acceptSelection();
    }
    @Override protected void onPause(){
        front=false;
        if(operation!=null)stopJob();
        if(loadingMovie){generation.incrementAndGet();loadingMovie=false;page.playable();}
        super.onPause();
    }
    @Override protected void onStop(){
        if(page!=null)page.closeSheet();
        super.onStop();
    }
    @Override protected void onDestroy(){
        retiring=true;surface++;
        if(operation!=null)operation.request();
        generation.incrementAndGet();
        if(page!=null)page.closeSheet();
        pending=null;job=null;previewItems.clear();
        super.onDestroy();
    }
}
