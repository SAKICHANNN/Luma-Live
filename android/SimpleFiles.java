package studio.luma.live;

import android.graphics.Bitmap;
import android.net.Uri;
import java.io.IOException;
import java.security.MessageDigest;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.concurrent.atomic.AtomicBoolean;

import static studio.luma.live.SimpleBatch.*;

/** Owns no storage permission. All disk writes go through the existing new-row publisher. */
final class SimpleFiles {
    interface Progress {void update(int index,int total,int percent);}
    static final class Stop {
        private final AtomicBoolean stop=new AtomicBoolean();
        void request(){stop.set(true);}
        boolean active(){return !stop.get();}
    }
    private static final int[] PHASE_START={2,20,31,76},PHASE_WIDTH={18,11,45,16};
    private final Storage store;
    private final Map<String,Storage.Receipt> receipts;
    private final List<Uri> uris;
    private final Map<Integer,Storage.Receipt> copies=new HashMap<>();
    final SimpleBatch batch;
    private final List<Item> expected;

    SimpleFiles(Storage files,Map<String,Storage.Receipt> session,List<Uri> inputs,int target){
        this(files,session,inputs,target,null);
    }
    private SimpleFiles(Storage files,Map<String,Storage.Receipt> session,List<Uri> inputs,int target,List<Item> pinned){
        store=files;receipts=session;uris=new ArrayList<>(inputs);
        expected=pinned;
        batch=new SimpleBatch(uris.size(),target);
    }
    boolean rechecking(){return expected!=null;}
    // Presentation only. Another photo may be pending for the first time on a recheck.
    boolean pendingAgain(){
        if(expected==null)return false;
        for(Item i:batch.items)if(i.state.check()&&expected.get(i.index).state.check())return true;
        return false;
    }
    SimpleFiles rescan(){return new SimpleFiles(store,receipts,uris,batch.target(),expected);}
    boolean canReview(){
        if(!batch.complete()||!batch.started()&&batch.stats().check==0)return false;
        for(Item i:batch.items)if(remaining(i))return true;
        return false;
    }
    private boolean remaining(Item i){
        if(!i.usable())return false;
        switch(i.state){
            case READY:case READ:case FAILED:case STORAGE:case BUSY:case ENCODER:
            case CHECK:case UNCERTAIN:case NOT_LESS:return true;
            default:return false;
        }
    }
    // Only rows whose original bytes were inspected and have not been saved.
    // Exclude unreadable, changed and skipped inputs; never rebuild from a URI alone.
    SimpleFiles review(){
        if(!canReview())throw new IllegalStateException();
        ArrayList<Uri> inputs=new ArrayList<>();
        ArrayList<Item> pinned=new ArrayList<>();
        for(Item i:batch.items)if(remaining(i)){
            inputs.add(original(i));
            pinned.add(i); // Item is static, and its length and digest are immutable.
        }
        return new SimpleFiles(store,receipts,inputs,batch.target(),pinned);
    }
    Uri original(Item i){return uris.get(i.index);}
    Storage.Receipt copy(Item i){return copies.get(i.index);}

    private boolean previous(Item i){
        String key=Home.key(i.digest,batch.plan());
        try {
            if(!store.reconcileSource(key,receipts)){i.state=State.CHECK;return true;}
            String prefix=Arrays.toString(i.digest)+":";
            // The two modes share a single foreground session. Leave any prior
            // valid copy alone, even if it came from a different setting.
            List<String> ids;
            synchronized(receipts){ids=new ArrayList<>(receipts.keySet());}
            for(String k:ids)if(k.startsWith(prefix)){
                Storage.Receipt r=receipts.get(k);
                if(store.valid(r)){
                    copies.put(i.index,r);
                    i.state=State.REMEMBERED;
                    return true;
                }
            }
        }catch(RuntimeException unreadable){i.state=State.CHECK;return true;}
        return false;
    }

