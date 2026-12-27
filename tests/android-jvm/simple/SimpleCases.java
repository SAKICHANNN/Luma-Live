package studio.luma.live;
import android.content.*;
import android.net.Uri;
import android.os.Bundle;
import java.io.*;
import java.util.*;
import static studio.luma.live.SimpleBatch.*;
import static studio.luma.live.SimpleBatch.State.*;
import static studio.luma.live.SimplePage.page;

public final class SimpleCases {
    interface Action {void run()throws Exception;}
    static int n,bad;
    static void ok(boolean yes){if(!yes)throw new AssertionError();}
    static void test(String label,Action run){
        Harness.reset();n++;
        try{run.run();java.lang.System.out.println("PASS "+label);}
        catch(Throwable ex){
            bad++;
            java.lang.System.out.println("FAIL "+label+" "+ex.getClass().getSimpleName()+" line "+Arrays.stream(ex.getStackTrace()).filter(x->x.getClassName().equals("studio.luma.live.SimpleCases")&&!x.getMethodName().equals("ok")).findFirst().orElse(ex.getStackTrace()[0]).getLineNumber());
        }
    }
    static void expect(Class<? extends Throwable> type,Action run)throws Exception{
        try{run.run();}catch(Throwable ex){if(type.isInstance(ex))return;throw ex;}
        throw new AssertionError();
    }
    static byte[] sample(int bytes,int id){
        byte[] data=new byte[bytes];data[0]=42;data[1]=(byte)id;return data;
    }
    static final Uri A=new Uri(1),B=new Uri(2),C=new Uri(3),D=new Uri(4);
    static final SimpleFiles.Progress noop=(a,b,c)->{};
    static final class Model extends Context {
        final Storage files=new Storage(this);
        Map<String,Storage.Receipt> saved=new HashMap<>();
        Model(){cr.rows.put(A,sample(4000001,1));}
        SimpleFiles scan(int target,Uri... inputs){
            SimpleFiles f=new SimpleFiles(files,saved,List.of(inputs),target);
            f.scan(new SimpleFiles.Stop(),noop);return f;
        }
    }
    static void save(SimpleFiles f){f.save(new SimpleFiles.Stop(),noop);}
    static Start start(Bundle bundle){
        Start h=new Start();h.onCreate(bundle);h.onResume();h.cr.rows.put(A,sample(4000001,1));return h;
    }
    static void pick(Start h,Uri... uris){
        h.choosePhotos();Intent result=new Intent("result");result.clip=new ClipData(uris);
        h.onActivityResult(h.requestCode,Home.RESULT_OK,result);
    }
    static Start prepared(){
        Start h=start(null);pick(h,A);h.drain();ok(page.shown.count(READY)==1);return h;
    }
    static void probes(){
        test("no_interruption_notice_after_completed_save",()->{
            Start h=prepared();h.saveCopies();h.drain();ok(page.shown.count(SAVED)==1);
            Bundle state=new Bundle();h.onSaveInstanceState(state);h.onDestroy();
            start(state);java.lang.System.out.println("OBS saved="+h.cr.committed.size()+" savedFlag="+state.getBoolean("simpleSaving",false)+" notice="+!page.msg.isEmpty());ok(!state.getBoolean("simpleSaving",false)&&!page.msg.contains("中断")&&page.msg.contains("核对"));
        });
        test("source_changed_while_writing_must_not_publish",()->{
            Model m=new Model();SimpleFiles f=m.scan(3*MB,A);
            m.cr.hook=s->{if(s.equals("written"))m.cr.rows.get(A)[10]++;};
            save(f);java.lang.System.out.println("OBS source_edited="+(m.cr.rows.get(A)[10]!=0)+" inserts="+m.cr.inserts+" published="+m.cr.committed.size()+" rollback="+m.cr.deletes+" row="+f.batch.items.get(0).state);ok(m.cr.committed.isEmpty()&&m.cr.pending.isEmpty()&&f.batch.count(CHANGED)==1);
        });
        test("oom_after_verified_publish_must_not_enable_duplicate",()->{
            Model m=new Model();m.saved=new HashMap<>(){
                boolean once=true;
                public Storage.Receipt put(String key,Storage.Receipt value){
                    if(once){once=false;throw new OutOfMemoryError();}
                    return super.put(key,value);
                }
            };
            SimpleFiles first=m.scan(3*MB,A);save(first);
            ok(m.cr.committed.size()==1);
            SimpleFiles next=m.scan(3*MB,A);
            java.lang.System.out.println("OBS initial="+first.batch.items.get(0).state+" reselected="+next.batch.items.get(0).state+" receipt_count="+m.saved.size());
            if(next.batch.count(READY)>0)save(next);
            java.lang.System.out.println("OBS published_after_reselection="+m.cr.committed.size());
            ok(m.cr.inserts==1&&m.cr.committed.size()==1&&(next.batch.count(REMEMBERED)+next.batch.count(CHECK)==1));
        });
    }
    static void ledger(){
        for(int mb=2;mb<=4;mb++){
            final int bytes=mb*MB;
            test("boundary_and_default_plan_"+mb,()->{
                SimpleBatch b=new SimpleBatch(4,bytes);
                byte[] digest=Storage.sha(new byte[]{1});
                Item first=b.add(bytes+1,digest);digest[0]^=5;
                ok(first.same(bytes+1,Storage.sha(new byte[]{1}))&&!first.same(bytes,digest));
                b.add(bytes,Storage.sha(new byte[]{2}));b.add(bytes-1,Storage.sha(new byte[]{3}));
                b.add(bytes+1,Storage.sha(new byte[]{1}));
                int[] plan=b.plan(),expected=Codec.defaults();expected[Codec.TARGET]=bytes;
                ok(Arrays.equals(plan,expected)&&plan[Codec.MODE]==0&&plan[Codec.EDGE]==0);
                plan[0]=-1;ok(b.plan()[0]==bytes);
                Totals t=b.stats();
                ok(b.complete()&&!b.started()&&b.count(SMALL)==2&&b.count(SAME)==1&&t.ready==1&&t.skipped==3);
                ok(t.before==bytes+1&&t.after==bytes&&t.unread==0&&t.detailCount()==3);
            });
            test("verified_save_and_readback_"+mb,()->{
                Model m=new Model();byte[] prior=m.cr.rows.get(A).clone();
                SimpleFiles f=m.scan(bytes,A);
                List<Integer> progress=new ArrayList<>();
                f.save(new SimpleFiles.Stop(),(i,n,p)->{ok(i==1&&n==1);progress.add(p);});
                ok(progress.get(0)==0&&progress.get(progress.size()-1)==100&&progress.size()>3);
                for(int j=1;j<progress.size();j++)ok(progress.get(j)>progress.get(j-1));
                Totals t=f.batch.stats();
                ok(t.saved==1&&t.after==bytes&&t.before==prior.length&&t.detailCount()==0&&Harness.last[0]==bytes);
                ok(m.cr.inserts==1&&m.cr.committed.size()==1&&m.cr.pending.isEmpty()&&m.cr.deletes==0&&m.saved.size()==1);
                Item i=f.batch.items.get(0);
                ok(Arrays.equals(f.open(i,false).data,prior)&&Arrays.equals(f.open(i,true).data,Arrays.copyOf(prior,bytes)));
                ok(m.cr.events.indexOf("source-hash")<m.cr.events.indexOf("insert")&&m.cr.events.indexOf("pending-hash")<m.cr.events.indexOf("commit")&&
                    m.cr.events.indexOf("copy-hash")>m.cr.events.indexOf("published"));
            });
            test("screen_target_then_submit_"+mb,()->{
                Start h=prepared();h.changeTarget(bytes);h.drain();ok(page.shown.target()==bytes);
                h.saveCopies();h.saveCopies();h.changeTarget(2*MB);h.drain();
                ok(page.output&&page.shown.stats().after==bytes&&page.shown.target()==bytes&&h.cr.inserts==1&&Harness.calls==1);
                h.saveCopies();h.changeTarget(4*MB);h.drain();ok(h.cr.inserts==1&&page.shown.target()==bytes);
            });
        }
        test("reject_unsupported_target",()->{
            for(int bad:new int[]{0,1000000,2000001,4500000,Integer.MAX_VALUE})
                expect(IllegalArgumentException.class,()->new SimpleBatch(1,bad));
            expect(IllegalArgumentException.class,()->new SimpleBatch(0,2*MB));
        });
        test("ledger_preconditions_and_frozen_target",()->{
            SimpleBatch b=new SimpleBatch(2,3*MB);
            expect(IllegalArgumentException.class,()->b.add(1,new byte[4]));
            expect(IllegalArgumentException.class,()->b.rejected(READY));
            b.add(4*MB,new byte[32]);expect(IllegalStateException.class,b::begin);
            b.rejected(READ);b.begin();ok(b.started()&&b.stats().unread==1);
            expect(IllegalStateException.class,b::begin);expect(IllegalArgumentException.class,()->b.target(4*MB));
            expect(IllegalStateException.class,()->b.rejected(READ));
            Item i=b.items.get(0);
            expect(IllegalStateException.class,()->i.saved(0));expect(IllegalStateException.class,()->i.saved(4*MB));
            i.saved(2*MB);expect(IllegalStateException.class,()->i.saved(MB));
            ok(b.stats().smaller()==50&&b.stats().detailCount()==1);
        });
        test("reclassify_without_reread_or_reviving_duplicates",()->{
            Model m=new Model();m.cr.rows.put(A,sample(3000000,1));m.cr.rows.put(B,m.cr.rows.get(A).clone());
            SimpleFiles f=m.scan(4*MB,A,B,C);int reads=m.cr.reads;
            f.batch.target(2*MB);ok(f.batch.count(READY)==1&&f.batch.count(SAME)==1&&f.batch.count(READ)==1);
            f.batch.target(3*MB);ok(f.batch.count(SMALL)==1&&f.batch.count(SAME)==1&&f.batch.count(READY)==0);
            expect(IllegalStateException.class,()->save(f));ok(m.cr.reads==reads&&m.cr.inserts==0);
        });
        test("mixed_duplicate_unsupported_small_large_read_error",()->{
            Model m=new Model();Uri large=new Uri(5),small=new Uri(6);
            m.cr.rows.put(B,m.cr.rows.get(A).clone());m.cr.rows.put(C,new byte[32]);
            m.cr.rows.put(large,new byte[1]);m.cr.sizes.put(large,80000001L);m.cr.rows.put(small,sample(3*MB,6));
            SimpleFiles f=m.scan(3*MB,A,B,A,C,D,large,small);
            State[] expected={READY,SAME,SAME,OTHER,READ,LARGE,SMALL};
            for(int i=0;i<expected.length;i++)ok(f.batch.items.get(i).index==i&&f.batch.items.get(i).state==expected[i]);
            save(f);Totals t=f.batch.stats();ok(t.saved==1&&t.errors==2&&t.skipped==4&&t.detailCount()==6&&t.unread==0);
            ok(m.cr.inserts==1&&Harness.calls==1&&m.cr.rows.get(A)[1]==1);
        });
        test("unknown_length_and_short_read",()->{
            Model m=new Model();m.cr.sizes.put(A,-1L);
            m.cr.rows.put(B,sample(300,2));m.cr.sizes.put(B,301L);
            m.cr.rows.put(C,sample(300,3));m.cr.sizes.put(C,299L);
            SimpleFiles f=m.scan(3*MB,A,B,C);
            ok(f.batch.count(READY)==1&&f.batch.count(READ)==2&&m.cr.inserts==0);
        });
        test("accounting_over_two_gigabytes",()->{
            SimpleBatch b=new SimpleBatch(1000,4*MB);
            for(int i=0;i<1000;i++)b.add(80000000,Storage.sha(new byte[]{(byte)i,(byte)(i>>8)}));
            ok(b.stats().before==80000000000L&&b.stats().after==4000000000L&&b.stats().smaller()==95);
        });
        test("empty_selection_cannot_export",()->{
            Model m=new Model();m.cr.rows.put(B,sample(9000,2));
            SimpleFiles f=m.scan(3*MB,B,B,C);ok(f.batch.count(SMALL)==1&&f.batch.count(SAME)==1&&f.batch.count(READ)==1);
            expect(IllegalStateException.class,()->save(f));ok(m.cr.inserts==0);
            expect(IllegalStateException.class,()->f.scan(new SimpleFiles.Stop(),noop));
        });
        test("stop_scan_and_reject_incomplete_export",()->{
            Model m=new Model();SimpleFiles.Stop stop=new SimpleFiles.Stop();
            SimpleFiles f=new SimpleFiles(m.files,m.saved,List.of(A,B),3*MB);
            m.cr.hook=s->{if(s.equals("read"))stop.request();};
            f.scan(stop,noop);ok(f.batch.interrupted&&!f.batch.complete()&&f.batch.stats().unread==2);
            expect(IllegalStateException.class,()->save(f));ok(m.cr.inserts==0);
        });
    }

