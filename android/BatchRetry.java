package studio.luma.live;

import android.net.Uri;
import java.util.*;

/** An in-memory proposal. The activity's settings and measurements are replaced
 * together on the UI thread only after the second, user-initiated source check. */
final class BatchRetry {
    static final class Rule {
        final int kind;
        private final int[] values;
        final boolean hdr;
        Rule(int kind,int value,boolean hdr){
            int max=kind==0?8192:kind==SizeRule.SHORT?99999:
                kind==SizeRule.SCALE?100000:kind==SizeRule.PIXELS?999999:0;
            if(value<(kind==0?1280:1)||value>max)
                throw new IllegalArgumentException("尺寸超出范围");
            this.kind=kind;this.values=new int[]{value};this.hdr=hdr;
        }
        Rule(String steps,boolean hdr){
            this.kind=SizeRule.SCALE;this.values=RetrySteps.parse(steps);this.hdr=hdr;
        }
        int count(){return values.length;}
        String label(int step){return SizeRule.decimal(values[step])+"%";}
        int[] change(int[] plan,int step){
            if(plan.length!=17||plan[Codec.MODE]!=0||(plan[Codec.LOCKED]&3)!=0)
                throw new IllegalArgumentException("本张设置不适合缩图");
            int[] next=plan.clone();
            int value=values[step];
            next[Codec.EDGE]=kind==0?value:0;
            next[Codec.RULE]=kind;
            next[Codec.FIRST]=kind==0?0:value;
            next[Codec.SECOND]=0;
            next[Codec.ADAPTIVE]=(next[Codec.ADAPTIVE]&~2)|(hdr?2:0);
            if(!SizeRule.valid(next))throw new IllegalArgumentException("不支持此尺寸设置");
            return next;
        }
    }
    final BatchTrial original;
    final Rule rule;
    private final BatchTrial proposed;
    private final long token;
    // A review retains text and measurement digests only, never encoded images.
    static final class Entry {
        final int index;
        private final StringBuilder history=new StringBuilder();
        private String result;
        Entry(int i){index=i;}
        void record(String line){
            if(history.length()>0)history.append("\n\n");
            history.append(line);
        }
        String title(){return "第 "+(index+1)+" 张  ·  "+result;}
        String history(){return history.toString();}
    }
    private final ArrayList<Entry> entries=new ArrayList<>();
    private final BitSet accepted=new BitSet(),selected=new BitSet();
    private int locked,unchanged,missed,failed,duplicate;
    private long before,after;
    private boolean reviewed;

