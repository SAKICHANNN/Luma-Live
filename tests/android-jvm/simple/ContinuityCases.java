package studio.luma.live;

import android.os.Bundle;
import android.os.SystemClock;
import android.view.MotionEvent;
import android.net.Uri;
import java.util.*;
import java.lang.reflect.*;
import java.util.concurrent.CountDownLatch;
import static studio.luma.live.SimpleBatch.*;
import static studio.luma.live.SimpleBatch.State.*;
import static studio.luma.live.SimpleCases.*;
import static studio.luma.live.SimplePage.page;

public final class ContinuityCases {
    static Start restore(Start old,Object token,Bundle state){
        Start h=new Start();h.cr=old.cr;h.files=new Storage(h);h.retained=token;
        h.onCreate(state);h.onResume();return h;
    }
    static Start partial(int target){
        Start h=start(null);h.cr.rows.put(B,sample(5000000,2));
        pick(h,A,B);h.drain();h.changeTarget(target);h.drain();
        h.cr.hook=s->{if(s.equals("published"))h.onPause();};
        h.saveCopies();h.drain();h.cr.hook=s->{};h.onResume();
        ok(h.cr.inserts==1&&h.cr.committed.size()==1&&page.shown.count(SAVED)==1&&page.shown.stats().unread==1);
        return h;
    }
    static void advance(Start old,Start next){
        old.drain();next.drain();ok(!page.waiting);
    }
    static void lateReceipt(boolean chain){
        Start old=prepared();old.changeTarget(2*MB);old.drain();
        Start[] current={null},middle={null};
        old.cr.hook=phase->{
            if(!phase.equals("published"))return;
            old.onPause();old.onStop();Bundle b=new Bundle();old.onSaveInstanceState(b);
            Object handoff=old.onRetainNonConfigurationInstance();old.onDestroy();
            Start next=restore(old,handoff,b);
            ok(page.waiting&&next.worker.work.size()==1&&old.saved.isEmpty());
            if(chain){
                next.onPause();next.onStop();Bundle other=new Bundle();next.onSaveInstanceState(other);
                Object second=next.onRetainNonConfigurationInstance();next.onDestroy();middle[0]=next;
                next=restore(old,second,other);ok(page.waiting);
            }
            next.choosePhotos();next.saveCopies();ok(next.asks==0&&next.worker.work.size()==1);
            current[0]=next;
        };
        old.saveCopies();old.drain();old.cr.hook=s->{};
        if(chain)middle[0].drain();
        Start next=current[0];next.drain();
        ok(!page.waiting&&next.saved.size()==1&&next.cr.committed.size()==1&&next.saved==old.saved);
        pick(next,A);next.drain();ok(page.shown.target()==2*MB&&page.shown.count(REMEMBERED)==1);
        next.saveCopies();next.drain();ok(next.cr.inserts==1);
    }
    static void history(){
        for(int mb:new int[]{2,4}){
            test("cross_target_reselect_after_back_"+mb,()->{
                Start h=prepared();h.changeTarget(mb*MB);h.drain();h.cr.noQuery=true;
                h.saveCopies();h.drain();ok(page.shown.count(UNCERTAIN)==1);
                h.cr.noQuery=false;h.onBackPressed();ok(page.shown==null);
                h.cr.rows.put(B,sample(5000000,2));pick(h,A,B);h.drain();
                ok(h.cr.inserts==1&&page.shown.target()==3*MB&&page.shown.count(REMEMBERED)==1&&page.shown.count(READY)==1);
                ok(!h.files.hasPending()&&h.saved.size()==1);
                h.saveCopies();h.drain();ok(h.cr.committed.size()==2&&h.cr.rows.get(new Uri(1002))[1]==2);
            });
        }
        test("all_pending_plans_must_be_confirmed",()->{
            Model m=new Model();
            String x=seed(m.files,m.cr,m.saved,2*MB,true),y=seed(m.files,m.cr,m.saved,4*MB,true);
            SimpleFiles f=m.scan(3*MB,A);
            ok(f.batch.count(REMEMBERED)==1&&m.saved.containsKey(x)&&m.saved.containsKey(y));
            ok(!m.files.hasPending()&&m.cr.inserts==2&&Harness.calls==0);
        });
        test("one_bad_pending_digest_blocks_entire_range",()->{
            Model m=new Model();String x=seed(m.files,m.cr,m.saved,2*MB,true),y=seed(m.files,m.cr,m.saved,4*MB,true);
            m.cr.rows.get(new Uri(1001))[25]++;m.cr.rows.put(B,sample(5000000,2));
            SimpleFiles f=m.scan(3*MB,A,B);
            ok(f.batch.count(CHECK)==1&&f.batch.count(READY)==1&&m.files.awaiting(x)&&!m.files.awaiting(y)&&m.saved.containsKey(y));
            expect(IllegalStateException.class,()->save(f));ok(m.cr.inserts==2&&Harness.calls==0);
        });
        test("pending_after_scan_recovered_before_save",()->{
            Model m=new Model();SimpleFiles f=m.scan(3*MB,A);
            String key=seed(m.files,m.cr,m.saved,2*MB,true);save(f);
            ok(f.batch.count(REMEMBERED)==1&&m.saved.containsKey(key)&&!m.files.awaiting(key)&&m.cr.inserts==1&&Harness.calls==0);
        });
        test("unconfirmed_recheck_never_publishes",()->{
            Start h=prepared();h.cr.noQuery=true;h.saveCopies();h.drain();
            SimpleFiles prior=h.inspected();h.reviewRemaining(prior);h.drain();
            ok(page.shown.count(CHECK)==1&&h.files.hasPending());h.saveCopies();h.drain();
            ok(h.cr.inserts==1&&h.cr.deletes==0);
            h.cr.noQuery=false;h.reviewRemaining(h.inspected());h.drain();
            ok(page.shown.count(REMEMBERED)==1&&h.cr.inserts==1&&!h.files.hasPending());
        });
        test("retry_keeps_unrelated_pending",()->{
            Model m=new Model();String x=seed(m.files,m.cr,m.saved,2*MB,true);
            m.cr.rows.put(B,sample(4*MB,2));m.cr.rows.put(A,sample(4*MB,2));
            String y=seed(m.files,m.cr,m.saved,4*MB,true);
            ok(m.scan(3*MB,B).batch.count(REMEMBERED)==1);
            ok(m.files.awaiting(x)&&!m.files.awaiting(y)&&m.cr.inserts==2);
        });
    }
    static void selection(){
        for(int mb:new int[]{2,3,4}){
            test("remaining_read_only_target_"+mb,()->{
                Start h=partial(mb*MB);SimpleFiles before=h.inspected();int enc=Harness.calls;
                ok(h.reviewCandidate(before.batch)==before);
                h.reviewRemaining(before);h.reviewRemaining(before);h.drain();
                ok(h.inspected()!=before&&page.shown.count(READY)==1&&page.shown.requested==1&&page.shown.target()==mb*MB);
                ok(h.selected()!=null&&B.equals(h.inspected().original(h.selected()))&&h.cr.inserts==1&&Harness.calls==enc);
                ok(page.msg.contains("1 张")&&page.msg.contains("核对")&&!page.shown.started());
                h.reviewRemaining(before);h.discard(before);ok(h.inspected()!=null);
                h.saveCopies();h.drain();
                ok(h.cr.committed.size()==2&&h.cr.rows.get(new Uri(1001))[1]==1&&h.cr.rows.get(new Uri(1002))[1]==2);
            });
        }
        for(boolean sameSize:new boolean[]{true,false}){
            test("recheck_rejects_replaced_original_"+sameSize,()->{
                Start h=partial(2*MB);h.cr.rows.put(B,sample(sameSize?5000000:5000001,7));
                h.reviewRemaining(h.inspected());h.drain();
                ok(page.shown.count(CHANGED)==1&&page.shown.count(READY)==0);
                h.saveCopies();h.drain();ok(h.cr.inserts==1);
            });
        }
        test("recheck_after_mode_change_preserves_source_binding",()->{
            Start h=partial(3*MB);h.reviewRemaining(h.inspected());h.drain();
            h.enterProfessional(false);ok(page.hidden);h.cr.rows.get(B)[7]++;
            h.onBackPressed();h.drain();ok(page.shown.count(CHANGED)==1);
            h.saveCopies();h.drain();ok(h.cr.inserts==1);
        });
        test("source_swapped_after_recheck_refused_at_submit",()->{
            Start h=partial(3*MB);h.reviewRemaining(h.inspected());h.drain();
            h.cr.rows.get(B)[20]++;h.saveCopies();h.drain();
            ok(page.shown.count(CHANGED)==1&&h.cr.inserts==1);
        });
        test("exclude_previously_unread_unverified_and_duplicate",()->{
            Start h=start(null);h.cr.rows.put(B,sample(5000000,2));pick(h,A,A,C,B);h.drain();
            h.cr.hook=s->{if(s.equals("published"))h.onPause();};h.saveCopies();h.drain();h.onResume();
            h.cr.hook=s->{};h.cr.rows.put(C,sample(5000000,3));
            h.reviewRemaining(h.inspected());h.drain();ok(page.shown.requested==1&&B.equals(h.inspected().original(h.selected())));
            ok(h.cr.inserts==1);
        });
        test("save_failure_rechecks_without_rewriting",()->{
            Start h=prepared();h.cr.denyCommit=true;h.saveCopies();h.drain();
            ok(h.cr.pending.isEmpty()&&h.cr.committed.isEmpty()&&page.shown.count(STORAGE)==1);
            h.cr.denyCommit=false;h.reviewRemaining(h.inspected());h.drain();
            ok(page.shown.count(READY)==1&&h.cr.inserts==1&&h.cr.committed.isEmpty());
            h.saveCopies();h.drain();ok(h.cr.inserts==2&&h.cr.committed.size()==1);
        });
    }