    static void changes(){
        for(boolean sameLength:new boolean[]{true,false}){
            test("source_changed_before_save_same_length_"+sameLength,()->{
                Model m=new Model();SimpleFiles f=m.scan(3*MB,A);
                m.cr.rows.put(A,sample(sameLength?4000001:4000002,2));
                expect(IOException.class,()->f.open(f.batch.items.get(0),false));
                save(f);ok(f.batch.count(CHANGED)==1&&m.cr.inserts==0&&Harness.calls==0);
            });
        }
        test("source_read_error_before_save",()->{
            Model m=new Model();SimpleFiles f=m.scan(3*MB,A);m.cr.rows.remove(A);save(f);
            ok(f.batch.count(READ)==1&&m.cr.inserts==0);
        });
        test("source_changed_during_encode",()->{
            Model m=new Model();SimpleFiles f=m.scan(3*MB,A);
            Harness.hook=s->{if(s.equals("encode"))m.cr.rows.get(A)[2]++;};
            save(f);ok(f.batch.count(CHANGED)==1&&m.cr.inserts==0);
        });
        test("pending_output_mismatch_rollback",()->{
            Model m=new Model();SimpleFiles f=m.scan(3*MB,A);
            m.cr.hook=s->{if(s.equals("written"))m.cr.rows.get(new Uri(1001))[1]++;};
            save(f);ok(f.batch.count(STORAGE)==1&&m.cr.pending.isEmpty()&&m.cr.committed.isEmpty()&&m.cr.deletes==1&&m.saved.isEmpty());
        });
        test("published_output_mismatch_is_held_not_deleted",()->{
            Model m=new Model();SimpleFiles f=m.scan(3*MB,A);
            m.cr.hook=s->{if(s.equals("published"))m.cr.rows.get(new Uri(1001))[1]++;};
            save(f);ok(f.batch.count(UNCERTAIN)==1&&m.cr.committed.size()==1&&m.cr.deletes==0&&m.saved.isEmpty());
            SimpleFiles next=m.scan(3*MB,A);ok(next.batch.count(CHECK)==1);
            expect(IllegalStateException.class,()->save(next));ok(m.cr.inserts==1);
        });
        test("previous_copy_swapped_preview_rejected",()->{
            Model m=new Model();SimpleFiles f=m.scan(3*MB,A);Item i=f.batch.items.get(0);
            expect(IOException.class,()->f.open(i,true));save(f);
            m.cr.rows.get(f.copy(i).uri)[3]++;expect(IOException.class,()->f.open(i,true));
            ok(m.cr.inserts==1);
        });
        test("commit_rejected_and_pending_removed",()->{
            Model m=new Model();SimpleFiles f=m.scan(3*MB,A);m.cr.denyCommit=true;save(f);
            ok(f.batch.count(STORAGE)==1&&m.cr.committed.isEmpty()&&m.cr.pending.isEmpty()&&m.cr.deletes==1);
            m.cr.denyCommit=false;SimpleFiles next=m.scan(3*MB,A);ok(next.batch.count(READY)==1);
        });
        test("lost_commit_reply_verified_once",()->{
            Model m=new Model();SimpleFiles f=m.scan(3*MB,A);m.cr.loseReply=true;save(f);
            ok(f.batch.count(SAVED)==1&&m.cr.committed.size()==1&&m.saved.size()==1&&m.cr.deletes==0);
            ok(m.scan(3*MB,A).batch.count(REMEMBERED)==1&&m.cr.inserts==1);
        });
        for(int mode=1;mode<=5;mode++){
            final int badOutput=mode;
            test("result_integrity_gate_"+mode,()->{
                Model m=new Model();SimpleFiles f=m.scan(3*MB,A);Harness.corrupt=badOutput;
                save(f);ok(f.batch.count(FAILED)==1&&m.cr.inserts==0&&m.saved.isEmpty());
            });
        }
        for(int delta=1000001;delta<=1000002;delta++){
            final int offset=delta;
            test("not_smaller_"+offset,()->{
                Model m=new Model();SimpleFiles f=m.scan(3*MB,A);Harness.delta=offset;save(f);
                ok(f.batch.count(NOT_LESS)==1&&f.batch.stats().before==0&&m.cr.inserts==0);
            });
        }
    }
    static String seed(Storage files,ContentResolver cr,Map<String,Storage.Receipt> saved,int target,boolean hold)throws Exception{
        byte[] hash=Storage.sha(cr.rows.get(A));int[] opt=Codec.defaults();opt[0]=target;
        String key=Home.key(hash,opt);cr.noQuery=hold;
        try{
            Storage.Receipt r=files.publish(key,A,hash,new Live(sample(2200000,1)),()->false);
            ok(!hold);saved.put(key,r);
        }catch(Storage.Uncertain e){ok(hold&&files.awaiting(key));}
        finally{cr.noQuery=false;}
        return key;
    }
    static void history(){
        test("blocked_by_other_plan_pending_before_scan",()->{
            Model m=new Model();String key=seed(m.files,m.cr,m.saved,2*MB,true);m.cr.noQuery=true;m.cr.rows.put(B,sample(5*MB,2));
            SimpleFiles f=m.scan(3*MB,A,B);ok(f.batch.stats().check==1&&f.batch.count(READY)==1);
            expect(IllegalStateException.class,()->save(f));ok(m.files.awaiting(key)&&m.cr.inserts==1&&Harness.calls==0);
        });
        test("other_plan_pending_after_scan",()->{
            Model m=new Model();SimpleFiles f=m.scan(3*MB,A);String key=seed(m.files,m.cr,m.saved,2*MB,true);m.cr.noQuery=true;
            save(f);ok(m.files.awaiting(key)&&m.cr.inserts==1&&Harness.calls==0&&f.batch.count(CHECK)==1);
        });
        test("recover_identical_plan_without_new_row",()->{
            Model m=new Model();String key=seed(m.files,m.cr,m.saved,3*MB,true);
            SimpleFiles f=m.scan(3*MB,A);ok(!m.files.awaiting(key)&&m.saved.containsKey(key)&&m.cr.inserts==1);
            ok(f.batch.count(REMEMBERED)==1&&f.open(f.batch.items.get(0),true).data.length==2200000);
        });
        test("unknown_visibility_defers_retry",()->{
            Model m=new Model();String key=seed(m.files,m.cr,m.saved,3*MB,true);m.cr.noQuery=true;
            SimpleFiles f=m.scan(3*MB,A);ok(m.files.awaiting(key)&&f.batch.count(CHECK)==1);
            expect(IllegalStateException.class,()->save(f));ok(m.cr.inserts==1);
        });
        test("known_copy_other_target_at_scan",()->{
            Model m=new Model();seed(m.files,m.cr,m.saved,2*MB,false);SimpleFiles f=m.scan(3*MB,A,A);
            ok(f.batch.count(REMEMBERED)==1&&f.batch.count(SAME)==1&&m.cr.inserts==1);
            f.batch.target(4*MB);ok(f.batch.count(REMEMBERED)==1);
        });
        test("known_copy_other_target_before_submit",()->{
            Model m=new Model();SimpleFiles f=m.scan(3*MB,A);
            seed(m.files,m.cr,m.saved,2*MB,false);save(f);
            ok(f.batch.count(REMEMBERED)==1&&m.cr.inserts==1&&Harness.calls==0);
        });
        test("prior_trashed_copy_blocks_new_output",()->{
            Model m=new Model();String key=seed(m.files,m.cr,m.saved,3*MB,false);m.cr.trash.add(m.saved.get(key).uri);
            SimpleFiles f=m.scan(3*MB,A);ok(f.batch.count(CHECK)==1&&m.cr.inserts==1);
        });
        test("other_source_pending_excluded",()->{
            Model m=new Model();String key=seed(m.files,m.cr,m.saved,2*MB,true);m.cr.rows.put(B,sample(4*MB,2));
            SimpleFiles f=m.scan(3*MB,B);save(f);
            ok(m.files.awaiting(key)&&f.batch.count(SAVED)==1&&m.cr.inserts==2);
        });
        test("professional_pending_rescan_on_return",()->{
            Start h=prepared();h.enterProfessional(false);ok(page.hidden&&h.items.equals(List.of(A)));
            String key=seed(h.files,h.cr,h.saved,2*MB,true);h.cr.noQuery=true;h.brand.click.accept(h.brand);h.drain();
            ok(!page.hidden&&page.shown.count(CHECK)==1&&h.files.awaiting(key));h.saveCopies();h.drain();
            ok(h.cr.inserts==1&&Harness.calls==0);
        });
        test("professional_copy_rescan_on_return",()->{
            Start h=prepared();h.enterProfessional(false);seed(h.files,h.cr,h.saved,2*MB,false);
            h.onBackPressed();h.drain();ok(page.shown.count(REMEMBERED)==1&&page.output);
            h.saveCopies();h.drain();ok(h.cr.inserts==1&&Harness.calls==0);
        });
    }