    private void inspect(Uri input,Stop stop){
        byte[] raw;
        try{raw=store.read(input);}
        catch(Storage.TooLarge large){batch.rejected(State.LARGE);return;}
        catch(Exception unreadable){batch.rejected(State.READ);return;}
        if(!stop.active())return;
        byte[] digest;
        try{
            digest=Storage.sha(raw);
            if(expected!=null&&!expected.get(batch.items.size()).same(raw.length,digest)){
                batch.rejected(State.CHANGED);return;
            }
            Live x=new Live(raw);
            PhotoSize.of(x);
            Bitmap check=Imaging.preview(x,8);
            check.recycle();
        }catch(Exception unsupported){batch.rejected(State.OTHER);return;}
        if(!stop.active())return;
        Item i=batch.add(raw.length,digest);
        if(i.state!=State.SAME)previous(i);
    }
    void scan(Stop stop,Progress progress){
        if(!batch.items.isEmpty())throw new IllegalStateException();
        for(int k=0;k<uris.size()&&stop.active();k++){
            progress.update(k+1,uris.size(),0);
            try{inspect(uris.get(k),stop);}
            catch(OutOfMemoryError low){
                if(batch.items.size()==k)batch.rejected(State.BUSY);
                else batch.items.get(k).state=State.BUSY;
                break;
            }
        }
        batch.interrupted=!stop.active()||!batch.complete();
    }

    // This check is repeated before viewing, just as for export. A reused URI
    // must not silently replace the inspected photo or the confirmed result.
    Live open(Item i,boolean saved)throws Exception{
        Storage.Receipt receipt=saved?copy(i):null;
        if(saved&&receipt==null)throw new IOException();
        byte[] b=store.read(saved?receipt.uri:original(i));
        byte[] sha=Storage.sha(b);
        if(saved?!MessageDigest.isEqual(sha,receipt.digest):!i.same(b.length,sha))
            throw new IOException();
        return new Live(b);
    }
    private boolean one(Item i,int[] recipe,Stop stop,Codec.Observer observer){
        int part=0;
        try{
            if(previous(i))return !i.state.check();
            if(!stop.active())return false;
            byte[] raw=store.read(original(i));
            if(!i.same(raw.length,Storage.sha(raw))){i.state=State.CHANGED;return true;}
            if(!stop.active())return false;
            part=1;
            Live x=new Live(raw);
            System.loadLibrary("luma");
            Live result=new Codec(x,recipe,observer).output;
            if(!stop.active())return false;
            if(result.data.length>=i.original){i.state=State.NOT_LESS;return true;}
            if(!PhotoSize.of(x).same(PhotoSize.of(result)) || (x.sub>0)!=(result.sub>0) ||
               result.gain<=0 || result.main<=0)throw new IllegalArgumentException();
            Imaging.checkPair(x,result);
            if(!stop.active())return false;
            part=2;
            String key=Home.key(i.digest,recipe);
            if(store.awaitingSource(key)){i.state=State.CHECK;return false;}
            Storage.Receipt saved=store.publishReviewed(key,original(i),i.digest,result,
                    ()->!stop.active());
            // From here a verified public copy exists, including when a late stop arrived.
            i.saved(result.data.length);
            copies.put(i.index,saved);
            receipts.put(key,saved);
            store.recorded(key,saved);
            return true;
        }catch(Storage.Uncertain pending){i.state=State.UNCERTAIN;return false;}
        catch(Storage.Rejected rejected){i.state=State.STORAGE;return false;}
        catch(OutOfMemoryError low){
            if(i.state!=State.SAVED)i.state=part==2?State.UNCERTAIN:State.BUSY;
            return false;
        }catch(LinkageError unsupported){
            if(i.state!=State.SAVED)i.state=State.ENCODER;
            return false;
        }catch(Exception failure){
            if(i.state==State.SAVED)return false;
            if(!stop.active())return false;
            i.state=part==0?State.READ:part==1?State.FAILED:
                    failure instanceof Storage.Notice?State.CHANGED:State.STORAGE;
            return part!=2;
        }
    }
    void save(Stop stop,Progress progress){
        if(!stop.active())return;
        int[] recipe=batch.plan();
        int total=batch.count(State.READY),step=0;
        batch.begin();
        for(Item i:batch.items){
            if(!stop.active())break;
            if(i.state!=State.READY)continue;
            int n=++step;
            progress.update(n,total,0);
            int[] last={0};
            boolean ok=one(i,recipe,stop,(part,percent)->{
                if(!stop.active())return false;
                int ratio=part==4?(percent>0?93:1):Math.min(92,
                        PHASE_START[Math.max(0,Math.min(3,part))]+
                        percent*PHASE_WIDTH[Math.max(0,Math.min(3,part))]/100);
                if(ratio>last[0]+2){
                    progress.update(n,total,ratio);last[0]=ratio;
                }
                return stop.active();
            });
            if(!ok)break;
            progress.update(n,total,100);
        }
        batch.interrupted=!stop.active()||batch.count(State.READY)>0;
    }
}
