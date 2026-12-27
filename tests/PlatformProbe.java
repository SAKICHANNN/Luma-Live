package studio.luma.live;

import android.graphics.*;
import android.media.*;
import org.json.JSONObject;
import java.io.*;
import java.nio.ByteBuffer;
import java.util.*;

/** Runs in the isolated emulator. Uses the APK's Java reader and preview code,
 * plus an independent full-file Android decoder and platform media extractors.
 * No file path, image pixels or private EXIF fields are written to stdout. */
public final class PlatformProbe {
    static Live read(DataInputStream stream)throws Exception{
        int n=stream.readInt();
        if(n<1||n>80000000)throw new IOException();
        byte[] data=new byte[n];stream.readFully(data);
        return new Live(data);
    }
    static class Slice extends MediaDataSource{
        final byte[] bytes;
        final int start,len;
        Slice(Live x,boolean second){
            bytes=x.data;start=second?x.second:x.video;len=second?x.sub:x.main;
        }
        @Override public int readAt(long p,byte[] b,int offset,int count){
            if(p>=len||p<0)return -1;
            int n=Math.min(count,len-(int)p);
            System.arraycopy(bytes,start+(int)p,b,offset,n);return n;
        }
        @Override public long getSize(){return len;}
        @Override public void close(){}
    }
    static String tracks(Live x,boolean secondary)throws Exception{
        MediaExtractor extractor=new MediaExtractor();
        try(Slice in=new Slice(x,secondary)){
            extractor.setDataSource(in);
            List<String> result=new ArrayList<>();
            int n=extractor.getTrackCount();
            if(n!=(secondary?1:2))throw new IOException("track count");
            for(int i=0;i<n;i++){
                MediaFormat format=extractor.getTrackFormat(i);
                String type=format.getString(MediaFormat.KEY_MIME);
                boolean video="video/hevc".equals(type);
                if(!video && !"audio/mp4a-latm".equals(type))throw new IOException("unexpected track");
                String dimensions=video?format.getInteger("width")+"x"+format.getInteger("height"):
                    format.getInteger("sample-rate")+"Hz/"+format.getInteger("channel-count");
                String color="";
                if(video)for(String key:new String[]{"color-standard","color-transfer","color-range","rotation-degrees"})
                    color+="/"+(format.containsKey(key)?format.getInteger(key):-1);
                result.add(type+" "+dimensions+color+" "+format.getLong(MediaFormat.KEY_DURATION));
            }
            int[] counts=new int[n];
            for(int i=0;i<n;i++)extractor.selectTrack(i);
            java.security.MessageDigest digest=java.security.MessageDigest.getInstance("SHA-256");
            ByteBuffer header=ByteBuffer.allocate(16),audio=ByteBuffer.allocate(65536);
            while(true){
                int track=extractor.getSampleTrackIndex();
                if(track<0)break;
                counts[track]++;
                if(counts[track]>2048)throw new IOException("sample count");
                header.clear();header.putInt(track).putLong(extractor.getSampleTime()).putInt(extractor.getSampleFlags());
                digest.update(header.array());
                if(result.get(track).startsWith("audio/")){
                    audio.clear();
                    int got=extractor.readSampleData(audio,0);
                    if(got<1||got>audio.capacity())throw new IOException("AAC sample");
                    digest.update(audio.array(),0,got);
                }
                if(!extractor.advance())break;
            }
            for(int k:counts)if(k<1)throw new IOException("empty track");
            return result+" "+Arrays.toString(counts)+" "+Arrays.toString(digest.digest());
        }finally{extractor.release();}
    }
    static String image(Bitmap b){
        if(b==null)throw new IllegalArgumentException("platform decoder");
        String profile=b.getColorSpace()==null?"?":b.getColorSpace().getName();
        String result=b.getWidth()+"x"+b.getHeight()+" "+profile;
        if(b.hasGainmap()){
            Gainmap g=b.getGainmap();Bitmap map=g.getGainmapContents();
            result+=" + "+map.getWidth()+"x"+map.getHeight()+" "+g.getDisplayRatioForFullHdr();
        }
        return result;
    }
    static void compareImages(JSONObject r,Live a,Live b)throws Exception{
        r.put("preview",Imaging.checkPair(a,b));
        Bitmap first=BitmapFactory.decodeByteArray(a.data,0,a.data.length);
        Bitmap second=BitmapFactory.decodeByteArray(b.data,0,b.data.length);
        r.put("original",image(first));r.put("output",image(second));
        r.put("original_hdr",first.hasGainmap());r.put("output_hdr",second.hasGainmap());
        Imaging.verify(first,second,a,b);
        PhotoSize before=PhotoSize.of(a),after=PhotoSize.of(b);
        Bitmap map=second.getGainmap()==null?null:second.getGainmap().getGainmapContents();
        PhotoSize gain=PhotoSize.read(b.data,b.base,b.video);
        boolean decoded=first.getWidth()==before.w && first.getHeight()==before.h &&
                second.getWidth()==after.w && second.getHeight()==after.h && map!=null &&
                map.getWidth()==gain.w && map.getHeight()==gain.h;
        boolean resized=!before.same(after);
        r.put("resized",resized);
        r.put("same_metadata",decoded && (!resized?image(first).equals(image(second)):
                before.fit(after.longer()).same(after) && after.w==2*gain.w && after.h==2*gain.h &&
                first.getColorSpace()!=null && first.getColorSpace().equals(second.getColorSpace())));
        first.recycle();second.recycle();
    }
    public static void main(String[] args)throws Exception{
        JSONObject r=new JSONObject();
        try{
            DataInputStream in=new DataInputStream(new BufferedInputStream(System.in));
            Live a=read(in),b=read(in);
            compareImages(r,a,b);
            if((a.sub==0)!=(b.sub==0))throw new IOException("secondary video");
            for(int i=0;i<(a.sub==0?1:2);i++){
                String src=tracks(a,i==1),dst=tracks(b,i==1);
                String key=i==0?"main":"second";
                r.put(key,src.equals(dst));
                r.put(key+"_format",dst.substring(0,dst.lastIndexOf(" [")));
            }
            if(args.length>0 && args[0].equals("media3")){
                try{
                    Class.forName("studio.luma.live.MotionProbe").getMethod("inspect",Live.class,Live.class,JSONObject.class).invoke(null,a,b,r);
                }catch(java.lang.reflect.InvocationTargetException e){throw e.getCause();}
            }
        }catch(Throwable e){
            r.put("error",e.getClass().getSimpleName()+" "+e.getMessage());
        }
        System.out.println(r.toString());
    }
}
