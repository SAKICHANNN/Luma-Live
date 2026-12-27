package studio.luma.live;

import android.net.Uri;
import java.security.MessageDigest;
import java.util.*;
import java.util.concurrent.*;
import studio.luma.live.BatchTrial.Memory;
import studio.luma.live.BatchTrial.Selection;
import static studio.luma.live.BatchTrial.Scope.*;

// Only dependencies of unmodified BatchTrial.java. The integration suite uses the real Storage.
class Home {static String key(byte[] h,int[] p){return Arrays.toString(h)+Arrays.toString(p);}}
class Live {
    final byte[] data;
    Live(int n,int salt){data=new byte[n];Arrays.fill(data,(byte)salt);}
}
class Codec {
    static final int MODE=0;
    static int target(int[] p,int input){return p[1]==0?input:p[1];}
}
class BatchStats {static String bytes(long n){return Long.toString(n);}}
class Storage {
    static byte[] sha(byte[] data) throws Exception{return MessageDigest.getInstance("SHA-256").digest(data);}
    static class Receipt {byte[] digest; Receipt(byte[] d){digest=d;}}
}
public final class MemoryCases {
    interface Body {void run() throws Exception;}
    static void check(boolean ok,String msg){if(!ok)throw new AssertionError(msg);}
    static void reject(Body f)throws Exception{
        try{f.run();}catch(IllegalArgumentException expected){return;}
        throw new AssertionError("expected rejection");
    }
    static final List<Memory> owned=new ArrayList<>();
    static int tests,failed;
    static void test(String id,Body body){
        tests++;
        try{body.run();System.out.println("PASS "+id);}
        catch(Throwable e){failed++;System.out.println("FAIL "+id);e.printStackTrace(System.out);}
        finally{for(Memory x:owned)x.clear();owned.clear();}
    }
    static Memory memory(){
        Memory m=new Memory();owned.add(m);return m;
    }
    static Memory enable(){
        Memory m=memory();m.begin(m.generation(),0);check(m.ticket()!=0,"feature unexpectedly disabled");return m;
    }
    static byte[] hash(int i) throws Exception{return Storage.sha(new byte[]{(byte)i,2,3,4});}
    static int[] plan(int mode,int limit){return new int[]{mode,limit,85,75};}
    static BatchTrial rows(int mode,int limit,Live... images) throws Exception{
        ArrayList<Uri> uris=new ArrayList<>();ArrayList<int[]> plans=new ArrayList<>();
        for(int i=0;i<images.length;i++){uris.add(new Uri(20+i));plans.add(plan(mode,limit));}
        BatchTrial t=new BatchTrial(uris,plans);
        for(int i=0;i<images.length;i++)t.measure(i,hash(i),32,images[i].data);
        return t;
    }
    static Selection cap(BatchTrial t){return t.new Selection(CAPPED);}
    static Selection passed(BatchTrial t){return t.new Selection(PASSED);}
    static void empty(Memory m){check(m.used()==0,"retained "+m.used());}
    static int B(){return (int)Math.min(16000000L,Runtime.getRuntime().maxMemory()/16);}
    static void retry(int accept) throws Exception{
        Memory m=enable();long k=m.ticket();
        Live a=new Live(11,1),b=new Live(12,2),c=new Live(7,3),aa=new Live(8,4),bb=new Live(9,5);
        BatchTrial t=rows(0,10,a,b,c),p=t.fork();
        for(int i=0;i<3;i++)m.offer(k,t,i,new Live[]{a,b,c}[i],false);
        for(int i=0;i<2;i++){
            Live l=i==0?aa:bb;
            int[] changed=t.plan(i);changed[2]=75;
            p.replaceOver(i,hash(i),32,changed,l.data);m.offer(k,p,i,l,true);
        }
        check(m.used()==5*256+47,"both pending and ready must count");
        check(cap(p).take(m,k,0,32)==null&&cap(p).take(m,k,1,32)==null,"used unapproved retry");
        BitSet bits=BitSet.valueOf(new long[]{accept});
        BatchTrial result=accept==0?t:t.withRetries(p,bits);
        m.retain(k,result);
        check(m.used()==3*256+7+(bits.get(0)?8:11)+(bits.get(1)?9:12),"stale row not dropped");
        for(int i=0;i<2;i++){
            BatchTrial denied=bits.get(i)?t:p;
            check(passed(denied).take(m,k,i,32)==null,"stale or unselected proposal reused");
            Live expected=i==0?(bits.get(i)?aa:a):(bits.get(i)?bb:b);
            check(passed(result).take(m,k,i,32)==expected,"wrong retry branch");
        }
        check(passed(result).take(m,k,2,32)==c,"unchanged row lost");empty(m);
    }
    public static void main(String[] args)throws Exception{
        Live a=new Live(7,31);
        BatchTrial t=rows(0,10,a);
        test("off_initial",()->{Memory m=memory();check(m.ticket()==0,"on by default");m.offer(0,t,0,a,false);empty(m);});
        test("off_explicit",()->{Memory m=enable();m.offer(m.ticket(),t,0,a,false);m.begin(0,0);empty(m);check(m.ticket()==0,"off ignored");});
        test("stale_consent",()->{Memory m=memory();long old=m.generation();m.clear();m.begin(old,0);check(m.ticket()==0,"stale opt-in accepted");});
        test("take_once",()->{
            Memory m=enable();long k=m.ticket();m.offer(k,t,0,a,false);
            check(m.used()==263,"missing charge");
            check(cap(t).take(m,k,0,32)==a&&cap(t).take(m,k,0,32)==null,"reuse count");empty(m);
        });
        test("distinct_table_same_byte_content",()->{
            Memory m=enable();long k=m.ticket();m.offer(k,t,0,a,false);
            check(cap(rows(0,10,a)).take(m,k,0,32)==null,"cross-table reuse");
            check(cap(t).take(m,k,0,32)==a,"unexpected ownership loss");
        });
        test("length_mismatch",()->{Memory m=enable();m.offer(m.ticket(),t,0,new Live(6,31),false);empty(m);});
        test("other_uri",()->reject(()->cap(t).checkSource(0,new Uri(21),t.plan(0),hash(0))));
        test("other_sha",()->reject(()->cap(t).checkSource(0,t.uri(0),t.plan(0),hash(1))));
        test("other_plan_late_field",()->{
            int[] p=t.plan(0);p[3]--;reject(()->cap(t).checkSource(0,t.uri(0),p,hash(0)));
        });
        test("other_output_sha_same_size",()->{
            Memory m=enable();long k=m.ticket();m.offer(k,t,0,new Live(7,32),false);
            Live hit=cap(t).take(m,k,0,32);if(hit!=null)reject(()->cap(t).checkOutput(0,hit.data));
        });
        test("mutated_after_offer",()->{
            Live x=new Live(7,31);Memory m=enable();long k=m.ticket();m.offer(k,t,0,x,false);x.data[6]^=1;
            Live hit=cap(t).take(m,k,0,32);if(hit!=null)reject(()->cap(t).checkOutput(0,hit.data));
        });
        test("other_prior_sha",()->reject(()->cap(t).checkPrior(0,new Storage.Receipt(hash(0)))));
        test("target_changed_before_export",()->{
            BatchTrial v=rows(0,0,a);Memory m=enable();long k=m.ticket();m.offer(k,v,0,a,false);
            reject(()->cap(v).take(m,k,0,33));
        });
        test("strict_over_passed",()->{
            BatchTrial v=rows(1,6,a);Memory m=enable();long k=m.ticket();m.offer(k,v,0,a,false);
            check(cap(v).size()==0,"strict oversized selectable");reject(()->passed(v).take(m,k,0,32));
        });
        test("picked_original_index",()->{
            Live b=new Live(8,30);BatchTrial v=rows(0,10,a,b);
            Memory m=enable();long k=m.ticket();m.offer(k,v,0,a,false);m.offer(k,v,1,b,false);
            BatchTrial.Picking p=cap(v).edit();p.set(0,false);Selection s=p.snapshot();
            check(s.index(0)==1&&s.take(m,k,0,32)==b&&m.used()==263,"wrong slot consumed");
        });
        for(int mask=0;mask<4;mask++){int choice=mask;test("adopt_mask_"+choice,()->retry(choice));}
        test("budget_formula",()->{
            for(long n:new long[]{0,1,255,16_777_216L,256_000_000L,1L<<33,Long.MAX_VALUE})
                check(Memory.budget(n)==Math.min(16_000_000L,n/16),"heap budget "+n);
        });
        test("reserved_exact",()->{
            Memory m=memory();m.begin(m.generation(),B()-263);long k=m.ticket();m.offer(k,t,0,a,false);
            check(m.used()==263,"exact fit");m.offer(k,t,0,a,true);check(m.used()==263,"reservation overflow");
        });
        test("reserved_short_one_byte",()->{
            Memory m=memory();m.begin(m.generation(),B()-262);m.offer(m.ticket(),t,0,a,false);empty(m);
        });
        test("reserved_exhausted",()->{
            Memory m=memory();m.begin(m.generation(),Integer.MAX_VALUE);m.offer(m.ticket(),t,0,a,false);empty(m);
        });
        test("budget_staged_plus_ready",()->{
            Memory m=enable();long k=m.ticket();Live x=new Live(B()/2-256,4),y=new Live(B()/2-256,5);
            BatchTrial q=rows(2,0,x,y,a);m.offer(k,q,0,x,false);m.offer(k,q,1,y,true);
            check(m.used()==B(),"combined charge");m.offer(k,q,2,a,false);check(m.used()<=B(),"cap exceeded");
        });
        test("single_large_rejected",()->{
            Memory m=enable();Live x=new Live(B()-255,4);m.offer(m.ticket(),rows(2,0,x),0,x,false);empty(m);
        });
        test("two_owners_shared_bound",()->{
            Memory m=enable();Live x=new Live(B()/2,44);m.offer(m.ticket(),rows(2,0,x),0,x,false);
            Memory n=memory();n.begin(n.generation(),0);Live y=new Live(B()/2,45);
            n.offer(n.ticket(),rows(2,0,y),0,y,false);
            check(m.used()+n.used()<=B(),"two active owners "+m.used()+" + "+n.used()+" > "+B());
        });
        test("stale_clear_cannot_erase_new",()->{
            Memory m=enable();long k=m.ticket();m.clear();m.begin(m.generation(),0);long fresh=m.ticket();
            m.offer(fresh,t,0,a,false);m.clear(k);check(cap(t).take(m,fresh,0,32)==a,"stale clear");
        });
        test("delayed_write_after_clear_and_reenable",()->{
            Memory m=enable();long old=m.ticket();
            CountDownLatch go=new CountDownLatch(1);
            FutureTask<Void> delayed=new FutureTask<>(()->{go.await();m.offer(old,t,0,a,false);m.retain(old,t);return null;});
            Thread thread=new Thread(delayed);thread.setDaemon(true);thread.start();
            m.clear();m.begin(m.generation(),0);go.countDown();delayed.get(3,TimeUnit.SECONDS);
            empty(m);check(m.ticket()!=old&&cap(t).take(m,m.ticket(),0,32)==null,"old write persisted");
        });
        test("concurrent_read_consumes_once",()->{
            Memory m=enable();long k=m.ticket();m.offer(k,t,0,a,false);
            ExecutorService pool=Executors.newFixedThreadPool(4);
            try{
                int count=0;List<Callable<Live>> readers=new ArrayList<>();
                for(int i=0;i<64;i++)readers.add(()->cap(t).take(m,k,0,32));
                for(Future<Live> f:pool.invokeAll(readers))if(f.get()!=null)count++;
                check(count==1,"concurrent hits "+count);empty(m);
            }finally{pool.shutdownNow();}
        });
        System.out.println("memory "+(tests-failed)+"/"+tests);
        if(failed!=0)throw new AssertionError(failed+" failures");
    }
}

class Pressure {
    public static void main(String[] args) {
        Memory memory=new Memory();long permission=memory.generation();
        if(Runtime.getRuntime().maxMemory()>=48_000_000L)throw new AssertionError("check requires a small heap");
        memory.begin(permission,0);
        if(memory.ticket()!=0||memory.used()!=0||memory.generation()==permission)
            throw new AssertionError("pressure failed to invalidate");
        System.out.println("PASS small_heap_disables_reuse");
        System.out.println("pressure 1/1");
    }
}
