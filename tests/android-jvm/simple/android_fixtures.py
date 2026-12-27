"""In-process Android stand-ins. No device APIs, executables, or real file access."""
TYPES = {
'net.Uri': '''public record Uri(int id,String scheme) {
    public Uri(int i){this(i,"content");}
    public String getScheme(){return scheme;}
}''',
'content.Context': '''public class Context {
    public ContentResolver cr=new ContentResolver();
    public ContentResolver getContentResolver(){return cr;}
}''',
'content.ContentValues': '''public class ContentValues extends java.util.HashMap<String,Object>{}''',
'content.res.AssetFileDescriptor': '''public record AssetFileDescriptor(byte[] b,long size) implements AutoCloseable {
    public long getLength(){return size;}
    public java.io.InputStream createInputStream(){return new java.io.ByteArrayInputStream(b);}
    public void close(){}
}''',
'database.Cursor': '''public record Cursor(boolean has,int pending,int trash) implements AutoCloseable {
    public boolean moveToFirst(){return has;}
    public boolean isNull(int n){return false;}
    public int getInt(int n){return n==0?pending:trash;}
    public void close(){}
}''',
'provider.MediaStore': '''public class MediaStore {
    public static class Images {public static class Media {public static final android.net.Uri EXTERNAL_CONTENT_URI=new android.net.Uri(-1);}}
    public static class MediaColumns {
        public static final String IS_PENDING="pending", IS_TRASHED="trashed", _ID="id",
            DISPLAY_NAME="name", MIME_TYPE="mime", RELATIVE_PATH="dest";
    }
}''',
'os.Build': '''public class Build {public static class VERSION {public static int SDK_INT=36;}}''',
'os.Bundle': '''public class Bundle extends java.util.HashMap<String,Object> {
    public int getInt(String k,int d){return (Integer)getOrDefault(k,d);}
    public void putInt(String k,int n){put(k,n);}
    public boolean getBoolean(String k,boolean d){return (Boolean)getOrDefault(k,d);}
    public void putBoolean(String k,boolean v){put(k,v);}
}''',
'os.SystemClock': '''public class SystemClock {static long t;public static long now=5000;public static long uptimeMillis(){return now;}public static long elapsedRealtime(){return t+=140;}}''',
'graphics.Bitmap': '''public class Bitmap {
    public final int tag;
    public boolean released;
    public Bitmap(int tag){this.tag=tag;}
    public void recycle(){released=true;}
}''',
'view.View': '''public class View {
    public static final int VISIBLE=0,GONE=8;
    public int visibility=VISIBLE; public java.util.function.Consumer<View> click;
    public void setText(String s){} public void setContentDescription(String s){} public void setTextSize(int n){}
    public void setMinimumHeight(int n){} public void setGravity(int n){}
    public void setClickable(boolean b){} public void setFocusable(boolean b){}
    public void setOnClickListener(java.util.function.Consumer<View> f){click=f;}
    public void setVisibility(int v){visibility=v;} public void requestApplyInsets(){}
    public Object getParent(){return new android.widget.FrameLayout();}
}''',
'view.WindowManager': '''public class WindowManager {
    public static class LayoutParams {public static final int FLAG_KEEP_SCREEN_ON=1;}
    public boolean awake;
    public void addFlags(int n){awake=true;} public void clearFlags(int n){awake=false;}
}''',
'view.MotionEvent': '''public record MotionEvent(long downTime){public long getDownTime(){return downTime;}}''',
'view.Gravity': '''public class Gravity {public static final int CENTER_VERTICAL=2;}''',
'widget.FrameLayout': '''public class FrameLayout extends android.view.View {}''',
'content.ClipData': '''public record ClipData(android.net.Uri[] items) {
    public record Item(android.net.Uri uri){public android.net.Uri getUri(){return uri;}}
    public int getItemCount(){return items.length;}
    public Item getItemAt(int i){return new Item(items[i]);}
}''',
'content.Intent': '''public class Intent {
    public static final String ACTION_OPEN_DOCUMENT="open",CATEGORY_OPENABLE="openable",
        EXTRA_ALLOW_MULTIPLE="multiple",EXTRA_LOCAL_ONLY="local";
    public static final int FLAG_GRANT_READ_URI_PERMISSION=1;
    public String action,type;public int flags;
    public java.util.HashMap<String,Boolean> extras=new java.util.HashMap<>();
    public ClipData clip; public android.net.Uri single;
    public Intent(String action){this.action=action;}
    public Intent addCategory(String s){return this;} public Intent setType(String s){type=s;return this;}
    public Intent putExtra(String key,boolean val){extras.put(key,val);return this;}
    public Intent addFlags(int n){flags|=n;return this;}
    public android.net.Uri getData(){return single;} public ClipData getClipData(){return clip;}
}''',
}

def generate(out):
    for name,text in TYPES.items():
        pkg,cls=name.rsplit('.',1)
        f=out/(cls+'.java')
        with f.open('x',encoding='utf8',newline='\n') as stream:
            stream.write('package android.'+pkg+';\n'+text+'\n')
