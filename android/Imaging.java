package studio.luma.live;

import android.graphics.*;
import android.os.Build;
import java.io.ByteArrayInputStream;
import java.util.Arrays;

/** Decode the actual JPEG pair, without the appended movies. API 34+ can then
 * independently recognize the MPF gain map. No preview pixels enter the writer. */
final class Imaging {
    static boolean has(Bitmap b){
        return Build.VERSION.SDK_INT>=34 && b!=null && b.hasGainmap();
    }
    static String description(Bitmap b){
        if(Build.VERSION.SDK_INT<34)return "当前安卓版本无法检测增益图";
        return has(b)?"系统已识别增益图":"本机解码器未识别增益图";
    }
    static Bitmap preview(Live x,int sample)throws Exception{
        BitmapFactory.Options b=new BitmapFactory.Options();
        b.inJustDecodeBounds=true;
        int length=Build.VERSION.SDK_INT>=34?x.video:x.base;
        BitmapFactory.decodeByteArray(x.data,0,length,b);
        Live.require(b.outWidth>0 && b.outHeight>0 && b.outWidth<=8192 && b.outHeight<=8192 &&
                     (long)b.outWidth*b.outHeight<=27000000);
        b.inJustDecodeBounds=false;b.inSampleSize=sample;
        Bitmap image=BitmapFactory.decodeByteArray(x.data,0,length,b);
        if(image==null)throw new IllegalArgumentException("系统无法解码照片，请重新选择原片");
        android.media.ExifInterface ex=new android.media.ExifInterface(new ByteArrayInputStream(x.data,0,x.base));
        int r=ex.getAttributeInt(android.media.ExifInterface.TAG_ORIENTATION,1);
        if(r<2||r>8)return image;
        Matrix m=new Matrix();m.postRotate(r==6?90:r==8?270:r==3?180:0);
        if(r==2||r==4)m.postScale(r==2?-1:1,r==4?-1:1);
        if(r==5||r==7){m.postRotate(r==5?90:270);m.postScale(-1,1);}
        Bitmap out=Bitmap.createBitmap(image,0,0,image.getWidth(),image.getHeight(),m,true);
        if(Build.VERSION.SDK_INT>=34 && has(image) && !has(out)){
            Gainmap source=image.getGainmap();
            Bitmap map=source.getGainmapContents();
            Bitmap rotated=Bitmap.createBitmap(map,0,0,map.getWidth(),map.getHeight(),m,true);
            if(Build.VERSION.SDK_INT>=35)out.setGainmap(new Gainmap(source,rotated));
            else{
                Gainmap target=new Gainmap(rotated);
                float[] v=source.getRatioMin();target.setRatioMin(v[0],v[1],v[2]);
                v=source.getRatioMax();target.setRatioMax(v[0],v[1],v[2]);
                v=source.getGamma();target.setGamma(v[0],v[1],v[2]);
                v=source.getEpsilonSdr();target.setEpsilonSdr(v[0],v[1],v[2]);
                v=source.getEpsilonHdr();target.setEpsilonHdr(v[0],v[1],v[2]);
                target.setMinDisplayRatioForHdrTransition(source.getMinDisplayRatioForHdrTransition());
                target.setDisplayRatioForFullHdr(source.getDisplayRatioForFullHdr());
                out.setGainmap(target);
            }
        }
        if(out!=image)image.recycle();
        return out;
    }
    static void verify(Bitmap a,Bitmap b,Live src,Live dst){
        PhotoSize before=PhotoSize.of(src),after=PhotoSize.of(dst);
        boolean scaled=!before.same(after);
        if(scaled){
            if(!before.fit(after.longer()).same(after) || after.longer()>=before.longer() ||
               !fits(a,b))throw new IllegalArgumentException("系统解码尺寸与缩放设置不符，未保存");
        }else if(a.getWidth()!=b.getWidth() || a.getHeight()!=b.getHeight())
            throw new IllegalArgumentException("系统解码后的图像尺寸发生变化，未保存");
        if(Build.VERSION.SDK_INT>=34 && has(a) && (!has(b) || !sameGain(a.getGainmap(),b.getGainmap(),scaled)))
            throw new IllegalArgumentException("系统未能按原参数识别副本增益图，未保存");
    }
    private static boolean fits(Bitmap a,Bitmap b){
        if(b.getWidth()>a.getWidth() || b.getHeight()>a.getHeight())return false;
        long mismatch=Math.abs((long)a.getWidth()*b.getHeight()-(long)b.getWidth()*a.getHeight());
        return mismatch<=4L*Math.max(a.getWidth(),a.getHeight());
    }
    private static boolean sameGain(Gainmap x,Gainmap y,boolean scaled){
        Bitmap a=x.getGainmapContents(),b=y.getGainmapContents();
        return (scaled?fits(a,b):a.getWidth()==b.getWidth() && a.getHeight()==b.getHeight()) &&
            Arrays.equals(x.getRatioMin(),y.getRatioMin()) &&
            Arrays.equals(x.getRatioMax(),y.getRatioMax()) &&
            Arrays.equals(x.getGamma(),y.getGamma()) &&
            Arrays.equals(x.getEpsilonSdr(),y.getEpsilonSdr()) &&
            Arrays.equals(x.getEpsilonHdr(),y.getEpsilonHdr()) &&
            x.getMinDisplayRatioForHdrTransition()==y.getMinDisplayRatioForHdrTransition() &&
            x.getDisplayRatioForFullHdr()==y.getDisplayRatioForFullHdr();
    }
    static boolean checkPair(Live original,Live copy)throws Exception{
        Bitmap a=preview(original,4),b=null;
        try{
            b=preview(copy,4);
            verify(a,b,original,copy);
            return has(b);
        }finally{
            a.recycle();
            if(b!=null)b.recycle();
        }
    }
}