    private BatchRetry(BatchTrial trial,Rule requested,long ticket){
        token=ticket;
        original=trial;rule=requested;proposed=trial.fork();
    }
    int count(){return accepted.cardinality();}
    List<Entry> entries(){return Collections.unmodifiableList(entries);}
    boolean eligible(int i){return accepted.get(i);}
    boolean checked(int i){return selected.get(i);}
    int checkedCount(){return selected.cardinality();}
    void check(int i,boolean value){
        if(reviewed&&eligible(i))selected.set(i,value);
    }
    void checkAll(boolean value){
        if(!reviewed)return;
        if(value)selected.or(accepted);else selected.clear();
    }
    String totals(){
        long from=0,to=0;
        for(int i=selected.nextSetBit(0);i>=0;i=selected.nextSetBit(i+1)){
            from+=original.bytes(i);to+=proposed.bytes(i);
        }
        return "已勾选 "+checkedCount()+" / "+count()+" 张\n原试算  "+BatchStats.bytes(from)+
            "\n重试后  "+BatchStats.bytes(to)+"\n减少  "+BatchStats.bytes(from-to);
    }
    void discard(Home h){reviewed=false;h.trialMemory.retain(token,original);}
    String headline(){
        return "超标 "+original.overCount()+" 张  ·  可采用 "+count()+" 张";
    }
    String summary(){
        String text="锁定 "+locked+" 张  ·  未再缩小 "+unchanged+" 张\n仍超标 "+missed+
            " 张  ·  重复 "+duplicate+" 张  ·  未通过 "+failed+" 张";
        if(count()>0)text+=String.format(Locale.ROOT,"\n可采用项合计 %.3f → %.3f MB",before/1e6,after/1e6);
        return text;
    }
    private boolean current(Home h){
        return !h.stopped&&!h.isFinishing()&&h.currentTrial(original);
    }
    private static void stale(Home h){h.status.setText("选片、设置或试算已变化，未采用重试结果");}
    private static final String PENDING="同一原片有副本待核对，请先检查 Pictures/Luma";
    private boolean pending(Home h,int i,String next){
        String old=original.measuredKey(i);
        return h.files.awaiting(old)||next!=null&&h.files.awaiting(next)||h.files.awaitingSource(old);
    }
    private String tries(int attempts){
        return rule.count()>1?"  ·  尝试 "+attempts+" 次":"";
    }
    static void start(Home h,BatchTrial trial,Rule requested){
        if(h.stopped||h.isFinishing()||!h.currentTrial(trial)||trial.overCount()==0){stale(h);return;}
        final long token=h.trialMemory.ticket();
        h.trialMemory.retain(token,trial);
        h.task("只重试超标项，不保存照片…",true,()->{
            BatchRetry retry=new BatchRetry(trial,requested,token);
            retry.measure(h);
            return ()->{
                if(h.cancelled){h.trialMemory.clear(token);h.status.setText("已取消重试，原试算和设置未变");return;}
                if(!retry.current(h)){h.trialMemory.clear(token);stale(h);return;}
                retry.reviewed=true;
                retry.checkAll(true);
                h.status.setText(retry.headline()+"  ·  尚未采用");
                BatchScopeSheet.review(h,retry);
            };
        });
    }
    private void measure(Home h)throws Exception{
        HashSet<String> measured=new HashSet<>();
        for(int i=0;i<original.total();i++){
            String key=original.measuredKey(i);
            if(key!=null)measured.add(key);
        }
        int ordinal=0,total=original.overCount();
        for(int i=0;i<original.total()&&!h.cancelled&&!h.closed;i++){
            if(!original.over(i))continue;
            ordinal++;
            Entry entry=new Entry(i);entries.add(entry);
            if(pending(h,i,null)){failed++;entry.result=PENDING;continue;}
            int[] plan=original.plan(i);
            if((plan[Codec.LOCKED]&3)!=0){locked++;entry.result="主图或增益图已锁定，已跳过";continue;}
            int attempts=0;
            String stage="读取原片";
            try{
                if(token!=0)h.trialMemory.checkPressure();
                byte[] data=h.files.read(original.uri(i)),hash=Storage.sha(data);
                if(!original.sameSource(i,hash)){failed++;entry.result="原片已变化，未重试";continue;}
                Live x=new Live(data);
                PhotoSize source=PhotoSize.of(x),old=source.fit(SizeRule.cap(plan,source));
                int previous=old.longer(),lastExcess=0;
                boolean done=false;
                for(int step=0;step<rule.count();step++){
                    if(h.cancelled||h.closed)return;
                    int[] next=rule.change(plan,step);
                    String level=rule.count()>1?rule.label(step)+"  ·  ":"";
                    stage=rule.count()>1?rule.label(step):SizeRule.label(next);
                    PhotoSize smaller=source.fit(SizeRule.cap(next,source));
                    stage+="  ·  "+smaller;
                    // Resolved pixel dimensions can coincide despite different percentages.
                    if(smaller.longer()>=previous){
                        entry.record(stage+"\n已跳过  ·  "+(smaller.longer()==previous?"像素尺寸相同":"尺寸没有缩小"));
                        continue;
                    }
                    previous=smaller.longer();
                    String key=Home.key(hash,next);
                    if(pending(h,i,key))throw new IllegalArgumentException(PENDING);
                    if(rule.hdr&&!BatchPlan.supports(x))
                        throw new IllegalArgumentException("高光参数不匹配，请试标准缩放");
                    if(measured.contains(key)){
                        duplicate++;entry.result="与已试算项重复"+tries(attempts);
                        entry.record(stage+"\n已跳过  ·  与已试算项重复");done=true;break;
                    }
                    if(h.cancelled||h.closed)return;
                    attempts++;
                    stage="第 "+attempts+" 次  ·  "+stage;
                    Live output=h.encode(x,next,"重试 "+ordinal+" / "+total+"  ·  原第 "+(i+1)+" 张  ·  "+level).output;
                    if(h.cancelled||h.closed)return;
                    Imaging.checkPair(x,output);
                    if(h.cancelled||h.closed)return;
                    if(pending(h,i,key))throw new IllegalArgumentException(PENDING);
                    int bytes=output.data.length;
                    lastExcess=bytes-original.limit(i);
                    entry.record(stage+"\n"+BatchStats.bytes(bytes)+"  ·  "+
                        (lastExcess>0?"超出 "+BatchStats.bytes(lastExcess):"达标，余量 "+BatchStats.bytes(-(long)lastExcess)));
                    if(lastExcess>0)continue;
                    proposed.replaceOver(i,hash,data.length,next,output.data);
                    measured.add(key);accepted.set(i);
                    if(token!=0)h.trialMemory.offer(token,proposed,i,output,true);
                    before+=original.bytes(i);after+=bytes;
                    entry.result="可采用  ·  "+level+old+" → "+smaller+"  ·  "+BatchStats.bytes(bytes)+tries(attempts);
                    done=true;break;
                }
                if(!done){
                    if(attempts==0){unchanged++;entry.result="无法进一步缩小"+tries(0);}
                    else{missed++;entry.result="仍超出 "+BatchStats.bytes(lastExcess)+tries(attempts);}
                }
            }catch(Exception e){
                if(h.cancelled||h.closed)return;
                failed++;entry.result=Home.reason(e)+tries(attempts);
                entry.record(stage+"\n未通过  ·  "+Home.reason(e));
            }
        }
    }
    private String held(Home h,int i){
        return pending(h,i,proposed.measuredKey(i))?"第 "+(i+1)+" 张未采用。"+PENDING+"。整批设置未变。":null;
    }
    void adopt(Home h){
        if(!reviewed||selected.isEmpty())return;
        reviewed=false;
        if(!current(h)){h.trialMemory.clear(token);stale(h);return;}
        // The worker and the UI completion use one snapshot, independent of
        // queued checkbox events and of the full list of successful proposals.
        final BitSet chosen=(BitSet)selected.clone();
        BatchTrial applied=original.withRetries(proposed,chosen);
        Map<Uri,int[]> updated=new HashMap<>(h.individual);
        for(int i=chosen.nextSetBit(0);i>=0;i=chosen.nextSetBit(i+1))
            updated.put(original.uri(i),applied.plan(i));
        h.task("正在重新核对拟采用的原片…",true,()->{
            for(int i=chosen.nextSetBit(0);i>=0;i=chosen.nextSetBit(i+1)){
                if(h.closed||h.cancelled)break;
                String problem=held(h,i);
                if(problem!=null){discard(h);return ()->h.status.setText(problem);}
                try{
                    if(original.sameSource(i,Storage.sha(h.files.read(original.uri(i)))))continue;
                }catch(Exception unavailable){
                    // An unreadable input is not evidence that the original is unchanged.
                }
                String warning="第 "+(i+1)+" 张已变化或无法读取，本次未采用，请重新试算";
                discard(h);
                return ()->h.status.setText(warning);
            }
            return ()->{
                if(h.cancelled){h.trialMemory.clear(token);h.status.setText("已取消采用，原试算和设置未变");return;}
                if(!current(h)||!applied.matches(h.items,updated,h.common)){h.trialMemory.clear(token);stale(h);return;}
                for(int i=chosen.nextSetBit(0);i>=0;i=chosen.nextSetBit(i+1)){
                    String problem=held(h,i);
                    if(problem!=null){discard(h);h.status.setText(problem);return;}
                }
                boolean refresh=chosen.get(h.index);
                if(refresh&&h.live!=null&&!original.sameSource(h.index,h.sourceHash)){
                    discard(h);
                    h.status.setText("当前预览的原片已变化，本次未采用，请重新选片");return;
                }
                h.individual=updated;h.rehearsal=applied;
                h.trialMemory.retain(token,applied);
                if(refresh){
                    h.options=updated.get(h.items.get(h.index));
                    h.trials=null;h.reset();
                }
                h.status.setText("已采用 "+chosen.cardinality()+" 张  ·  未保存照片");
                BatchScopeSheet.open(h,applied);
            };
        });
    }
}