    static void lifecycle(){
        test("picker_local_read_only_and_no_double_launch",()->{
            Start h=start(null);h.choosePhotos();h.choosePhotos();
            ok(h.asks==1&&h.intent.action.equals(Intent.ACTION_OPEN_DOCUMENT)&&h.intent.type.equals("image/jpeg")&&
                h.intent.flags==Intent.FLAG_GRANT_READ_URI_PERMISSION&&h.intent.extras.get(Intent.EXTRA_ALLOW_MULTIPLE)&&h.intent.extras.get(Intent.EXTRA_LOCAL_ONLY));
            h.onActivityResult(h.requestCode,0,null);h.drain();ok(h.cr.reads==0&&page.shown==null);
        });
        test("picker_delayed_until_resume_no_replayed_result",()->{
            Start h=start(null);h.choosePhotos();h.onPause();
            Intent i=new Intent("result");i.single=A;h.onActivityResult(h.requestCode,Home.RESULT_OK,i);
            h.saveCopies();h.drain();ok(h.cr.reads==0);
            h.onResume();h.onActivityResult(h.requestCode,Home.RESULT_OK,i);h.drain();
            ok(page.progress==1&&page.shown.target()==3*MB&&page.shown.count(READY)==1&&h.cr.inserts==0);
        });
        test("picker_rejects_whole_invalid_input",()->{
            Start h=start(null);pick(h,A,new Uri(2,"file"));h.drain();
            ok(h.cr.reads==0&&page.shown==null&&!page.msg.isEmpty()&&h.cr.inserts==0);
        });
        test("old_picker_result_without_request_is_ignored",()->{
            Start h=start(null);Intent i=new Intent("result");i.single=A;
            h.onActivityResult(60,Home.RESULT_OK,i);h.drain();ok(page.shown==null&&h.cr.reads==0);
        });
        test("picker_notifies_once_after_recreation",()->{
            Start h=start(null);h.choosePhotos();Bundle b=new Bundle();h.onSaveInstanceState(b);h.onDestroy();
            Start now=start(b);Intent i=new Intent("result");i.single=A;
            now.onActivityResult(h.requestCode,Home.RESULT_OK,i);now.onActivityResult(h.requestCode,Home.RESULT_OK,i);now.drain();
            ok(page.progress==1&&page.shown.count(READY)==1&&now.cr.inserts==0);
        });
        test("paused_screen_blocks_submit_until_fresh_click",()->{
            Start h=prepared();h.onPause();h.saveCopies();h.onResume();h.drain();
            ok(h.cr.inserts==0&&page.shown.count(READY)==1);h.saveCopies();h.drain();ok(h.cr.inserts==1);
        });
        test("pause_before_queued_export_never_autoreplays",()->{
            Start h=prepared();h.saveCopies();ok(h.window.awake);
            h.onPause();h.onStop();h.drain();h.onResume();h.drain();ok(h.cr.inserts==0&&Harness.calls==0&&!h.window.awake);
        });
        test("back_while_queued_export_never_autoreplays",()->{
            Start h=prepared();h.saveCopies();h.onBackPressed();h.drain();ok(h.cr.inserts==0&&!h.window.awake);
        });
        test("destroy_before_queued_export",()->{
            Start h=prepared();h.saveCopies();h.onDestroy();h.drain();ok(h.cr.inserts==0&&Harness.calls==0);
        });
        test("worker_and_main_queue_both_reject_repeated_clicks",()->{
            Start h=prepared();h.saveCopies();h.saveCopies();h.worker.next();h.saveCopies();h.drain();h.saveCopies();h.drain();
            ok(h.cr.inserts==1&&h.cr.committed.size()==1&&Harness.calls==1&&page.shown.count(SAVED)==1);
        });
        test("started_batch_cannot_run_twice",()->{
            Model m=new Model();SimpleFiles f=m.scan(3*MB,A);save(f);
            expect(IllegalStateException.class,()->save(f));ok(m.cr.inserts==1&&Harness.calls==1);
        });
        test("stale_movie_callback_cannot_play_after_pause",()->{
            Start h=prepared();h.play();h.worker.next();h.onPause();h.onResume();h.drain();ok(Harness.plays==0);
            h.play();h.drain();ok(Harness.plays==1&&h.cr.inserts==0);
        });
        test("changed_source_cannot_play",()->{
            Start h=prepared();h.cr.rows.get(A)[2]++;h.play();h.drain();
            ok(Harness.plays==0&&page.cannotOpen==1&&h.cr.inserts==0);
        });
        test("switch_preview_ignores_queued_old_bitmap",()->{
            Start h=start(null);h.cr.rows.put(B,sample(4000002,2));pick(h,A,B);h.drain();
            ok(page.bitmap.tag==1);h.nextPhoto(1);h.worker.next();h.nextPhoto(-1);h.drain();
            ok(page.bitmap.tag==1&&h.cr.inserts==0);
        });
        test("transfer_only_unique_supported_originals",()->{
            Start h=start(null);h.cr.rows.put(B,sample(2048,2));h.cr.rows.put(C,new byte[100]);
            pick(h,A,B,C,A,D);h.drain();h.enterProfessional(false);
            ok(h.items.equals(List.of(A,B))&&h.cr.inserts==0&&page.hidden);
        });
        test("check_state_restores_notice_without_photo_or_path",()->{
            Start h=prepared();h.cr.noQuery=true;h.saveCopies();h.drain();ok(page.shown.count(UNCERTAIN)==1);
            Bundle b=new Bundle();h.onSaveInstanceState(b);h.onDestroy();Start fresh=start(b);
            ok(b.getBoolean("simpleSaving",false)&&!page.msg.isEmpty()&&page.shown==null&&fresh.cr.reads==0);
            ok(b.keySet().stream().allMatch(x->x.equals("simpleSaving")||x.equals("simplePicking")));
        });
        test("saving_state_restores_notice_without_replay",()->{
            Start h=prepared();h.saveCopies();Bundle b=new Bundle();h.onSaveInstanceState(b);h.onDestroy();h.drain();
            Start fresh=start(b);fresh.drain();ok(!page.msg.isEmpty()&&fresh.cr.inserts==0&&fresh.cr.reads==0&&h.cr.inserts==0);
        });
        for(String phase:new String[]{"read","link","encode","pair","source-hash","insert","open-write","chunk","written","pending-hash",
                "second-source","commit","published","query","copy-hash"}){
            test("pause_at_"+phase,()->{
                Start h=start(null);h.cr.rows.put(B,sample(4*MB,2));pick(h,A,B);h.drain();
                boolean[] hit={false};int[] pass={0};
                h.cr.hook=Harness.hook=s->{
                    if(s.equals("source-hash")&&++pass[0]==2)s="second-source";
                    if(!hit[0]&&s.equals(phase)){hit[0]=true;h.onPause();}
                };
                h.saveCopies();h.drain();ok(hit[0]);h.onResume();h.drain();
                boolean after=List.of("commit","published","query","copy-hash").contains(phase);
                boolean pending=List.of("insert","open-write","chunk","written","pending-hash","second-source").contains(phase);
                int n=after?1:0;
                ok(h.cr.inserts==(pending?1:n)&&h.cr.deletes==(pending?1:0)&&h.cr.pending.isEmpty());
                ok(h.cr.committed.size()==n&&h.saved.size()==n&&page.shown.count(SAVED)==n&&page.shown.stats().unread==2-n);
                ok(!h.window.awake&&h.cr.rows.get(A)[1]==1&&h.cr.rows.get(B)[1]==2);
                h.saveCopies();h.drain();ok(h.cr.committed.size()==n&&h.cr.pending.isEmpty());
            });
        }
    }

