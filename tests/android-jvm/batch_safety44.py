"""JDK 17+, Python 3.9+. Deterministic Android batch storage fault injection.

Run through tests/android-jvm/run.py. No SDK, APK, emulator, device, media files,
or network. Exercise real Java methods against in-memory providers, a synthetic
codec and a synchronous UI. This is not Android system integration coverage.
"""
from pathlib import Path
import hashlib
import re


ROOT = Path(__file__).resolve().parents[1]
ANDROID = ROOT / "android"


def method(source, name):
    """Take the actual method including lambdas. Ignore braces in Java strings."""
    match = re.search(r"(?m)^    (?:static |private |public |protected |final )*"
                      r"[\w<>\[\].]+ " + name + r"\([^)]*\)[^{;]*\{", source)
    if match is None:
        raise ValueError(f"Cannot locate Home.{name}")
    depth = 0
    tokens = r'''//[^\n]*|/\*.*?\*/|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|[{}]'''
    for token in re.compile(tokens, re.DOTALL).finditer(source, match.end()-1):
        depth += int(token[0] == "{") - int(token[0] == "}")
        if depth == 0:
            return source[match.start():token.end()]
    raise ValueError(f"Unterminated Home.{name}")


def assemble():
    source = {}
    for name in ("Home", "Storage", "BatchStats", "SavedCopies", "BatchTrial"):
        raw = (ANDROID / (name+".java")).read_bytes()
        print(name, hashlib.sha256(raw).hexdigest()[:16], flush=True)
        source[name] = raw.decode("utf-8-sig")
    methods = "\n".join(method(source["Home"], name) for name in
                        ("key", "reason", "samePreview", "cancel", "waitIfPaused", "batch", "runBatch"))
    # Observe the real counters without depending on the wording of a dialog.
    methods, hooks = re.subn(r"(BatchStats\s+stats\s*=\s*new BatchStats\([^;]+;)",
                             r"\1 observed=stats;", methods)
    if hooks != 1:
        raise ValueError("Expected exactly one BatchStats allocation in Home.batch")
    classes = [re.sub(r"(?m)^(?:package|import) [^\n]+$", "", source[name])
               for name in ("Storage", "BatchStats", "SavedCopies", "BatchTrial")]
    return "\n".join([HEADER, TESTS, HOME, methods, "}", MOCKS, *classes])


HEADER = r"""
import java.io.*;
import java.security.MessageDigest;
import java.nio.charset.StandardCharsets;
import java.util.*;
import java.util.concurrent.*;
import java.util.function.*;
"""


