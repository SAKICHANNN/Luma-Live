package studio.luma.live;

import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.util.HashSet;

/** Read baseline JPEG SOF0 and update only four inline EXIF dimensions in a NEW copy. */
final class PhotoSize {
    final int w,h;
    PhotoSize(int x,int y){w=x;h=y;}
    private static void need(boolean ok){
        if(!ok)throw new IllegalArgumentException("无法安全核对照片尺寸，请改用原分辨率");
    }
    static PhotoSize read(byte[] a,int pos,int stop){
        int i=Live.header(a,pos);
        while(i<=stop-9){
            int id=Live.u16(a,i),length=Live.u16(a,i+2);
            need(length>=2 && i+length+2<=stop);
            if(id==0xffc0){
                need(length>=8 && a[i+4]==8);
                int w=Live.u16(a,i+7),h=Live.u16(a,i+5);
                need(w>=16 && h>=16 && w<=8192 && h<=8192);
                return new PhotoSize(w,h);
            }
            need(id==0xffdb || id==0xffc4 || id==0xffdd || id==0xfffe);
            i+=length+2;
        }
        throw new IllegalArgumentException("未找到支持的图像尺寸");
    }
    static PhotoSize of(Live x){return read(x.data,0,x.base);}
    // A display label must not make an otherwise decodable preview fail.
    // The strict checks for actual resampling still use read() and finish().
    static String gainLabel(Live x){
        try{return read(x.data,x.base,x.video).toString();}
        catch(IllegalArgumentException e){return "尺寸未能核对";}
    }
    boolean same(PhotoSize b){return b.w==w && b.h==h;}
    int longer(){return Math.max(w,h);}
    public String toString(){return w+" × "+h;}
    PhotoSize fit(int cap){
        int m=longer();
        if(cap==0 || cap>=m)return this;
        need(cap>=1280 && cap<=8192);
        cap&=~1;
        return new PhotoSize(2*((w*cap+m)/(2*m)),2*((h*cap+m)/(2*m)));
    }
    static int u16(ByteBuffer b,int i){return b.getShort(i)&0xffff;}
    static int patchIfd(ByteBuffer b,int at,PhotoSize old,PhotoSize scaled,boolean root){
        need(at>=8 && at<=b.limit()-2);
        int count=u16(b,at),stop=at+count*12+6;
        need(count>0 && count<=512 && stop<=b.limit());
        int next=0,bits=0;
        HashSet<Integer> seen=new HashSet<>();
        for(int j=0;j<count;j++){
            int p=at+2+12*j,tag=u16(b,p),kind=u16(b,p+2);
            need(seen.add(tag));
            if(root && tag==0x8769){
                need(kind==4 && b.getInt(p+4)==1);
                next=b.getInt(p+8);
            }
            boolean width=tag==(root?0x0100:0xa002);
            boolean height=tag==(root?0x0101:0xa003);
            if(!width && !height)continue;
            need((kind==3 || kind==4) && b.getInt(p+4)==1);
            int actual=kind==3?u16(b,p+8):b.getInt(p+8);
            need(actual==(width?old.w:old.h));
            int value=width?scaled.w:scaled.h;
            if(kind==3)b.putShort(p+8,(short)value);else b.putInt(p+8,value);
            bits|=width?1:2;
        }
        // Some exporters include only orientation/model. Do not invent new
        // fields or relocate private offsets when the dimension pair is absent.
        need(bits==0 || bits==3);
        if(root && seen.contains(0x8769))need(next>=stop);
        return next;
    }
    static void finish(Live old,Live result,int edge){
        need(result.data!=old.data);
        PhotoSize src=of(old),dst=of(result);
        need(src.fit(edge).same(dst));
        PhotoSize g=read(old.data,old.base,old.video),h=read(result.data,result.base,result.video);
        if(src.same(dst)){need(g.same(h));return;}
        need(g.w*2==src.w && g.h*2==src.h && h.w*2==dst.w && h.h*2==dst.h);
        byte[] a=result.data;
        boolean seen=false;
        for(int p=2;p<result.head;){
            int next=p+2+Live.u16(a,p+2);
            need(next<=result.head && next>=p+4);
            if(Live.u16(a,p)==0xffe1 && next>=p+10 && Live.ascii(a,p+4,6).equals("Exif\0\0")){
                need(!seen && next>=p+18);seen=true;
                ByteBuffer b=ByteBuffer.wrap(a,p+10,next-p-10).slice();
                int order=u16(b,0);
                need(order==0x4949 || order==0x4d4d);
                b.order(order==0x4949?ByteOrder.LITTLE_ENDIAN:ByteOrder.BIG_ENDIAN);
                need(u16(b,2)==42);
                int exif=patchIfd(b,b.getInt(4),src,dst,true);
                if(exif!=0)patchIfd(b,exif,src,dst,false);
            }
            p=next;
        }
    }
}
