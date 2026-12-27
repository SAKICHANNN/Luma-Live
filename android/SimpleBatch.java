package studio.luma.live;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.HashSet;
import java.util.Locale;
import java.security.MessageDigest;

/**
 * The simple flow has no recipe preferences and never stores a URI or an image.
 * A ready item is bound to the bytes we inspected, not just to a position in the picker.
 */
final class SimpleBatch {
    static final int MB=1000000;
    enum State {
        READY("可以保存"), SMALL("已经够小了"), SAME("重复选择的照片"),
        OTHER("不是支持的 OPPO 实况照片，或文件不完整"),
        READ("无法读取，请从本机重新选择"), LARGE("文件超过 80 MB"),
        REMEMBERED("本次使用中已存过副本"), CHANGED("照片有变化，请重新选择"),
        CHECK("上次保存还没能确认，请先检查相册"), FAILED("这张没能压缩，请单独重试"),
        STORAGE("没能写入相册，请检查剩余空间"), BUSY("手机内存不足，请减少每次选择的数量"),
        ENCODER("设备暂时无法压缩这张照片"), NOT_LESS("压缩后没有变小"),
        SAVED("已保存"), UNCERTAIN("无法确认是否保存，请先检查相册");
        final String hint;
        State(String hint){this.hint=hint;}
        boolean skipped(){return this==SMALL || this==SAME || this==REMEMBERED || this==OTHER;}
        boolean check(){return this==UNCERTAIN||this==CHECK;}
    }
    static final class Item {
        final int index, original;
        final byte[] digest;
        State state;
        int output;
        Item(int index,int original,byte[] hash,State state){
            this.index=index;this.original=original;
            this.digest=hash==null?null:hash.clone();
            this.state=state;
        }
        boolean same(int size,byte[] hash){
            return original==size && digest!=null && hash!=null && MessageDigest.isEqual(digest,hash);
        }
        boolean usable(){return digest!=null && state!=State.SAME;}
        void saved(int amount){
            if(state!=State.READY || amount<=0 || amount>=original)throw new IllegalStateException();
            output=amount;state=State.SAVED;
        }
    }
    final int requested;
    final ArrayList<Item> items=new ArrayList<>();
    private final HashSet<String> digests=new HashSet<>();
    private int target=3*MB;
    private boolean started;
    boolean interrupted;
    SimpleBatch(int expected,int bytes){
        if(expected<1)throw new IllegalArgumentException();
        requested=expected;
        target(bytes);
    }
    private void checkOpen(){
        if(started||items.size()>=requested)throw new IllegalStateException();
    }
    void rejected(State why){
        checkOpen();
        if(why!=State.OTHER&&why!=State.READ&&why!=State.BUSY&&why!=State.LARGE&&why!=State.CHANGED)
            throw new IllegalArgumentException();
        items.add(new Item(items.size(),0,null,why));
    }
    Item add(int size,byte[] hash){
        checkOpen();
        if(hash==null||hash.length!=32||size<1)throw new IllegalArgumentException();
        boolean first=digests.add(Arrays.toString(hash));
        State state=!first?State.SAME:size<=target?State.SMALL:State.READY;
        Item i=new Item(items.size(),size,hash,state);
        items.add(i);
        return i;
    }
    void target(int n){
        if(started||n<2*MB||n>4*MB||n%MB!=0)throw new IllegalArgumentException();
        target=n;
        for(Item item:items)if(item.state==State.READY||item.state==State.SMALL)
            item.state=item.original<=n?State.SMALL:State.READY;
    }
    int target(){return target;}
    int[] plan(){
        int[] opt=Codec.defaults();
        opt[Codec.TARGET]=target;
        return opt;
    }
    boolean complete(){return items.size()==requested;}
    boolean started(){return started;}
    void begin(){
        if(started||!complete()||interrupted||count(State.READY)==0||stats().check>0)
            throw new IllegalStateException();
        started=true;
    }
    int count(State s){
        int n=0;
        for(Item i:items)if(i.state==s)n++;
        return n;
    }
    static final class Totals {
        int ready,saved,skipped,errors,check,unread;
        long before,after;
        int smaller(){return before>0?Math.min(99,(int)(100*(before-after)/before)):0;}
        int detailCount(){return skipped+errors+check+unread;}
    }
    Totals stats(){
        Totals t=new Totals();
        t.unread=requested-items.size();
        for(Item i:items){
            if(i.state==State.READY){
                t.ready++;
                if(started)t.unread++;
                else {t.before+=i.original;t.after+=target;}
            }else if(i.state==State.SAVED){
                t.saved++;
                t.before+=i.original;t.after+=i.output;
            }else if(i.state.skipped())t.skipped++;
            else if(i.state.check())t.check++;
            else t.errors++;
        }
        return t;
    }
    static String size(long bytes){
        if(bytes<MB)return String.format(Locale.ROOT,"%.0f KB",bytes/1000.0);
        double n=bytes/(double)MB;
        String unit=" MB";
        if(bytes>=1000L*MB){n/=1000;unit=" GB";}
        return String.format(Locale.ROOT,n<100?"%.1f":"%.0f",n).replaceFirst("\\.0$","")+unit;
    }
}