TESTS = r"""
class BatchSafety44 {
    interface Case {void run() throws Exception;}
    static int runs,failures;
    static void test(String label,Case body){
        runs++;
        try {body.run();System.out.println("PASS "+label);}
        catch(Throwable e){failures++;System.err.println("FAIL "+label);e.printStackTrace();}
        finally {Build.VERSION.SDK_INT=36;}
    }
    static void check(boolean yes,String msg){if(!yes)throw new AssertionError(msg);}
    static Home seeded()throws Exception{
        Home h=new Home();
        byte[] old=Arrays.copyOf(h.cr.initial,3);
        h.cr.data.put(h.cr.previous,old);
        try(SavedCopies journal=new SavedCopies(h)){
            String key=Home.key(Storage.sha(h.cr.initial),h.common);
            check(journal.remember(key,new Storage.Receipt(h.cr.previous,"old",Storage.sha(old))),
                  "failed to seed existing receipt");
        }
        h.db.writes=0;
        return h;
    }
    static void counts(Home h,int done,int skipped,int failed,int rest,int published){
        BatchStats s=h.observed;
        ContentResolver r=h.cr;
        check(s.finished==done&&s.skipped==skipped&&s.failed==failed&&s.rest()==rest,
              "unexpected counters "+s.title(h.cancelled)+" "+s.details()+" "+r.events);
        check(r.committed.size()==published&&r.pending.isEmpty(),"unexpected rows "+r.events);
        check(Arrays.equals(r.data.get(r.first),r.initial)&&Arrays.equals(r.data.get(r.second),r.initial),
              "source modified");
        for(Uri uri:r.committed)
            check(Arrays.equals(r.data.get(uri),Arrays.copyOf(r.initial,3)),"committed bytes altered");
    }
    static void recovered(Home h){
        h.batch(true,false);
        counts(h,0,2,0,0,0);
        check(h.observed.recovered==1&&h.encoded==0&&h.cr.inserts==0&&h.observed.missed==0,
              "existing copy should be reused");
    }
    static void uncertain(Home h){
        ContentValues before=h.db.rows.values().iterator().next();
        h.batch(true,false);
        counts(h,0,0,2,0,0);
        check(h.db.writes==0&&h.db.rows.size()==1&&h.db.rows.values().iterator().next()==before,
              "previous history entry replaced");
        check(h.encoded==0&&h.cr.inserts==0,"unverified prior copy re-exported");
    }
    static void stop(String phase,boolean close){
        Home h=new Home();
        h.cr.hook=step->{if(phase.equals(step)){if(close)h.closed=true;else h.cancel();}};
        h.batch(true,false);
        check(h.cr.events.contains(phase),"stop point missed");
        boolean published=phase.equals("published"),beforeInsert=phase.equals("source-hash");
        counts(h,published?1:0,0,0,published?1:2,published?1:0);
        check(h.cr.sourceReads==1&&h.cr.inserts==(beforeInsert?0:1),"processed after stop");
        check(h.cr.writes==(beforeInsert||phase.equals("inserted")?0:1),"opened stream after stop");
        check(h.cr.deletes==(beforeInsert||published?0:1),"wrong rollback");
        check(h.db.rows.size()==(published?1:0)&&h.saved.size()==(published?1:0),
              "history must agree with publication");
    }
    static void pause(String phase,boolean resume)throws Exception{
        Home h=new Home();
        // Two inputs, identical bytes but distinct recipes, so the second must encode.
        h.individual.put(h.cr.second,new int[]{1});
        h.cr.hook=step->{if(phase.equals(step)&&h.cr.sourceReads==1)h.paused=true;};
        ExecutorService worker=Executors.newSingleThreadExecutor();
        try {
            Future<?> run=worker.submit(()->h.batch(true,false));
            check(h.waiting.await(3,TimeUnit.SECONDS),"did not pause between items");
            check(h.cr.sourceReads==1&&h.cr.committed.size()==1&&h.db.rows.size()==1,
                  "pause did not finish exactly the active item");
            if(resume)synchronized(h.pauseGate){h.paused=false;h.pauseGate.notifyAll();}
            else h.cancel();
            run.get(3,TimeUnit.SECONDS);
            counts(h,resume?2:1,0,0,resume?0:1,resume?2:1);
            check(h.db.rows.size()==(resume?2:1),"pause changed receipt count");
        } finally {worker.shutdownNow();}
    }
    static void lostReply(boolean thrown,String uncertainty){
        Home h=new Home();
        ContentResolver r=h.cr;
        r.throwAfterCommit=thrown;
        r.returnZeroAfterCommit=!thrown;
        r.nullQuery=uncertainty.equals("null cursor");
        r.queryFails=uncertainty.equals("denied query");
        r.emptyQuery=uncertainty.equals("empty result");
        r.nullPending=uncertainty.equals("null pending flag");
        r.nullTrashed=uncertainty.equals("null trashed flag");
        r.committedTrashed=uncertainty.equals("already trashed");
        r.badCommitDigest=uncertainty.equals("different bytes");
        r.denyCommittedDelete=uncertainty.equals("denied cleanup");
        if(r.denyCommittedDelete)r.nullQuery=true;
        h.batch(true,false);
        boolean known=uncertainty.isEmpty();
        counts(h,known?1:0,known?1:0,known?0:1,known?0:1,1);
        check(r.inserts==1&&r.deletes==0&&r.stateQueries>=1,"commit not reconciled");
        check(h.db.rows.size()==(known?1:0)&&h.saved.size()==(known?1:0),
              "unverified publication entered history");
        if(!known)check(r.sourceReads==1,"started another item after uncertain publication");
    }
    static void visibilityTests(int sdk){
        String label="API "+sdk+" ";
        test(label+"published receipt requires matching visibility columns",()->{
            Build.VERSION.SDK_INT=sdk;
            Home h=seeded();recovered(h);
            check(h.cr.priorStateQueries>0,"validity used digest alone");
        });
        test(label+"transient state query failure retries",()->{
            Build.VERSION.SDK_INT=sdk;
            Home h=seeded();h.cr.priorQueryFailures=1;recovered(h);
            check(h.cr.priorStateQueries>=2,"state was never retried");
        });
        test(label+"unreadable state cannot be reused",()->{
            Build.VERSION.SDK_INT=sdk;
            Home h=seeded();h.cr.queryFails=true;uncertain(h);
            check(h.cr.priorStateQueries>=4,"state retry missing");
        });
        test(label+"null pending state cannot be reused",()->{
            Build.VERSION.SDK_INT=sdk;
            Home h=seeded();h.cr.nullPending=true;uncertain(h);
        });
        test(label+"lost reply confirmed against correct columns",()->{
            Build.VERSION.SDK_INT=sdk;lostReply(true,"");
        });
        for(boolean changed:List.of(false,true)){
            String input=changed?"changed":"matching";
            test(label+input+" pending copy neither reused nor replaced",()->{
                Build.VERSION.SDK_INT=sdk;
                Home h=seeded();h.cr.previousPending=true;
                if(changed)h.cr.data.put(h.cr.previous,new byte[]{42});
                uncertain(h);
            });
            if(sdk>=30)test(label+input+" trashed copy neither reused nor replaced",()->{
                Build.VERSION.SDK_INT=sdk;
                Home h=seeded();h.cr.previousTrashed=true;
                if(changed)h.cr.data.put(h.cr.previous,new byte[]{42});
                uncertain(h);
                check(h.observed.details().contains("回收"),"missing trash explanation");
            });
        }
        if(sdk>=30){
            test(label+"trashed item remains protected after two missing-file exceptions",()->{
                Build.VERSION.SDK_INT=sdk;
                Home h=seeded();h.cr.previousTrashed=true;h.cr.notFound=true;uncertain(h);
                check(h.cr.priorOpens==4&&h.cr.presenceQueries==0&&h.observed.details().contains("回收"),
                      "unreadable trash misclassified as missing");
            });
            test(label+"null trash flag blocks reuse",()->{
                Build.VERSION.SDK_INT=sdk;
                Home h=seeded();h.cr.nullTrashed=true;uncertain(h);
            });
            test(label+"null trash flag blocks post-commit recovery",()->{
                Build.VERSION.SDK_INT=sdk;lostReply(true,"null trashed flag");
            });
            test(label+"trashed row blocks post-commit recovery",()->{
                Build.VERSION.SDK_INT=sdk;lostReply(false,"already trashed");
            });
        }
    }
    public static void main(String[] args){
        test("trial never touches media or history",()->{
            Home h=seeded();h.batch(false,true);counts(h,1,1,0,0,0);
            check(h.db.reads+h.db.writes+h.cr.inserts+h.cr.priorOpens==0,"side effects during trial");
        });
        test("same bytes and settings saved once",()->{
            Home h=new Home();h.batch(true,false);counts(h,1,1,0,0,1);
            check(h.db.rows.size()==1&&h.encoded==1,"duplicate output");
        });
        test("opt-out does not access saved history",()->{
            Home h=new Home();h.batch(false,false);counts(h,1,1,0,0,1);
            check(h.db.reads+h.db.writes==0,"accessed disabled history");
        });
        test("valid history verified on reuse",()->recovered(seeded()));
        test("same recipe alone does not mark a different preview as saved",()->{
            Home h=seeded();recovered(h);
            Storage.Receipt receipt=h.saved.values().iterator().next();
            check(!h.samePreview(receipt),"no preview");
            h.previewHash=Storage.sha(new byte[]{6,5,4});
            check(!h.samePreview(receipt),"different preview marked saved");
            h.previewHash=Storage.sha(h.cr.data.get(h.cr.previous));
            check(h.samePreview(receipt),"matching preview not recognized");
        });
        test("transient copy read failure retries",()->{
            Home h=seeded();h.cr.readErrors=1;recovered(h);
            check(h.cr.priorOpens>=2,"no retry");
        });
        test("persistent read failure preserves prior row",()->{
            Home h=seeded();h.cr.readErrors=20;uncertain(h);
        });
        test("permission error preserves prior row",()->{
            Home h=seeded();h.cr.denied=true;uncertain(h);
        });
        for(String state:List.of("visible","null cursor","query failure")){
            test("ambiguous missing row - "+state,()->{
                Home h=seeded();h.cr.notFound=true;
                h.cr.nullQuery=state.equals("null cursor");h.cr.queryFails=state.equals("query failure");
                uncertain(h);
                check(h.cr.presenceQueries==2&&h.cr.priorOpens==4,"expected two opens and one query per input");
            });
        }
        test("confirmed absent copy may be recreated",()->{
            Home h=seeded();h.cr.data.remove(h.cr.previous);h.batch(true,false);counts(h,1,1,0,0,1);
            check(h.cr.presenceQueries==1&&h.cr.priorOpens==2,"absence evidence incomplete");
        });
        test("stable changed copy left intact",()->{
            Home h=seeded();h.cr.data.put(h.cr.previous,new byte[]{42});
            h.batch(true,false);counts(h,1,1,0,0,1);
            check(h.cr.priorOpens==2&&Arrays.equals(h.cr.data.get(h.cr.previous),new byte[]{42}),
                  "existing changed file lost or insufficiently checked");
        });
        test("changing copy is not proof of mismatch",()->{
            Home h=seeded();h.cr.data.put(h.cr.previous,new byte[]{42});
            h.cr.hook=step->{if(step.equals("prior-hash"))
                h.cr.data.put(h.cr.previous,new byte[]{(byte)(42+h.cr.priorOpens)});};
            uncertain(h);
        });
        test("transient history error retries",()->{
            Home h=seeded();h.db.readFailures=1;recovered(h);
        });
        test("persistent history error blocks export",()->{
            Home h=seeded();h.db.readFailures=20;uncertain(h);
            check(h.observed.missed==2,"history errors omitted from summary");
        });
        test("malformed history digest blocks export",()->{
            Home h=seeded();h.db.rows.values().iterator().next().put("digest",new byte[0]);uncertain(h);
        });
        test("invalid history media id blocks export",()->{
            Home h=seeded();h.db.rows.values().iterator().next().put("media_id",0L);uncertain(h);
        });
        test("history write failure retains output",()->{
            Home h=new Home();h.db.rejectWrite=true;h.batch(true,false);counts(h,1,1,0,0,1);
            check(h.observed.missed>0&&h.db.rows.isEmpty(),"unreported missing receipt");
        });
        test("history OOM after publish counts success and stops",()->{
            Home h=new Home();h.db.oomOnWrite=true;h.batch(true,false);counts(h,1,0,0,1,1);
            check(h.observed.missed>0&&h.db.rows.isEmpty(),"lost progress warning");
        });
        test("changed original blocks insertion",()->{
            Home h=new Home();h.cr.swapped=true;h.batch(true,false);counts(h,0,0,2,0,0);
            check(h.cr.inserts==0&&h.db.rows.isEmpty(),"changed source produced an output");
        });
        test("stop after first chunk rolls back incomplete output",()->{
            Home h=new Home();
            byte[] original=new byte[200000];original[199999]=32;
            h.cr.data.put(h.cr.first,original.clone());
            h.cr.hook=step->{if(step.equals("chunk"))h.cancel();};
            try {
                h.files.publish(h.cr.first,Storage.sha(original),new Live(new byte[131073]),()->h.cancelled);
                throw new AssertionError("ignored cancellation during write");
            } catch(InterruptedIOException expected){/* cooperative cancellation */}
            check(h.cr.byteCount==65536&&h.cr.pending.isEmpty()&&h.cr.deletes==1&&h.cr.committed.isEmpty(),
                  "continued writing after cancel");
            check(Arrays.equals(h.cr.data.get(h.cr.first),original),"source altered during rollback");
        });
        test("cancel second item preserves first output and its history",()->{
            Home h=new Home();h.individual.put(h.cr.second,new int[]{1});
            h.cr.hook=step->{if(step.equals("pending-hash")&&h.cr.sourceReads==2)h.cancel();};
            h.batch(true,false);counts(h,1,0,0,1,1);
            check(h.cr.deletes==1&&h.db.rows.size()==1&&h.saved.size()==1,"prior progress lost");
        });
        for(boolean truncate:List.of(true,false)){
            test(truncate?"truncated write rolls back":"write-open failure rolls back",()->{
                Home h=new Home();h.cr.truncate=truncate;h.cr.failWrite=!truncate;
                h.batch(true,false);counts(h,0,0,2,0,0);
                check(h.cr.deletes==2&&h.db.rows.isEmpty(),"temporary row not removed");
            });
        }
        for(String phase:List.of("source-hash","inserted","written","pending-hash","published")){
            test("cancel at "+phase,()->stop(phase,false));
            test("activity closed at "+phase,()->stop(phase,true));
        }
        for(String phase:List.of("source-hash","inserted","pending-hash")){
            test("pause then resume at "+phase,()->pause(phase,true));
            test("pause then cancel at "+phase,()->pause(phase,false));
        }
        test("lost publish reply never deletes committed media",()->{
            Home h=new Home();h.cr.throwAfterCommit=true;
            try {
                h.files.publish(h.cr.first,Storage.sha(h.cr.initial),new Live(Arrays.copyOf(h.cr.initial,3)));
            } catch(IllegalStateException expected){/* provider lost the reply */}
            check(h.cr.committed.size()==1&&h.cr.deletes==0&&h.cr.pending.isEmpty(),
                  "deleted an already published file");
        });
        for(boolean thrown:List.of(true,false)){
            String type=thrown?"exception":"zero count";
            test("published with "+type+" recovered by pending flag and digest",()->lostReply(thrown,""));
            for(String state:List.of("null cursor","empty result","denied query","null pending flag",
                                     "different bytes","denied cleanup"))
                test("uncertain "+type+" stops batch - "+state,()->lostReply(thrown,state));
        }
        test("refused publication cleans up only the pending row",()->{
            Home h=new Home();h.cr.rejectBeforeCommit=true;h.batch(true,false);
            check(h.cr.inserts>0&&h.cr.deletes==h.cr.inserts&&h.cr.pending.isEmpty()&&h.cr.committed.isEmpty(),
                  "rollback did not match fresh uncommitted rows");
            check(h.observed.finished==0&&h.db.rows.isEmpty(),"failed update recorded as saved");
        });
        for(int sdk:List.of(29,30,36))visibilityTests(sdk);
        System.out.println("batch_safety44: "+(runs-failures)+"/"+runs+" passed");
        if(failures!=0)throw new AssertionError(failures+" cases failed");
    }
}
"""