    static final String PRIVATE="content://example.invalid/input/test.jpg\n/fictional/pic.jpg GPS 00.012,00.123";
    static void safe(String msg){
        ok(!msg.contains("example.invalid")&&!msg.contains("/fictional")&&!msg.contains("GPS")&&!msg.contains("00.123"));
    }
    static void failures(){
        test("oom_while_scanning_stops_before_next",()->{
            Model m=new Model();m.cr.rows.put(B,sample(5*MB,2));
            Harness.hook=s->{if(s.equals("preview"))throw new OutOfMemoryError(PRIVATE);};
            SimpleFiles f=m.scan(3*MB,A,B);
            ok(f.batch.interrupted&&f.batch.stats().unread==1&&f.batch.count(BUSY)==1&&m.cr.reads==1);
            expect(IllegalStateException.class,()->save(f));ok(m.cr.inserts==0);safe(BUSY.hint);
        });
        for(String at:new String[]{"read","encode","pair"}){
            test("oom_before_output_"+at,()->{
                Start h=prepared();h.cr.hook=Harness.hook=s->{if(s.equals(at))throw new OutOfMemoryError(PRIVATE);};
                h.saveCopies();h.drain();ok(h.cr.inserts==0&&page.shown.count(BUSY)==1&&!h.window.awake);safe(page.msg);
            });
        }
        test("oom_pending_rolls_back_without_visible_output",()->{
            Model m=new Model();SimpleFiles f=m.scan(3*MB,A);
            m.cr.hook=s->{if(s.equals("chunk"))throw new OutOfMemoryError(PRIVATE);};
            save(f);ok(m.cr.inserts==1&&m.cr.deletes==1&&m.cr.pending.isEmpty()&&m.cr.committed.isEmpty()&&m.saved.isEmpty()&&f.batch.count(SAVED)==0);
        });
        for(String at:new String[]{"published","query","copy-hash"}){
            test("oom_after_commit_no_auto_rewrite_"+at,()->{
                Model m=new Model();SimpleFiles f=m.scan(3*MB,A);
                m.cr.hook=s->{if(s.equals(at))throw new OutOfMemoryError(PRIVATE);};save(f);
                ok(f.batch.count(UNCERTAIN)==1&&m.cr.inserts==1&&m.cr.deletes==0&&m.cr.committed.size()==1);
                m.cr.hook=s->{};
                SimpleFiles recover=m.scan(3*MB,A);ok(recover.batch.count(REMEMBERED)==1&&m.cr.inserts==1&&m.saved.size()==1);
            });
        }
        test("linkage_failure_stops_remaining_without_leaking",()->{
            Model m=new Model();m.cr.rows.put(B,sample(4200000,2));SimpleFiles f=m.scan(3*MB,A,B);
            Harness.hook=s->{if(s.equals("link"))throw new UnsatisfiedLinkError(PRIVATE);};save(f);
            ok(f.batch.count(ENCODER)==1&&f.batch.stats().unread==1&&m.cr.inserts==0);safe(ENCODER.hint);
        });
        for(String phase:new String[]{"read","encode","pair","source-hash","open-write","chunk","pending-hash","query"}){
            test("untrusted_exception_"+phase,()->{
                Start h=prepared();h.cr.hook=Harness.hook=s->{if(s.equals(phase))throw new IllegalArgumentException(PRIVATE);};
                h.saveCopies();h.drain();
                State expected=switch(phase){case "read"->READ;case "encode","pair"->FAILED;case "query"->UNCERTAIN;default->STORAGE;};
                ok(page.shown.count(expected)==1&&page.shown.count(SAVED)==0&&h.cr.pending.isEmpty()&&h.saved.isEmpty());
                ok(h.cr.committed.size()==(phase.equals("query")?1:0));safe(page.msg);safe(expected.hint);
            });
        }
        test("provider_security_error_does_not_leak_or_commit",()->{
            Start h=start(null);h.cr.hook=s->{throw new SecurityException(PRIVATE);};
            pick(h,A);h.drain();ok(page.shown.count(READ)==1);safe(page.msg);safe(READ.hint);
            h.saveCopies();h.drain();ok(h.cr.inserts==0);
        });
        test("unexpected_worker_error_message_stays_generic",()->{
            Start h=start(null);Harness.hook=s->{if(s.equals("preview"))throw new LinkageError(PRIVATE);};
            pick(h,A);h.drain();ok(page.shown.interrupted&&h.cr.inserts==0&&!h.window.awake);safe(page.msg);
        });
        test("every_row_hint_is_static_and_safe",()->{
            for(State s:State.values()){ok(!s.hint.isBlank());safe(s.hint);}
            for(java.lang.reflect.Field field:Item.class.getDeclaredFields())ok(field.getType()!=String.class&&field.getType()!=Uri.class);
        });
        test("failure_mid_list_does_not_count_later_rows",()->{
            Model m=new Model();m.cr.rows.put(B,sample(4*MB,2));m.cr.rows.put(C,sample(5*MB,3));
            SimpleFiles f=m.scan(3*MB,A,B,C);
            m.cr.hook=s->{if(s.equals("open-write")&&m.cr.inserts==2)throw new SecurityException(PRIVATE);};
            save(f);Totals t=f.batch.stats();
            ok(t.saved==1&&t.errors==1&&t.unread==1&&t.before==4000001&&t.after==3*MB&&m.cr.committed.size()==1&&m.cr.deletes==1&&m.cr.pending.isEmpty());
        });
    }

