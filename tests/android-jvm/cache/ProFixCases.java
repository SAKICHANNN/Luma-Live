package studio.luma.live;

import static studio.luma.live.BatchSafety44.*;
import static studio.luma.live.CacheIntegration.*;

public final class ProFixCases {
    static int count;
    static void passed(String label,boolean yes,String detail) {
        if(!yes)throw new AssertionError(label+": "+detail);
        count++;
        System.out.println("PASS "+label+" | "+detail);
    }
    static Home setup(boolean opted) {
        Home h=new Home();
        h.options=h.common=plan(0,4);
        h.cr.data.put(h.cr.second,new byte[]{5,4,3,2,1,0});
        if(opted)enabled(h);else h.beginTrial(0);
        check(cap(h).size()==2&&h.cr.inserts==0,"trial fixture failed");
        return h;
    }
    static void subset(Home h) {
        h.confirmBatch();
        h.press("选择「未超标」");h.press("挑选另存");box(h,2).click();h.press("下一步");
        check(h.text().contains("仅所选 1 张")&&h.text().contains("原选编号  1"),"subset");
    }
    static void pending(boolean picker,boolean opted) {
        Home h=new Home();
        h.common=h.options=plan(0,4);
        // The two mock sources start with equal data and plan, so the trial excludes one duplicate.
        String old=leavePending(h,h.cr.first,2);
        if(opted)h.beginTrial(h.trialMemory.generation());else h.beginTrial(0);
        check(cap(h).size()==1&&h.files.awaitingSource(h.rehearsal.measuredKey(0))&&
            !h.files.awaiting(h.rehearsal.measuredKey(0)),"wrong source or plan setup");
        h.confirmBatch();h.press("选择「未超标」");
        if(picker){h.press("挑选另存");h.press("下一步");}
        h.press("开始另存 1 张");
        int added=h.cr.inserts-1;
        passed("pending_other_plan_picker_"+picker+"_opted_"+opted,
            h.files.awaiting(old)&&added==0&&h.status.value.contains("待核对")&&h.prefs.writes==0,
            "added="+added+" pending="+h.files.awaiting(old));
        h.onDestroy();
    }
    static void staleOpts(boolean trim) {
        Home h=mix();CheckBox k=confirm(h);k.click();
        if(trim)h.onTrimMemory(10);else{h.onPause();h.onResume();}
        boolean seen=k.isChecked();
        h.neutral.run(null,null);
        passed("option_before_trial_"+(trim?"trim":"pause"),!seen&&h.trialMemory.ticket()==0&&h.trialMemory.used()==0&&h.observed.finished==3,
            "checked="+seen+" ticket="+h.trialMemory.ticket()+" bytes="+h.trialMemory.used()+" trial_count="+h.observed.finished);
        h.onDestroy();
    }
    static void staleBadge(boolean trim) {
        Home h=setup(true);h.confirmBatch();
        if(trim)h.onLowMemory();else{h.onPause();h.onResume();}
        boolean badge=h.text().contains("关闭暂存并释放内存");
        passed("scope_badge_"+(trim?"low":"pause"),!badge&&!h.find("暂存已清空").enabled&&h.trialMemory.ticket()==0&&h.trialMemory.used()==0,
            "scope_still_offers_release="+badge+" ticket="+h.trialMemory.ticket()+" bytes="+h.trialMemory.used());
        h.onDestroy();
    }
    static void pausedClick(boolean stopped) {
        Home h=setup(true);subset(h);Button late=h.find("开始另存");int enc=h.encoded;
        h.onPause();if(stopped)h.onStop();
        late.click();
        h.filtered(true,cap(h));
        h.batch(true,false);
        passed("delayed_click_"+(stopped?"stopped":"paused"),
            h.background&&h.trialMemory.used()==0&&h.cr.inserts==0&&h.encoded==enc&&h.prefs.writes==0,
            "inserted="+h.cr.inserts+" background="+h.background+" stopped="+h.stopped+" reencoded="+(h.encoded-enc));
        if(stopped)h.onStart();
        h.onResume();
        check(h.text().contains("仅所选 1 张"),"subset was lost");
        h.press("开始另存 1 张");
        passed("foreground_manual_retry_"+stopped,h.cr.inserts==1&&h.observed.reused==0&&h.encoded==enc+1&&h.observed.finished==1,
            "inserted="+h.cr.inserts+" reencoded="+(h.encoded-enc));
        h.onDestroy();
    }
    static void cut(String phase) {
        Home h=setup(true);subset(h);
        h.cr.hook=step->{if(step.equals(phase))h.onTrimMemory(10);};
        h.press("开始另存");
        boolean io=h.dialogText.contains("文件读写失败，请检查可用空间或重新选择照片");
        passed("trim_during_"+phase,h.cr.committed.isEmpty()&&h.cr.pending.isEmpty()&&h.observed.failed==1&&!io&&
            h.dialogText.contains("暂存已清空，本张未另存，请重试")&&h.cr.deletes==(phase.equals("pending-hash")?1:0),
            "message_is_file_io="+io+" inserted="+h.cr.inserts+" rolled_back="+h.cr.deletes+" published="+h.cr.committed.size());
        h.onDestroy();
    }
    static void diagnostic(boolean illegalArgument) {
        Home h=setup(true);subset(h);
        String synthetic="content://example.invalid/input/example-name.jpg";
        h.cr.hook=step->{if(step.equals("source-hash")){
            if(illegalArgument)throw new IllegalArgumentException(synthetic);
            throw new SecurityException(synthetic);
        }};
        h.press("开始另存");
        boolean echoed=h.dialogText.contains(synthetic);
        passed("provider_exception_"+(illegalArgument?"argument":"security"),
            h.cr.inserts==0&&h.observed.failed==1&&!echoed,
            "synthetic_uri_shown="+echoed+" outputs="+h.cr.inserts);
        h.onDestroy();
    }
    static void keptSubset() {
        Home h=setup(true);subset(h);
        h.onPause();h.onStop();h.onStart();h.onResume();
        int before=h.encoded;
        h.press("返回编辑");
        boolean same=box(h,1).isChecked()&&!box(h,2).isChecked();
        h.press("下一步");h.press("开始另存");
        passed("subset_after_return",same&&h.observed.finished==1&&h.observed.reused==0&&h.encoded==before+1,
            "selection_kept="+same+" reencoded="+(h.encoded-before)+" inserted="+h.cr.inserts);
        h.onDestroy();
    }
    static void rejectedCandidate() {
        Home h=retrying();
        h.press("换个尺寸重试");
        check(h.trialMemory.used()==518,"old candidate retained");
        h.press("逐档缩小");emit(h,1,1);
        box(h,2).click();h.press("采用 1 张");
        int n=h.encoded;
        h.filtered(false,all(h));
        passed("replaced_retry",h.cr.inserts==2&&h.encoded==n&&h.observed.reused==2&&h.cr.data.get(new Uri(101)).length==1&&
            h.cr.data.get(new Uri(102)).length==3,"first=1 second=3 reused="+h.observed.reused);
        h.onDestroy();
    }
    static void route(boolean pick, boolean newPlan, boolean cache){
        Home h=mix();
        // Source 3 is the only row in the capped scope, with an individual 3-byte target.
        h.beginTrial(0);
        check(cap(h).size()==1&&cap(h).index(0)==2,"fixture");
        String oldKey=h.rehearsal.measuredKey(2);
        h.confirmBatch();h.press("选择「未超标」");
        h.cr.nullQuery=true;h.cr.throwAfterCommit=true;
        h.press("开始另存 1 张");
        check(h.files.awaiting(oldKey)&&h.cr.inserts==1&&h.cr.committed.size()==1&&h.saved.isEmpty(),"uncertain did not happen");
        h.cr.nullQuery=false;h.cr.throwAfterCommit=false;
        if(newPlan){h.index=2;h.options=h.individual.get(new Uri(3));h.apply(plan(1,4),true);}
        h.beginTrial(cache?h.trialMemory.generation():0);
        check(cap(h).size()==1&&cap(h).index(0)==2,"scope changed");
        String nextKey=h.rehearsal.measuredKey(2);
        check((!nextKey.equals(oldKey))==newPlan,"plan mismatch");
        h.confirmBatch();h.press("选择「未超标」");
        if(pick){h.press("挑选另存");h.press("下一步");}
        Button submit=h.find("开始另存 1 张");int reads=h.cr.sourceReads,enc=h.encoded;
        submit.click();
        if(newPlan){
            check(h.files.awaiting(oldKey)&&h.cr.inserts==1&&h.status.value.contains("待核对")&&h.cr.sourceReads==reads,"expected common hold");
        }else{
            check(!h.files.awaiting(oldKey)&&h.cr.inserts==1&&h.saved.containsKey(oldKey)&&h.observed.skipped==1,
                "same-plan readback failed");
        }
        passed("route_picked_"+pick+" changed="+newPlan+" opted="+cache ,h.encoded==enc&&h.cr.committed.size()==1,"added="+(h.cr.inserts-1)
            +" held="+h.files.awaiting(oldKey)+" reencoded="+(h.encoded-enc)+" reused="+h.observed.reused+" committed="+h.cr.committed.size());
        h.onDestroy();
    }
    static void privacy() {
        String[] secrets={"content://example.invalid/private/test.jpg","C:\\synthetic\\sample.jpg",
            "GPS 00.111,00.222","/synthetic/album/private.jpg","系统无法解码照片，请重新选择原片\ncontent://example.invalid"};
        int i=0;
        for(String secret:secrets){
            String raw=Home.reason(new IllegalArgumentException(secret));
            String receipt=Home.reason(new Storage.Uncertain(new Storage.Receipt(new Uri(44),secret,new byte[32])));
            passed("no_raw_details_"+(++i),raw.equals("无法处理这张照片，请重新选择")&&receipt.contains("该副本")&&
                !receipt.contains(secret)&&!Home.reason(new SecurityException(secret)).contains(secret)&&
                !Home.reason(new java.io.IOException(secret)).contains(secret),"redacted");
        }
        String[] safe={"另存结果超过本张上限 1,234 字节，已跳过。请重新试算",
            "按当前画质需 0.999 MB，超出上限。未保存，请提高上限或调整保留项。","原片或设置与试算时不同，已跳过。请重新试算"};
        for(String hint:safe)check(Home.reason(new IllegalArgumentException(hint)).equals(hint),"lost diagnostic");
        String name="Luma_1234567890123_12ab34.jpg";
        passed("app_hints",Home.reason(new Storage.Uncertain(new Storage.Receipt(new Uri(44),name,new byte[32]))).contains(name)&&
            Home.reason(new java.io.InterruptedIOException()).contains("文件读写失败"),"preserved");
    }
    static void freshConsent(){
        Home h=mix();
        CheckBox keep=confirm(h);keep.click();h.onPause();h.onResume();
        check(!keep.isChecked(),"stale checkbox");
        keep.click();h.neutral.run(null,null);
        passed("explicit_new_consent",h.trialMemory.ticket()!=0&&h.trialMemory.used()==777&&h.cr.inserts==0,"fresh cache");
        h.onDestroy();
    }
    static void directHold(){
        Home h=new Home();h.common=h.options=plan(0,4);
        String old=leavePending(h,h.cr.first,2);
        h.beginTrial(h.trialMemory.generation());
        int before=h.cr.sourceReads;
        h.filtered(true,cap(h));
        passed("filtered_direct_hold",h.files.awaiting(old)&&h.cr.inserts==1&&h.cr.sourceReads==before&&
            h.prefs.writes==0&&h.status.value.contains("待核对"),"no new read or output");
        h.onDestroy();
    }
    public static void main(String[] args) {
        for(boolean b:new boolean[]{true,false}){
            pending(true,b);pending(false,b);
            staleOpts(b);staleBadge(b);pausedClick(b);diagnostic(b);
        }
        cut("source-hash");cut("pending-hash");keptSubset();rejectedCandidate();
        for(boolean pick:new boolean[]{false,true})for(boolean changed:new boolean[]{false,true})for(boolean cache:new boolean[]{false,true})
            route(pick,changed,cache);
        privacy();freshConsent();directHold();
        if(count!=34)throw new AssertionError("wrong count");
        System.out.println("COMPLETE "+count);
    }
}