HOME = r"""
class Home extends Context {
    final Storage files=new Storage(this);
    final List<Uri> items=List.of(cr.first,cr.second);
    final Map<Uri,int[]> individual=new HashMap<>();
    final Map<String,Storage.Receipt> saved=Collections.synchronizedMap(new HashMap<>());
    final int[] common={0};
    volatile boolean cancelled,closed,paused;
    boolean busy=true,inBatch;
    boolean stopped;
    int index=0;
    final Object pauseGate=new Object();
    final CountDownLatch waiting=new CountDownLatch(1);
    final Label status=new Label(),stop=new Label(),pause=new Label();
    Trials trials; BatchTrial rehearsal;
    byte[] previewHash;
    BatchStats observed;
    int encoded;
    void enable(Label l,boolean value){}
    void load(int n){}
    void runOnUiThread(Runnable r){r.run();}
    Window getWindow(){return new Window(waiting);}
    static String serialize(int[] v){return Arrays.toString(v);}
    Codec encode(Live x,int[] recipe,String prefix){
        encoded++;
        return new Codec(Arrays.copyOf(x.data,3));
    }
    interface Work {Runnable run() throws Exception;}
    void task(String msg,boolean cancellable,Work work){
        try {
            Runnable complete=work.run();
            if(!closed)complete.run();
        } catch(Exception e){throw new AssertionError("Uncaught batch exception",e);}
    }
"""