    static void summaries(){
        test("single_stop_does_not_claim_ready",()->{
            Start h=prepared();Harness.hook=s->{if(s.equals("encode"))h.onPause();};h.saveCopies();h.drain();h.onResume();
            ok(page.shown.started()&&page.shown.stats().unread==1&&page.shown.count(READY)==1&&h.cr.inserts==0);
            java.lang.System.out.println("OBS single_stop_title="+page.title().contains("停止")+" ready_hint="+page.reason().contains(READY.hint));
            ok(page.title().contains("停止")&&!page.reason().contains(READY.hint)&&(page.reason().contains("未保存")||
                page.reason().contains("没有保存")||page.reason().contains("没保存"))&&page.reason().contains("重新选择"));
        });
        test("unknown_commit_prompts_before_ready",()->{
            Start h=start(null);h.cr.rows.put(B,sample(5*MB,2));seed(h.files,h.cr,h.saved,2*MB,true);h.cr.noQuery=true;
            pick(h,A,B);h.drain();ok(page.shown.stats().check==1&&page.shown.stats().ready==1);
            ok(page.title().contains("相册")&&page.reason().contains("相册")&&!page.reason().contains(READY.hint));
        });
        test("single_scan_stopped_before_read",()->{
            Start h=start(null);pick(h,A);h.onPause();h.drain();h.onResume();
            ok(page.shown.items.isEmpty()&&page.shown.interrupted&&page.title().contains("停止")&&!page.reason().isEmpty()&&h.cr.inserts==0);
        });
        test("single_storage_failure_no_provider_echo",()->{
            Start h=prepared();h.cr.hook=s->{if(s.equals("open-write"))throw new IllegalArgumentException(PRIVATE);};
            h.saveCopies();h.drain();ok(page.shown.count(STORAGE)==1&&page.reason().contains(STORAGE.hint));
            safe(page.title());safe(page.reason());safe(page.msg);
        });
        test("movie_refuses_swapped_copy",()->{
            Start h=prepared();h.saveCopies();h.drain();ok(page.shown.count(SAVED)==1);
            h.cr.rows.get(new Uri(1001))[2]++;h.play();h.drain();ok(Harness.plays==0&&page.cannotOpen==1&&h.cr.inserts==1);
        });
        test("second_source_hash_followed_by_release",()->{
            Model m=new Model();SimpleFiles f=m.scan(3*MB,A);save(f);
            List<String> e=m.cr.events;
            ok(Collections.frequency(e,"source-hash")==2&&e.lastIndexOf("source-hash")>e.indexOf("pending-hash")&&
               e.lastIndexOf("source-hash")<e.indexOf("commit"));
            String key=Home.key(Storage.sha(m.cr.rows.get(A)),f.batch.plan());
            ok(m.saved.containsKey(key)&&!m.files.awaitingSource(key));
        });
        test("verified_handoff_different_plan_stays_blocked",()->{
            Model m=new Model();String id=Home.key(Storage.sha(m.cr.rows.get(A)),Codec.defaults());
            Storage.Receipt r=m.files.publishReviewed(id,A,Storage.sha(m.cr.rows.get(A)),new Live(sample(2100000,1)),()->false);
            ok(m.files.awaiting(id));m.cr.noQuery=true;SimpleFiles f=m.scan(2*MB,A);
            ok(f.batch.count(CHECK)==1&&m.cr.inserts==1);expect(IllegalStateException.class,()->save(f));
            m.cr.noQuery=false;m.saved.put(id,r);m.files.recorded(id,r);ok(!m.files.awaiting(id));
            ok(m.scan(2*MB,A).batch.count(REMEMBERED)==1&&m.cr.inserts==1);
        });
    }
    public static void main(String[] args){
        probes();ledger();changes();history();lifecycle();failures();summaries();
        java.lang.System.out.println("COMPLETE "+(n-bad)+"/"+n);
        if(bad>0)java.lang.System.exit(1);
    }
}
