package studio.luma.live;

import android.content.*;
import android.database.Cursor;
import android.database.sqlite.*;
import android.provider.MediaStore;
import android.util.Base64;
import java.nio.charset.StandardCharsets;

/** Opt-in batch resumption. No source URI, filenames, EXIF, photos or grants.
 * A row is only a hint. The stored output must be opened read-only and verified
 * before it counts as a completed item. Entries are never used as write targets. */
final class SavedCopies extends SQLiteOpenHelper {
    SavedCopies(Context context){
        super(context.getApplicationContext(),"batch-copies.db",null,1);
    }
    @Override public void onCreate(SQLiteDatabase db){
        db.execSQL("CREATE TABLE copies (identity TEXT PRIMARY KEY NOT NULL, media_id INTEGER NOT NULL, digest BLOB NOT NULL)");
    }
    @Override public void onUpgrade(SQLiteDatabase db,int oldVersion,int newVersion){
        throw new SQLiteException("保存记录版本不兼容");
    }
    static String identity(String key)throws Exception{
        byte[] digest=Storage.sha(("OLive-v2/Luma3/"+key).getBytes(StandardCharsets.UTF_8));
        return Base64.encodeToString(digest,Base64.NO_WRAP);
    }
    Storage.Receipt lookup(String key)throws Exception{
        try(Cursor rows=getReadableDatabase().query("copies",new String[]{"media_id","digest"},
                "identity=?",new String[]{identity(key)},null,null,null)){
            if(!rows.moveToFirst())return null;
            long id=rows.getLong(0);
            byte[] digest=rows.getBlob(1);
            if(id<=0||digest==null||digest.length!=32)throw new SQLiteException("无法核验续做记录");
            return new Storage.Receipt(ContentUris.withAppendedId(MediaStore.Images.Media.EXTERNAL_CONTENT_URI,id),
                    "已校验的 Luma 副本",digest);
        }
    }
    boolean remember(String key,Storage.Receipt output){
        try{
            long id=ContentUris.parseId(output.uri);
            if(id<=0)return false;
            ContentValues row=new ContentValues();
            row.put("identity",identity(key));row.put("media_id",id);row.put("digest",output.digest);
            return getWritableDatabase().insertWithOnConflict("copies",null,row,SQLiteDatabase.CONFLICT_REPLACE)!=-1;
        }catch(Exception e){return false;}
    }
}