MOCKS = r"""
record Uri(int id) {}
class MediaStore {
    static class Images {static class Media {static final Uri EXTERNAL_CONTENT_URI=new Uri(0);}}
    static class MediaColumns {
        static final String DISPLAY_NAME="name",MIME_TYPE="type",RELATIVE_PATH="path",
            IS_PENDING="is_pending",IS_TRASHED="is_trashed",_ID="_id";
    }
}
class ContentValues extends HashMap<String,Object>{}
class ContentUris {
    static long parseId(Uri uri){return uri.id();}
    static Uri withAppendedId(Uri base,long n){return new Uri(Math.toIntExact(n));}
}
class AssetFileDescriptor implements AutoCloseable {
    final byte[] bytes;
    AssetFileDescriptor(byte[] b){bytes=b;}
    long getLength(){return bytes.length;}
    InputStream createInputStream(){return new ByteArrayInputStream(bytes);}
    public void close(){}
}
class Cursor implements AutoCloseable {
    final ContentValues row;
    Cursor(ContentValues val){row=val;}
    boolean moveToFirst(){return row!=null;}
    String flag(int n){return n==0?"is_pending":"is_trashed";}
    boolean isNull(int n){return row.get(flag(n))==null;}
    int getInt(int n){return ((Number)row.getOrDefault(flag(n),0)).intValue();}
    long getLong(int n){return ((Number)row.get("media_id")).longValue();}
    byte[] getBlob(int n){return (byte[])row.get("digest");}
    public void close(){}
}
class Context {
    final ContentResolver cr=new ContentResolver();
    final SQLiteDatabase db=new SQLiteDatabase();
    Context getApplicationContext(){return this;}
    ContentResolver getContentResolver(){return cr;}
}
class Base64 {
    static final int NO_WRAP=2;
    static String encodeToString(byte[] b,int flags){return java.util.Base64.getEncoder().encodeToString(b);}
}
class SQLiteException extends RuntimeException {SQLiteException(String s){super(s);}}
class SQLiteOpenHelper implements AutoCloseable {
    final SQLiteDatabase db;
    SQLiteOpenHelper(Context c,String file,Object factory,int version){db=c.db;}
    public void onCreate(SQLiteDatabase db){}
    public void onUpgrade(SQLiteDatabase db,int before,int after){}
    SQLiteDatabase getReadableDatabase(){return db;}
    SQLiteDatabase getWritableDatabase(){return db;}
    public void close(){}
}
class SQLiteDatabase {
    static final int CONFLICT_REPLACE=5;
    final Map<String,ContentValues> rows=new HashMap<>();
    int reads,writes,readFailures;
    boolean rejectWrite,oomOnWrite;
    void execSQL(String sql){}
    Cursor query(String table,String[] fields,String where,String[] keys,Object a,Object b,Object c){
        reads++;
        if(readFailures>0){readFailures--;throw new SQLiteException("simulated history read");}
        return new Cursor(rows.get(keys[0]));
    }
    long insertWithOnConflict(String table,String hint,ContentValues val,int policy){
        writes++;
        if(oomOnWrite)throw new OutOfMemoryError("injected, no memory pressure");
        if(rejectWrite)return -1;
        rows.put((String)val.get("identity"),val);
        return 1;
    }
}
class ContentResolver {
    final Uri first=new Uri(1),second=new Uri(2),previous=new Uri(5);
    final byte[] initial={7,6,5,4,3,2};
    final Map<Uri,byte[]> data=new HashMap<>();
    final Set<Uri> pending=new HashSet<>(),committed=new HashSet<>();
    int inserts,writes,deletes,sourceReads,readErrors,priorOpens,byteCount;
    int stateQueries,priorStateQueries,presenceQueries,priorQueryFailures;
    boolean swapped,truncate,failWrite,notFound,nullQuery,queryFails,denied,throwAfterCommit;
    boolean emptyQuery,nullPending,badCommitDigest,returnZeroAfterCommit,rejectBeforeCommit,denyCommittedDelete;
    boolean previousPending,previousTrashed,nullTrashed,committedTrashed;
    final List<String> events=new ArrayList<>();
    Consumer<String> hook=step->{};
    ContentResolver(){data.put(first,initial.clone());data.put(second,initial.clone());}
    void hit(String step){events.add(step);hook.accept(step);}
    void ensure(boolean b,String reason){if(!b)throw new AssertionError(reason+" "+events);}
    AssetFileDescriptor openAssetFileDescriptor(Uri uri,String mode){
        ensure((uri.equals(first)||uri.equals(second))&&mode.equals("r"),"unexpected source mode");
        sourceReads++;
        return new AssetFileDescriptor(data.get(uri));
    }
    InputStream openInputStream(Uri uri)throws IOException{
        boolean source=uri.equals(first)||uri.equals(second);
        if(uri.equals(previous)){
            priorOpens++;
            if(denied)throw new SecurityException("simulated revoked grant");
            if(notFound)throw new FileNotFoundException("ambiguous missing row");
            if(readErrors>0){readErrors--;throw new IOException("simulated read failure");}
        }
        if(!data.containsKey(uri))throw new FileNotFoundException();
        byte[] value=source&&swapped||committed.contains(uri)&&badCommitDigest?new byte[]{0}:data.get(uri);
        String step=source?"source-hash":pending.contains(uri)?"pending-hash":"prior-hash";
        return new ByteArrayInputStream(value){
            @Override public int read(byte[] b,int at,int n){
                int count=super.read(b,at,n);
                if(count>0)hit(step);
                return count;
            }
        };
    }
    Cursor query(Uri uri,String[] fields,String where,String[] args,String order){
        boolean presence=Arrays.equals(fields,new String[]{"_id"});
        if(presence)presenceQueries++;
        else{
            String[] expected=Build.VERSION.SDK_INT>=30?new String[]{"is_pending","is_trashed"}:
                                                       new String[]{"is_pending"};
            ensure(Arrays.equals(fields,expected),"wrong state projection for API "+Build.VERSION.SDK_INT);
            stateQueries++;
            if(uri.equals(previous)){
                priorStateQueries++;
                if(priorQueryFailures>0){priorQueryFailures--;throw new IllegalStateException("transient");}
            }
        }
        if(queryFails)throw new SecurityException("simulated query denial");
        if(nullQuery)return null;
        if(emptyQuery||!data.containsKey(uri))return new Cursor(null);
        ContentValues row=new ContentValues();row.put("media_id",uri.id());
        if(!presence&&!nullPending)
            row.put("is_pending",pending.contains(uri)||uri.equals(previous)&&previousPending?1:0);
        if(!presence&&!nullTrashed&&fields.length>1)
            row.put("is_trashed",uri.equals(previous)&&previousTrashed||committed.contains(uri)&&committedTrashed?1:0);
        return new Cursor(row);
    }
    Uri insert(Uri base,ContentValues v){
        ensure(base.equals(MediaStore.Images.Media.EXTERNAL_CONTENT_URI),"unexpected collection");
        ensure(Integer.valueOf(1).equals(v.get("is_pending")),"new row must be hidden");
        Uri uri=new Uri(100+(++inserts));
        pending.add(uri);data.put(uri,new byte[0]);hit("inserted");
        return uri;
    }
    OutputStream openOutputStream(Uri uri,String mode)throws IOException{
        ensure(pending.contains(uri)&&mode.equals("w"),"write outside a new temporary row");
        writes++;
        if(failWrite)throw new IOException("injected output failure");
        return new ByteArrayOutputStream(){
            @Override public void write(byte[] b,int at,int len){
                super.write(b,at,len);byteCount+=len;hit("chunk");
            }
            public void close(){data.put(uri,truncate?new byte[]{0}:toByteArray());hit("written");}
        };
    }
    int update(Uri uri,ContentValues values,String where,String[] args){
        ensure(pending.contains(uri)&&Integer.valueOf(0).equals(values.get("is_pending")),"invalid publish");
        ensure(events.contains("pending-hash"),"published without readback");
        if(rejectBeforeCommit)return 0;
        pending.remove(uri);committed.add(uri);hit("published");
        if(throwAfterCommit)throw new IllegalStateException("commit acknowledged late");
        return returnZeroAfterCommit?0:1;
    }
    int delete(Uri uri,String where,String[] args){
        ensure(pending.contains(uri)||committed.contains(uri),"delete outside app-created row");
        ensure(where!=null&&where.replace(" ","").equalsIgnoreCase("is_pending=1"),
               "unguarded delete of possibly published row");
        if(denyCommittedDelete&&committed.contains(uri))throw new SecurityException("row no longer eligible");
        if(!pending.remove(uri))return 0;
        deletes++;data.remove(uri);hit("discarded");
        return 1;
    }
}
class Live {final byte[] data;Live(byte[] b){data=b;}}
class Codec {
    static final int MODE=0;
    static int target(int[] r,int bytes){return 10;}
    Live output;
    Codec(byte[] data){output=new Live(data);}
}
class Imaging {static void checkPair(Live source,Live result){}}
class Build extends android.os.Build {}
class android {static class os {
static class Build {static class VERSION {static int SDK_INT=36;}}
static class SystemClock {
    static long elapsedRealtime(){return System.nanoTime()/1000000L;}
}}}
class BatchScopeSheet {static void open(Home h,BatchTrial trial){}}
class Trials {void release(){}}
class Label {String value="";void setText(String text){value=text;}}
class WindowManager {static class LayoutParams {static final int FLAG_KEEP_SCREEN_ON=1;}}
record Window(CountDownLatch signal) {
    void addFlags(int flags){}
    void clearFlags(int flags){signal.countDown();}
}
class AlertDialog {static class Builder {
    interface Fn {void run(Object a,Object b);}
    Builder(Home h){}
    Builder setTitle(String s){return this;}
    Builder setMessage(String s){return this;}
    Builder setPositiveButton(String s,Fn f){return this;}
    Builder setNegativeButton(String s,Fn f){return this;}
    Builder setNeutralButton(String s,Fn f){return this;}
    void show(){}
}}
"""
