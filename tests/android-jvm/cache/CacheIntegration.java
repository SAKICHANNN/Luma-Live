package studio.luma.live;
import java.util.*;
import static studio.luma.live.BatchSafety44.*;

public final class CacheIntegration {
    static void enabled(Home h){
        h.beginTrial(h.trialMemory.generation());
        check(h.trialMemory.ticket()!=0&&h.trialMemory.used()>0,"no opt-in trial");
        check(h.cr.inserts==0&&h.db.reads==0&&h.db.writes==0&&h.prefs.writes==0,"trial persisted state");
    }
    static Home ready(){
        Home h=mix();enabled(h);
        counts(h,3,1,1,0,0);
        check(h.trialMemory.used()==777,"expected three ready");
        return h;
    }
    static CheckBox confirm(Home h){
        h.confirmAll();
        List<CheckBox> checks=h.confirmControls.children.stream().filter(x->x instanceof CheckBox).map(x->(CheckBox)x).toList();
        check(checks.size()==2,"missing opt-in");
        CheckBox keep=checks.get(1);
        check(!keep.isChecked()&&!keep.saveEnabled&&keep.value.contains("暂存"),"remembered opt-in");
        return keep;
    }
    static void off(Home h){check(h.trialMemory.ticket()==0&&h.trialMemory.used()==0,"old bytes retained");}
    static void absent(Home h){
        check(h.cr.inserts==0&&h.saved.isEmpty()&&h.db.rows.isEmpty(),"persistent mutation");
    }
    static void success(Home h){
        int n=h.encoded,r=h.cr.sourceReads;
        h.badEncoding=true;h.filtered(true,cap(h));
        counts(h,1,0,0,0,1);
        check(h.encoded==n&&h.cr.sourceReads==r+1&&h.observed.reused==1,"encoded or no re-read");
        check(h.trialMemory.used()==518&&h.db.rows.size()==1&&h.cr.events.contains("pending-hash")&&
            h.cr.events.lastIndexOf("prior-hash")>h.cr.events.indexOf("published"),"verification missing");
    }
    static void seed(Home h,boolean journal,boolean matching)throws Exception{
        byte[] data=Arrays.copyOf(h.cr.initial,3);if(!matching)data[2]^=1;
        Uri prior=new Uri(72);h.cr.data.put(prior,data);
        String key=h.rehearsal.measuredKey(2);
        Storage.Receipt receipt=new Storage.Receipt(prior,"prior",Storage.sha(data));
        if(journal){try(SavedCopies saved=new SavedCopies(h)){check(saved.remember(key,receipt),"seed journal");}}
        else h.saved.put(key,receipt);
    }
    static Home retrying(){
        Home h=pair();enabled(h);steps(h);emit(h,2,3,1);
        check(h.trialMemory.used()==1033&&boxes(h).size()==2,"unexpected proposal budget "+h.trialMemory.used());
        return h;
    }
    static void invalidate(Home h,int which) {
        switch(which){
            case 0 -> h.onPause();
            case 1 -> h.onStop();
            case 2 -> h.onDestroy();
            case 3 -> h.onLowMemory();
            case 4 -> h.onTrimMemory(10);
            case 5 -> h.cancel();
            default -> throw new AssertionError();
        }
    }
    public static void main(String[] args){
        test("default_false_even_when_resume_saved",()->{
            Home h=mix();h.prefs.resume=true;confirm(h);h.neutral.run(null,null);
            off(h);absent(h);int n=h.encoded;h.filtered(true,cap(h));counts(h,1,0,0,0,1);
            check(h.encoded==n+1&&h.observed.reused==0,"default cache");
        });
        test("one_time_checkbox_and_normal_save",()->{
            Home h=mix();confirm(h).click();h.neutral.run(null,null);success(h);confirm(h);
        });
        test("checkbox_revoked",()->{
            Home h=mix();CheckBox c=confirm(h);c.click();c.click();h.neutral.run(null,null);off(h);absent(h);
        });
        test("pause_before_optin_commit",()->{
            Home h=mix();confirm(h).click();h.onPause();h.onResume();h.neutral.run(null,null);off(h);absent(h);
        });
        test("source_mutation_same_length",()->{
            Home h=ready();h.cr.data.get(new Uri(3))[0]^=1;int n=h.encoded;
            h.filtered(true,cap(h));absent(h);
            check(h.observed.failed==1&&n==h.encoded&&h.dialogText.contains("原片或设置"),"source not checked");
        });
        test("plan_mutation_before_submit",()->{
            Home h=ready();BatchTrial.Selection s=cap(h);h.individual.get(new Uri(3))[16]^=1;refused(h,s);off(h);absent(h);
        });
        test("corrupt_same_size_cached_image_not_published",()->{
            Home h=ready();h.trialMemory.clear();h.trialMemory.begin(h.trialMemory.generation(),0);
            h.trialMemory.offer(h.trialMemory.ticket(),h.rehearsal,2,new Live(new byte[]{88,77,66}),false);
            int n=h.encoded;h.filtered(true,cap(h));absent(h);
            check(h.observed.failed==1&&n==h.encoded&&h.dialogText.contains("与试算不一致"),"digest gate");
        });
        test("pair_validation_cannot_be_skipped",()->{
            Home h=ready();int n=h.encoded;
            Imaging.inspect=()->{throw new Storage.Notice("injected pair failure");};
            try{h.filtered(false,cap(h));}finally{Imaging.inspect=()->{};}
            absent(h);check(h.observed.failed==1&&n==h.encoded&&h.dialogText.contains("injected pair"),"pair gate");
        });
        test("history_read_error_blocks_hit",()->{
            Home h=ready();h.db.readFailures=2;int n=h.encoded;h.filtered(true,cap(h));absent(h);
            check(h.db.reads==2&&h.observed.failed==1&&n==h.encoded&&h.trialMemory.used()==777,"history unavailable");
        });
        for(boolean journal:List.of(true,false))for(boolean same:List.of(true,false))
            test("existing_copy_journal_"+journal+"_matches_"+same,()->{
                Home h=ready();seed(h,journal,same);int n=h.encoded;
                h.filtered(true,cap(h));
                check(h.cr.inserts==0&&h.encoded==n&&h.trialMemory.used()==777&&
                    (same?h.observed.skipped==1:h.observed.failed==1&&h.dialogText.contains("已有副本")),
                    "prior gate "+h.dialogText);
            });
        test("pending_uncertainty_beats_fresh_cache",()->{
            Home h=ready();h.cr.nullQuery=true;h.cr.throwAfterCommit=true;String key=h.rehearsal.measuredKey(2);
            h.filtered(true,cap(h));check(h.files.awaiting(key)&&h.cr.inserts==1&&h.db.rows.isEmpty(),"missing hold");
            h.beginTrial(h.trialMemory.generation());check(h.trialMemory.used()==777,"retry fixture");
            h.filtered(true,cap(h));check(h.files.awaiting(key)&&h.cr.inserts==1&&h.db.rows.isEmpty()&&h.observed.failed==1,"blind retry");
            h.cr.nullQuery=false;h.filtered(true,cap(h));
            check(!h.files.awaiting(key)&&h.observed.skipped==1&&h.cr.inserts==1&&h.db.rows.size()==1,"reconcile");
        });
        test("postcommit_bad_digest_stops_export",()->{
            Home h=ready();h.cr.badCommitDigest=true;h.filtered(true,all(h));
            check(h.observed.failed==1&&h.observed.rest()==2&&h.cr.inserts==1&&h.cr.deleteCalls==0&&h.saved.isEmpty()&&h.db.rows.isEmpty(),"continued");
        });
        test("clear_after_lookup_before_publish",()->{
            Home h=ready();Imaging.inspect=h::onLowMemory;
            try{h.filtered(true,cap(h));}finally{Imaging.inspect=()->{};}
            off(h);absent(h);check(h.observed.failed==1,"stale token");
        });
        test("trim_at_pending_readback_rolls_back",()->{
            Home h=ready();h.cr.hook=e->{if(e.equals("pending-hash"))h.onTrimMemory(5);};
            h.filtered(true,cap(h));off(h);
            check(h.cr.inserts==1&&h.cr.deletes==1&&h.cr.pending.isEmpty()&&h.cr.committed.isEmpty()&&h.db.rows.isEmpty(),"pending leaked");
        });
        for(int i=0;i<6;i++){
            int which=i;
            test("late_offer_after_"+List.of("pause","stop","destroy","low","trim","cancel").get(i),()->{
                Home h=mix();long[] token={0};
                Imaging.inspect=()->{if(token[0]==0){token[0]=h.trialMemory.ticket();invalidate(h,which);}};
                try{h.beginTrial(h.trialMemory.generation());}finally{Imaging.inspect=()->{};}
                check(token[0]!=0,"invalidation missed");off(h);absent(h);
                h.trialMemory.offer(token[0],null,0,null,false);off(h);
            });
        }
        test("new_selection",()->{
            Home h=ready();Intent i=new Intent(1);i.single=h.cr.first;h.onActivityResult(10,h.RESULT_OK,i);
            off(h);absent(h);check(h.rehearsal==null,"stale trial");
        });
        test("settings_change",()->{
            Home h=ready();h.apply(plan(0,12),false);off(h);absent(h);check(h.rehearsal==null,"stale trial");
        });
        test("retry_partial_only_adopted",()->{
            Home h=retrying();box(h,1).click();h.press("采用 1 张");int n=h.encoded;
            check(cap(h).size()==1&&cap(h).index(0)==1&&h.trialMemory.used()==516,"unselected retry retained "+h.trialMemory.used());
            h.badEncoding=true;h.filtered(true,all(h));
            check(h.observed.finished==2&&h.observed.reused==2&&n==h.encoded&&h.cr.inserts==2,"wrong retry or previous original lost");
        });
        test("retry_cancel_old_action_unusable",()->{
            Home h=retrying();Button old=h.find("采用 2 张");h.press("取消");old.click();off(h);absent(h);
            check(h.individual.isEmpty()&&cap(h).size()==0,"cancelled proposal adopted");
        });
        test("retry_back_drops_proposals",()->{
            Home h=retrying();h.press("换个尺寸重试");absent(h);
            check(h.trialMemory.used()==518&&cap(h).size()==0,"pending leak");
        });
        test("sheet_cancel",()->{
            Home h=ready();h.confirmBatch();h.sheet.onCancel.accept(h.sheet);off(h);absent(h);
        });
        test("fallback_after_manual_clear",()->{
            Home h=ready();h.confirmBatch();h.press("关闭暂存并释放内存");off(h);int n=h.encoded;
            h.filtered(true,cap(h));counts(h,1,0,0,0,1);check(h.encoded==n+1&&h.observed.reused==0,"no fallback");
        });
        for(int available:new int[]{0,259})test("single_reservation_remaining_"+available,()->{
            Home h=mix();
            Trials single=h.trials=new Trials();
            int reserved=single.reserved=BatchTrial.Memory.budget(Runtime.getRuntime().maxMemory())-available;
            h.beginTrial(h.trialMemory.generation());
            check(single.releases==0&&single.reserved==reserved&&h.trialMemory.used()==available,"reserved budget");
            h.filtered(true,cap(h));counts(h,1,0,0,0,1);
            check(single.releases==0&&single.reserved==reserved,"single preview released by save");
        });
        System.out.println("integration "+(runs-failures)+"/"+runs);
        if(failures!=0||runs!=32)throw new AssertionError("integration denominator or failures");
    }
}
