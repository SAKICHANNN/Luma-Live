package android.content;

import java.io.*;
import java.util.*;
import java.util.function.Consumer;
import android.net.Uri;
import android.database.Cursor;
import android.content.res.AssetFileDescriptor;
import static android.provider.MediaStore.MediaColumns.*;

public final class ContentResolver {
    public final Map<Uri,byte[]> rows=new HashMap<>();
    public final Map<Uri,Long> sizes=new HashMap<>();
    public final Set<Uri> committed=new HashSet<>(),pending=new HashSet<>(),trash=new HashSet<>();
    public final List<String> events=new ArrayList<>();
    public int inserts,deletes,updates,reads,writes;
    public boolean noQuery,denyCommit,loseReply;
    public Consumer<String> hook=ignored->{};
    public void event(String s){events.add(s);hook.accept(s);}
    private static void require(boolean yes){if(!yes)throw new AssertionError("unsafe provider call");}
    private byte[] row(Uri u)throws IOException{
        byte[] b=rows.get(u);if(b==null)throw new FileNotFoundException();return b;
    }
    public AssetFileDescriptor openAssetFileDescriptor(Uri u,String mode)throws IOException{
        require(mode.equals("r"));reads++;event("read");
        byte[] b=row(u);return new AssetFileDescriptor(b,sizes.getOrDefault(u,(long)b.length));
    }
    public InputStream openInputStream(Uri u)throws IOException{
        event(pending.contains(u)?"pending-hash":committed.contains(u)?"copy-hash":"source-hash");
        return new ByteArrayInputStream(row(u));
    }
    public Cursor query(Uri u,String[] cols,String arg,String[] args,String sort){
        event("query");
        if(noQuery)return null;
        return new Cursor(rows.containsKey(u),pending.contains(u)?1:0,trash.contains(u)?1:0);
    }
    public Uri insert(Uri table,ContentValues values){
        require(table.id()==-1&&values.get(IS_PENDING).equals(1)&&values.get(RELATIVE_PATH).equals("Pictures/Luma/")&&
            values.get(MIME_TYPE).equals("image/jpeg")&&values.get(DISPLAY_NAME).toString().matches("Luma_[0-9]+_[0-9a-f]{6}[.]jpg"));
        Uri u=new Uri(1000+(++inserts));require(!rows.containsKey(u));pending.add(u);event("insert");
        return u;
    }
    public OutputStream openOutputStream(Uri u,String mode){
        require(mode.equals("w")&&pending.contains(u));event("open-write");
        return new ByteArrayOutputStream(){
            public void write(byte[] b,int off,int n){require(n<=65536);writes++;event("chunk");super.write(b,off,n);}
            public void close(){rows.put(u,toByteArray());event("written");}
        };
    }
    public int update(Uri u,ContentValues v,String where,String[] args){
        require(pending.contains(u)&&v.size()==1&&v.get(IS_PENDING).equals(0));
        updates++;event("commit");
        if(denyCommit)return 0;
        pending.remove(u);committed.add(u);event("published");
        if(loseReply)throw new IllegalStateException("simulated reply lost");
        return 1;
    }
    public int delete(Uri u,String where,String[] args){
        require(where.equals(IS_PENDING+"=1")&&u.id()>1000);
        if(!pending.remove(u))return 0;rows.remove(u);deletes++;event("rollback");return 1;
    }
}
