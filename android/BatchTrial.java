package studio.luma.live;

import android.net.Uri;
import java.security.MessageDigest;
import java.util.*;

/** Activity-local rehearsal. Its rows retain only ordered identities and digests.
 * Built on the worker and handed to the UI only after the rehearsal stops. */
final class BatchTrial {
    enum Scope {
        PASSED("试算通过","含超出近似目标的照片和按画质处理的照片。"),
        CAPPED("未超标","只选有体积目标且不超标的照片。排除按画质，另存时逐张严守上限。");
        final String label,explanation;
        Scope(String label,String explanation){this.label=label;this.explanation=explanation;}
    }
    private static final class Row {
        final byte[] source,output;
        final int bytes,limit;
        Row(byte[] hash,int before,byte[] data,int[] recipe)throws Exception{
            source=hash.clone();output=Storage.sha(data);bytes=data.length;
            limit=recipe[Codec.MODE]==2?-1:Codec.target(recipe,before);
        }
        boolean capped(){return limit>=0&&bytes<=limit;}
    }
    private final ArrayList<Uri> sources;
    private final ArrayList<int[]> recipes=new ArrayList<>();
    private final Row[] rows;
    /**
     * Home owns one optional buffer, never the trial or a dialog. A Row is an
     * immutable identity: a fork shares exactly its unchanged rows. A retry
     * replaces each accepted row with a fresh identity. No second image copy.
     * Only captured foreground tickets may offer/consume. Dropping the list
     * needs no allocation, even in the OOM path.
     */
    static final class Memory {
        private static final class Item {
            final int index;
            final Row row;
            final Live image;
            boolean pending;
            Item next;
            Item(int i,Row r,Live x,boolean staged,Item tail){
                index=i;row=r;image=x;pending=staged;next=tail;
            }
        }
        static int budget(long heap){return (int)Math.min(16000000L,heap/16);}
        private static int cost(Live x){return x.data.length+256;}
        // Multiple visible activities share only this integer, never entries.
        private static int processUsed;
        private static synchronized boolean charge(int delta){
            if(delta>0&&delta>budget(Runtime.getRuntime().maxMemory())-processUsed)return false;
            processUsed+=delta;return true;
        }
        private Item head;
        private long generation=1;
        private int available,used;
        private boolean active;
        synchronized long generation(){return generation;}
        synchronized long ticket(){return active?generation:0;}
        synchronized int used(){return used;}
        synchronized void clear(){
            head=null;if(used!=0)charge(-used);
            used=available=0;active=false;
            if(++generation==0)generation++;
        }
        synchronized void clear(long token){if(token==generation)clear();}
        synchronized void begin(long permission,int reserved){
            boolean allowed=permission==generation;
            clear();
            if(!allowed)return;
            available=budget(Runtime.getRuntime().maxMemory())-Math.max(0,reserved);
            active=available>256;
            checkPressure();
        }
        synchronized void checkPressure(){
            if(!active)return;
            Runtime r=Runtime.getRuntime();
            long free=r.maxMemory()-r.totalMemory()+r.freeMemory();
            if(free<Math.max(48000000L,r.maxMemory()/3))clear();
        }
        synchronized void offer(long token,BatchTrial trial,int i,Live x,boolean pending){
            if(!active||generation!=token)return;
            checkPressure();
            int bytes=cost(x);
            if(!active||bytes>available-used||x.data.length!=trial.rows[i].bytes)return;
            try{
                Item next=new Item(i,trial.rows[i],x,pending,head);
                if(charge(bytes)){head=next;used+=bytes;}
            }catch(OutOfMemoryError low){clear();}
        }
        // Before adoption, proposals cannot be consumed, even by a stale view.
        // Calling this with the original table also discards abandoned proposals.
        synchronized void retain(long token,BatchTrial accepted){
            if(!active||generation!=token)return;
            Item prev=null;
            for(Item e=head;e!=null;e=e.next){
                if(e.index<accepted.total()&&e.row==accepted.rows[e.index]){
                    e.pending=false;prev=e;
                }else{
                    if(prev==null)head=e.next;else prev.next=e.next;
                    used-=cost(e.image);charge(-cost(e.image));
                }
            }
        }
        private synchronized Live take(long token,int i,Row expected){
            if(!active||generation!=token)return null;
            checkPressure();
            Item prev=null;
            for(Item e=head;e!=null;e=e.next){
                if(!e.pending&&i==e.index&&expected==e.row){
                    if(prev==null)head=e.next;else prev.next=e.next;
                    used-=cost(e.image);charge(-cost(e.image));
                    return e.image;
                }
                prev=e;
            }
            return null;
        }
    }
    // A sheet holds only a token. The trial never retains an activity or view.
    private long sheet,revision;
    long newSheet(){return ++sheet;}
    boolean ownsSheet(long token){return token==sheet;}
    BatchTrial(List<Uri> items,List<int[]> plans){
        if(plans.size()!=items.size())throw new IllegalArgumentException("选片和设置不一致");
        sources=new ArrayList<>(items);
        for(int[] recipe:plans)recipes.add(recipe.clone());
        rows=new Row[items.size()];
    }
    void measure(int index,byte[] hash,int before,byte[] data)throws Exception{
        if(rows[index]!=null)throw new IllegalArgumentException("此项已经试算");
        rows[index]=new Row(hash,before,data,recipes.get(index));
        revision++;
    }
    int total(){return rows.length;}
    boolean over(int i){
        return rows[i]!=null&&recipes.get(i)[Codec.MODE]==0&&rows[i].bytes>rows[i].limit;
    }
    int overCount(){
        int n=0;
        for(int i=0;i<rows.length;i++)if(over(i))n++;
        return n;
    }
    Uri uri(int i){return sources.get(i);}
    int[] plan(int i){return recipes.get(i).clone();}
    int bytes(int i){return rows[i].bytes;}
    int limit(int i){return rows[i].limit;}
    String measuredKey(int i){return rows[i]==null?null:Home.key(rows[i].source,recipes.get(i));}
    boolean sameSource(int i,byte[] hash){
        return rows[i]!=null&&hash!=null&&MessageDigest.isEqual(rows[i].source,hash);
    }
    // Rows are immutable. A proposal has its own table and recipe arrays;
    // no operation on it invalidates the sheet that launched the retry.
    BatchTrial fork(){
        BatchTrial result=new BatchTrial(sources,recipes);
        System.arraycopy(rows,0,result.rows,0,rows.length);
        return result;
    }
    // Copy only explicitly selected measurements. Retain the original row and
    // recipe for each unchecked item, including previously unmeasured rows.
    BatchTrial withRetries(BatchTrial proposed,BitSet selected){
        if(!sources.equals(proposed.sources)||selected.isEmpty()||selected.length()>rows.length)
            throw new IllegalArgumentException("重试清单与选片不一致");
        BatchTrial result=fork();
        for(int i=selected.nextSetBit(0);i>=0;i=selected.nextSetBit(i+1)){
            Row next=proposed.rows[i];
            if(!over(i)||next==null||!next.capped()||next.limit!=rows[i].limit||
                    !sameSource(i,next.source)||proposed.recipes.get(i)[Codec.MODE]!=0)
                throw new IllegalArgumentException("所选方案与原试算不一致");
            result.recipes.set(i,proposed.plan(i));
            result.rows[i]=next;
        }
        return result;
    }
    void replaceOver(int i,byte[] hash,int before,int[] plan,byte[] data)throws Exception{
        if(!over(i)||!sameSource(i,hash))throw new IllegalArgumentException("原片或试算已变化");
        Row candidate=new Row(hash,before,data,plan);
        if(candidate.limit!=rows[i].limit||!candidate.capped())
            throw new IllegalArgumentException("重试未满足原目标");
        recipes.set(i,plan.clone());rows[i]=candidate;
        revision++;
    }
    boolean matches(List<Uri> items,Map<Uri,int[]> individual,int[] common){
        if(!sources.equals(items))return false;
        for(int i=0;i<rows.length;i++)
            if(!Arrays.equals(recipes.get(i),individual.getOrDefault(sources.get(i),common)))return false;
        return true;
    }
    final class Selection {
        final Scope scope;
        final long bytes;
        private final int[] indices;
        private final long version=revision;
        private final boolean picked;
        Selection(Scope scope){
            this.scope=Objects.requireNonNull(scope);
            picked=false;
            int[] keep=new int[rows.length];
            int n=0;long sum=0;
            for(int i=0;i<rows.length;i++){
                Row row=rows[i];
                if(row==null||scope==Scope.CAPPED&&!row.capped())continue;
                keep[n++]=i;sum+=row.bytes;
            }
            indices=Arrays.copyOf(keep,n);bytes=sum;
        }
        // Positions address the already-filtered range, never the original list.
        // Copy into an immutable snapshot before exposing an export action.
        private Selection(Selection range,BitSet checked){
            if(!range.current(BatchTrial.this)||checked.isEmpty()||checked.length()>range.size())
                throw new IllegalArgumentException("请在当前范围内至少勾选一张");
            scope=range.scope;picked=true;
            indices=new int[checked.cardinality()];
            int count=0;long sum=0;
            for(int p=checked.nextSetBit(0);p>=0;p=checked.nextSetBit(p+1)){
                int i=range.index(p);
                indices[count++]=i;
                sum+=rows[i].bytes;
            }
            bytes=sum;
        }
        int size(){return indices.length;}
        int index(int position){return indices[position];}
        boolean current(BatchTrial active){return active==BatchTrial.this&&version==revision&&size()>0;}
        Picking edit(){return new Picking(this);}
        String numbers(int start,int length){
            if(start<0||start>=size()||length<1)throw new IllegalArgumentException("编号范围无效");
            StringBuilder out=new StringBuilder("原选编号  ");
            for(int p=start;p<size()&&p-start<length;p++){
                if(p>start)out.append("、");
                out.append(index(p)+1);
            }
            return out.toString();
        }
        String counts(){
            return "原选 "+total()+" 张  ·  拟另存 "+size()+" 张  ·  筛除 "+(total()-size())+" 张"+
                (picked?"\n仅所选 "+size()+" 张":"");
        }
        void checkSource(int position,Uri uri,int[] plan,byte[] hash){
            int i=index(position);
            if(!sources.get(i).equals(uri)||!Arrays.equals(recipes.get(i),plan)||
                    !MessageDigest.isEqual(rows[i].source,hash))
                throw new IllegalArgumentException("原片或设置与试算时不同，已跳过。请重新试算");
        }
        // checkSource has already compared URI, SHA and the complete original plan.
        // Preserve the recipe and continuation key. CAPPED is an export constraint.
        Live take(Memory memory,long token,int position,int before){
            int i=index(position);
            Row row=rows[i];
            Live image=memory.take(token,i,row);
            if(image==null)return null;
            int[] plan=recipes.get(i);
            int limit=plan[Codec.MODE]==2?-1:Codec.target(plan,before);
            if(version!=revision||limit!=row.limit||
                    (scope==Scope.CAPPED||plan[Codec.MODE]==1)&&image.data.length>limit)
                throw new IllegalArgumentException("暂存结果的体积上限已变化，请重新试算");
            return image;
        }
        void checkOutput(int position,byte[] data)throws Exception{
            Row row=rows[index(position)];
            if(scope==Scope.CAPPED&&data.length>row.limit)
                throw new IllegalArgumentException("另存结果超过本张上限 "+BatchStats.bytes(data.length-row.limit)+"，已跳过。请重新试算");
            if(data.length!=row.bytes||!MessageDigest.isEqual(row.output,Storage.sha(data)))
                throw new IllegalArgumentException("另存结果与试算不一致，已跳过。请重新试算");
        }
        void checkPrior(int position,Storage.Receipt prior){
            if(!MessageDigest.isEqual(rows[index(position)].output,prior.digest))
                throw new IllegalArgumentException("已有副本与本次试算不同，未重复另存。请先检查已有副本");
        }
    }
    /** UI-local selection. No source reads, filenames, URIs or compressed bytes in labels. */
    final class Picking {
        private final Selection range;
        private final BitSet checked=new BitSet();
        private long sum;
        private int count,over,quality;
        private Picking(Selection range){
            if(!range.current(BatchTrial.this))throw new IllegalArgumentException("没有可挑选的照片");
            this.range=range;
            all(true);
        }
        int size(){return range.size();}
        int count(){return count;}
        long bytes(){return sum;}
        Scope scope(){return range.scope;}
        boolean current(BatchTrial active){return range.current(active);}
        boolean checked(int p){return p>=0&&p<size()&&checked.get(p);}
        void set(int p,boolean value){
            if(p<0||p>=size()||checked.get(p)==value)return;
            Row row=rows[range.index(p)];
            int step=value?1:-1;
            checked.set(p,value);count+=step;sum+=(long)step*row.bytes;
            if(row.limit<0)quality+=step;
            else if(!row.capped())over+=step;
        }
        void all(boolean value){for(int p=0;p<size();p++)set(p,value);}
        void invert(){for(int p=0;p<size();p++)set(p,!checked(p));}
        String label(int p){
            int i=range.index(p);
            Row row=rows[i];
            String detail=row.limit<0?"按画质，未设体积目标":
                row.capped()?"余量 "+BatchStats.bytes(row.limit-row.bytes):"超出 "+BatchStats.bytes(row.bytes-row.limit);
            return "第 "+(i+1)+" 张  ·  试算 "+BatchStats.bytes(row.bytes)+"\n"+detail;
        }
        String summary(){
            return "已勾选 "+count+" / "+size()+" 张\n合计 "+BatchStats.bytes(sum)+
                (over==0?"":"\n超标 "+over+" 张")+(quality==0?"":"\n按画质 "+quality+" 张");
        }
        Selection snapshot(){return new Selection(range,checked);}
    }
}
