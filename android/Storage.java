package studio.luma.live;

import android.content.*;
import android.content.res.AssetFileDescriptor;
import android.net.Uri;
import android.database.Cursor;
import java.util.function.BooleanSupplier;
import android.provider.MediaStore;
import java.io.*;
import java.security.MessageDigest;
import java.util.Map;
import java.util.concurrent.ConcurrentHashMap;
import java.util.UUID;

/** The only writer is a new, pending MediaStore row in Pictures/Luma. */
final class Storage {
    // Only app-owned text belongs here. Never wrap a provider's exception message.
    static class Notice extends IllegalArgumentException {
        private static final long serialVersionUID=1L;
        Notice(String text){super(text);}
    }
    final ContentResolver cr;
    static final int LIMIT=80000000;
    static final class TooLarge extends Notice {
        private static final long serialVersionUID=1L;
        TooLarge(){super("本版本支持 80 MB 以内的实况照片");}
    }
    Storage(Context c){cr=c.getContentResolver();}
    byte[] read(Uri uri)throws Exception{
        try(AssetFileDescriptor asset=cr.openAssetFileDescriptor(uri,"r")){
            if(asset==null)throw new FileNotFoundException();
            long length=asset.getLength();
            if(length>LIMIT)throw new TooLarge();
            try(InputStream in=asset.createInputStream()){
                if(length>=0){
                    byte[] bytes=new byte[(int)length];
                    new DataInputStream(in).readFully(bytes);
                    if(in.read()!=-1)throw new Notice("读取时照片发生变化，请重新选择");
                    return bytes;
                }
                ByteArrayOutputStream out=new ByteArrayOutputStream();
                byte[] buf=new byte[65536];int n;
                while((n=in.read(buf))!=-1){
                    if(n>LIMIT-out.size())throw new TooLarge();
                    out.write(buf,0,n);
                }
                return out.toByteArray();
            }
        }
    }
    static byte[] sha(byte[] data)throws Exception{return MessageDigest.getInstance("SHA-256").digest(data);}
    byte[] fileHash(Uri u)throws Exception{
        MessageDigest d=MessageDigest.getInstance("SHA-256");
        byte[] block=new byte[65536];
        try(InputStream in=cr.openInputStream(u)){
            if(in==null)throw new IOException();
            int total=0,count;
            while((count=in.read(block))!=-1){
                total+=count;if(total>LIMIT)throw new IOException();
                d.update(block,0,count);
            }
        }
        return d.digest();
    }
    static final class Receipt{
        final Uri uri;
        final String name;
        final byte[] digest;
        Receipt(Uri uri,String name,byte[] digest){this.uri=uri;this.name=name;this.digest=digest.clone();}
    }
    // A direct URI can still open a trashed item. A digest alone must not
    // mark it as a visible copy. API 29 predates MediaStore's trash column.
    private int state(Uri uri){
        boolean trash=android.os.Build.VERSION.SDK_INT>=30;
        String[] columns=trash?new String[]{MediaStore.MediaColumns.IS_PENDING,MediaStore.MediaColumns.IS_TRASHED}
                              :new String[]{MediaStore.MediaColumns.IS_PENDING};
        try(Cursor row=cr.query(uri,columns,null,null,null)){
            if(row==null||!row.moveToFirst()||row.isNull(0)||row.getInt(0)!=0)return 0;
            if(trash){
                if(row.isNull(1))return 0;
                if(row.getInt(1)!=0)return -1;
            }
            return 1;
        }catch(Exception unavailable){return 0;}
    }
    boolean valid(Receipt receipt){
        if(receipt==null)return false;
        // A temporary provider failure must never be treated as permission to
        // produce a second copy. Require two stable reads for a changed file.
        byte[] changed=null;
        int missing=0;boolean trashed=false;
        for(int n=0;n<2;n++){
            try{
                byte[] now=fileHash(receipt.uri);
                int visibility=state(receipt.uri);
                if(visibility<0){trashed=true;break;}
                if(visibility==0)continue;
                if(MessageDigest.isEqual(now,receipt.digest))return true;
                if(changed!=null && MessageDigest.isEqual(changed,now))return false;
                changed=now;
            }catch(FileNotFoundException absent){missing++;}
            catch(Exception unreadable){/* retry once, then keep the receipt */}
        }
        if(trashed||(missing==2&&state(receipt.uri)<0))
            throw new Notice("此前副本在回收站，未重复保存。请先在相册中检查或恢复");
        if(missing==2){
            try(Cursor row=cr.query(receipt.uri,new String[]{MediaStore.MediaColumns._ID},null,null,null)){
                if(row!=null&&!row.moveToFirst())return false;
            }catch(Exception unavailable){/* no positive evidence of removal */}
        }
        throw new Notice("暂时无法核验此前副本，已保留记录，未重复保存。请稍后重试");
    }
    static final class Rejected extends Notice {
        private static final long serialVersionUID=1L;
        Rejected(){super("相册未发布这份副本，已清理未完成条目，请稍后重试");}
    }
    static final class Uncertain extends Notice {
        private static final long serialVersionUID=1L;
        final Receipt receipt;
        Uncertain(Receipt receipt){
            super("相册未确认保存结果，已停止。请先在 Pictures/Luma 检查\n"+
                (receipt.name!=null&&receipt.name.matches("Luma_[0-9]{1,19}_[a-f0-9]{6}[.]jpg")?receipt.name:"该副本")+
                "\n本次打开期间，同一原片和方案再次另存会先核对。重新打开后不会记住这次未确认的结果，请避免重复另存。");
            this.receipt=receipt;
        }
    }
    // One Storage per session. These are only leads for read-only verification,
    // never saved receipts or database entries. Do not persist source URIs.
    private final Map<String,Receipt> unresolved=new ConcurrentHashMap<>();
    boolean awaiting(String id){return unresolved.containsKey(id);}
    // Session keys are Home.key(source, plan). Include the delimiter so only
    // the complete digest matches. A retry must not bypass an older recipe.
    boolean awaitingSource(String id){
        int end=id.indexOf(':');
        if(end<=0)throw new Notice("无法核对原片与保存记录");
        String prefix=id.substring(0,end+1);
        for(String other:unresolved.keySet())if(other.startsWith(prefix))return true;
        return false;
    }
    boolean hasPending(){return !unresolved.isEmpty();}
    // Simple mode skips any verified copy of this source. Reconcile each old
    // recipe under its OWN key. A single uncertain receipt still blocks export.
    boolean reconcileSource(String id,Map<String,Receipt> saved){
        if(!awaitingSource(id))return true;
        String prefix=id.substring(0,id.indexOf(':')+1);
        for(String prior:new java.util.ArrayList<>(unresolved.keySet())){
            if(!prior.startsWith(prefix))continue;
            try{reconcile(prior,saved);}
            catch(Uncertain unreadable){/* leave this receipt pending, check the others */}
        }
        return !awaitingSource(id);
    }
    Receipt reconcile(String id,Map<String,Receipt> saved){
        Receipt prior=unresolved.get(id);
        if(prior==null)return null;
        if(!confirmed(prior))throw new Uncertain(prior);
        saved.put(id,prior);
        unresolved.remove(id);
        return prior;
    }
    private boolean confirmed(Receipt expected){
        try{return state(expected.uri)==1 && MessageDigest.isEqual(expected.digest,fileHash(expected.uri));}
        catch(Exception unavailable){return false;}
    }
    static final class Stopped extends InterruptedIOException {
        private static final long serialVersionUID=1L;
        Stopped(){super("已停止另存");}
    }
    private static void checkRunning(BooleanSupplier stop)throws InterruptedIOException{
        if(stop.getAsBoolean())throw new Stopped();
    }
    Receipt publish(Uri original,byte[] originalHash,Live copy)throws Exception{
        return publish(original,originalHash,copy,()->false);
    }
    Receipt publish(Uri original,byte[] originalHash,Live copy,BooleanSupplier stop)throws Exception{
        return publish(null,original,originalHash,copy,stop);
    }
    Receipt publish(String id,Uri original,byte[] originalHash,Live copy,BooleanSupplier stop)throws Exception{
        return publish(id,original,originalHash,copy,stop,false);
    }
    // A simple-mode receipt is kept here until its hand-off to the session map
    // succeeds. Low memory after publication must never turn it into another write.
    Receipt publishReviewed(String id,Uri original,byte[] originalHash,Live copy,BooleanSupplier stop)throws Exception{
        if(id==null)throw new IllegalArgumentException();
        return publish(id,original,originalHash,copy,stop,true);
    }
    void recorded(String id,Receipt receipt){unresolved.remove(id,receipt);}
    private Receipt publish(String id,Uri original,byte[] originalHash,Live copy,BooleanSupplier stop,boolean reviewed)throws Exception{
        // The activity serializes writes. Fail closed if a caller skips reconciliation.
        Receipt prior=id==null?null:unresolved.get(id);
        if(prior!=null)throw new Uncertain(prior);
        checkRunning(stop);
        if(!MessageDigest.isEqual(fileHash(original),originalHash))
            throw new Notice("原片已变化，请重新选择并预览");
        byte[] expected=sha(copy.data);
        ContentValues v=new ContentValues();
        String name="Luma_"+System.currentTimeMillis()+"_"+UUID.randomUUID().toString().substring(0,6)+".jpg";
        v.put(MediaStore.MediaColumns.DISPLAY_NAME,name);
        v.put(MediaStore.MediaColumns.MIME_TYPE,"image/jpeg");
        v.put(MediaStore.MediaColumns.RELATIVE_PATH,"Pictures/Luma/");
        v.put(MediaStore.MediaColumns.IS_PENDING,1);
        checkRunning(stop);
        Uri pending=cr.insert(MediaStore.Images.Media.EXTERNAL_CONTENT_URI,v);
        if(pending==null||pending.equals(original))throw new IOException();
        boolean acknowledged=false;
        try{
            checkRunning(stop);
            Receipt receipt=new Receipt(pending,name,expected);
            try(OutputStream os=cr.openOutputStream(pending,"w")){
                if(os==null)throw new IOException();
                for(int offset=0;offset<copy.data.length;offset+=65536){
                    checkRunning(stop);
                    os.write(copy.data,offset,Math.min(65536,copy.data.length-offset));
                }
            }
            checkRunning(stop);
            if(!MessageDigest.isEqual(expected,fileHash(pending)))throw new IOException();
            if(reviewed){
                checkRunning(stop);
                if(!MessageDigest.isEqual(fileHash(original),originalHash))
                    throw new Notice("原片已变化，请重新选择并预览");
            }
            v.clear();v.put(MediaStore.MediaColumns.IS_PENDING,0);
            checkRunning(stop);
            // Once MediaStore publishes this row, a late stop only affects
            // the next item. Prepare the receipt before the commit.
            if(id!=null)unresolved.put(id,receipt);
            try{acknowledged=cr.update(pending,v,null,null)==1;}
            catch(Exception noReply){/* recheck only the row just created */}
            // Check the visible item as well as its pending bytes. A row count
            // alone cannot establish that we published the approved picture.
            if(!confirmed(receipt))throw new Uncertain(receipt);
            if(id!=null&&!reviewed)unresolved.remove(id);
            return receipt;
        }catch(Exception|OutOfMemoryError e){
            // Even a failed post-commit read never rolls back a published copy.
            // Leave its session receipt for a later read-only reconciliation.
            if(acknowledged)throw e;
            // Only this freshly inserted URI while still pending. A provider
            // can lose its reply even if it already committed the update.
            boolean discarded=false;
            try{discarded=cr.delete(pending,MediaStore.MediaColumns.IS_PENDING+"=1",null)==1;}
            catch(Exception ignored){}
            if(discarded){
                // The provider positively removed our uncommitted row.
                if(id!=null)unresolved.remove(id);
                if(e instanceof Uncertain)throw new Rejected();
            }
            throw e;
        }
    }
}