    static void recreation(){
        test("late_commit_one_recreation",()->lateReceipt(false));
        test("late_commit_two_recreations",()->lateReceipt(true));
        test("partial_retry_recreated_no_duplicate",()->{
            Start old=partial(4*MB);old.onPause();old.onStop();
            Bundle b=new Bundle();old.onSaveInstanceState(b);Object token=old.onRetainNonConfigurationInstance();old.onDestroy();
            Start h=restore(old,token,b);advance(old,h);
            pick(h,A,B);h.drain();ok(page.shown.target()==4*MB&&page.shown.count(REMEMBERED)==1&&page.shown.count(READY)==1);
            h.saveCopies();h.drain();ok(h.cr.inserts==2&&h.cr.rows.get(new Uri(1002))[1]==2);
        });
        test("retained_pending_receipt_blocks_then_verifies",()->{
            Start old=prepared();old.changeTarget(2*MB);old.drain();old.cr.noQuery=true;old.saveCopies();old.drain();
            old.onPause();Bundle b=new Bundle();old.onSaveInstanceState(b);
            Object token=old.onRetainNonConfigurationInstance();old.onDestroy();old.drain();
            Start h=restore(old,token,b);ok(h.files.hasPending()&&!page.waiting);
            pick(h,A);h.drain();ok(page.shown.count(CHECK)==1&&page.shown.target()==2*MB);h.saveCopies();h.drain();
            h.cr.noQuery=false;h.reviewRemaining(h.inspected());h.drain();
            ok(h.cr.inserts==1&&page.shown.count(REMEMBERED)==1);
        });
        test("process_loss_warns_before_selection_and_save",()->{
            Start old=partial(2*MB);Bundle b=new Bundle();old.onSaveInstanceState(b);old.onDestroy();
            Start h=restore(old,null,b);ok(page.msg.contains("上次可能")&&page.msg.contains("核对")&&h.cr.inserts==1);
            ok(h.saved.isEmpty()&&!h.files.hasPending());
            pick(h,A,B);h.drain();ok(page.shown.target()==2*MB&&page.msg.contains("核对")&&h.cr.inserts==1);
            Bundle next=new Bundle();h.onSaveInstanceState(next);ok(next.getBoolean("simplePrior",false));
        });
        test("bundle_scalars_no_inputs_or_photos",()->{
            Start old=partial(4*MB);Bundle b=new Bundle();old.onSaveInstanceState(b);
            ok(b.size()<=4&&b.getInt("simpleTarget",0)==4*MB&&b.values().stream().allMatch(x->x instanceof Integer||x instanceof Boolean));
            Object retained=old.onRetainNonConfigurationInstance();old.onDestroy();old.drain();
            ok(Modifier.isStatic(retained.getClass().getModifiers()));
            for(Field field:retained.getClass().getDeclaredFields()){
                Class<?> t=field.getType();ok(t==Storage.class||t==Map.class||t==CountDownLatch.class||t==boolean.class||t==int.class);
                if(t==Map.class){
                    field.setAccessible(true);Map<?,?> values=(Map<?,?>)field.get(retained);
                    ok(values.size()==1);
                    for(Object value:values.values())ok(value instanceof Storage.Receipt r&&old.cr.committed.contains(r.uri));
                }
            }
        });
        test("invalid_target_after_recreation_uses_default",()->{
            Bundle b=new Bundle();b.putInt("simpleTarget",Integer.MAX_VALUE);
            Start h=start(b);pick(h,A);h.drain();ok(page.shown.target()==3*MB&&h.cr.inserts==0);
        });
        test("retirement_invalidates_queued_screen_callback",()->{
            Start old=prepared();long ticket=old.surface;ok(old.accepts(ticket));
            old.onRetainNonConfigurationInstance();old.saveCopies();old.drain();
            ok(!old.accepts(ticket)&&old.cr.inserts==0);
        });
    }
    static void noActivityCapture(Runnable task){
        ok(task!=null);
        for(Field f:task.getClass().getDeclaredFields()){
            Class<?> type=f.getType();
            ok(!Home.class.isAssignableFrom(type)&&type!=SimplePage.class&&type!=Live.class&&type!=byte[].class);
        }
    }
    static void controls(){
        test("slow_tasks_do_not_capture_activity_or_input_bytes",()->{
            Start h=start(null);pick(h,A);
            noActivityCapture(h.worker.work.peekFirst());
            h.worker.next();
            for(Runnable callback:h.main.work)noActivityCapture(callback);
            while(!h.main.work.isEmpty())h.main.next();
            noActivityCapture(h.worker.work.peekFirst());h.drain();
            h.saveCopies();noActivityCapture(h.worker.work.peekFirst());h.onDestroy();h.drain();
            ok(h.cr.inserts==0);
        });
        test("back_confirm_keeps_index_target_then_discard",()->{
            Start h=start(null);h.cr.rows.put(B,sample(5*MB,2));pick(h,A,B);h.drain();
            h.changeTarget(2*MB);h.nextPhoto(1);h.drain();h.onBackPressed();
            ok(page.discard==h.inspected()&&page.shown.target()==2*MB&&h.selected().index==1&&h.asks==1);
            h.discard(page.discard);ok(h.inspected()==null&&page.shown==null&&h.cr.inserts==0);
        });
        test("back_success_returns_home_without_prompt",()->{
            Start h=prepared();h.saveCopies();h.drain();h.onBackPressed();
            ok(h.inspected()==null&&page.discard==null&&h.cr.inserts==1);
        });
        test("back_without_eligible_selections_returns_home",()->{
            Start h=start(null);pick(h,B,C);h.drain();h.onBackPressed();
            ok(h.inspected()==null&&page.discard==null&&h.cr.inserts==0);
        });
        test("all_read_failures_name_the_problem",()->{
            Start h=start(null);pick(h,B,C);h.drain();
            ok(page.title().contains("没有读到")&&page.reason().contains("重新选择")&&page.shown.count(READ)==2);
        });
        test("small_files_and_unsupported_labels_unchanged",()->{
            Start h=start(null);h.cr.rows.put(B,sample(4096,2));h.cr.rows.put(C,new byte[600]);
            pick(h,B);h.drain();ok(page.title().contains("够小"));
            pick(h,C);h.drain();ok(page.title().contains("支持"));
        });
        test("double_tap_save_and_fast_completion_screen",()->{
            Start h=prepared();long ticket=h.surface;SystemClock.now=10000;
            h.saveCopies();ok(!h.accepts(ticket)&&h.dispatchTouchEvent(new MotionEvent(10100)));
            h.drain();ok(h.dispatchTouchEvent(new MotionEvent(10300)));
            // A delayed up event must keep the initial down time.
            SystemClock.now=11000;ok(h.dispatchTouchEvent(new MotionEvent(10400)));
            ok(!h.dispatchTouchEvent(new MotionEvent(10500))&&h.touches==1&&h.cr.inserts==1);
        });
        test("double_tap_review_cannot_land_on_save",()->{
            Start h=partial(3*MB);SystemClock.now=20000;h.reviewRemaining(h.inspected());h.drain();
            ok(h.dispatchTouchEvent(new MotionEvent(20100))&&h.dispatchTouchEvent(new MotionEvent(20449)));
            ok(!h.dispatchTouchEvent(new MotionEvent(20450))&&h.cr.inserts==1&&page.shown.count(READY)==1);
        });
        test("double_tap_guard_does_not_block_user_back",()->{
            Start h=prepared();h.saveCopies();h.onBackPressed();h.drain();
            ok(h.cr.inserts==0&&h.touches==0);
        });
    }
    public static void main(String[] args){
        history();selection();recreation();controls();
        java.lang.System.out.println("COMPLETE "+(n-bad)+"/"+n);
        if(bad>0)java.lang.System.exit(1);
    }
}
