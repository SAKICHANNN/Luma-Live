package studio.luma.live;

import android.media.*;
import android.os.SystemClock;
import java.io.*;
import java.nio.ByteBuffer;
import java.security.MessageDigest;
import java.util.*;
import org.json.JSONObject;

/** Decode complete output buffers on the offline Android platform. No display,
 * sound output, file operations, frame exports or PCM digests leave this guest.
 * The media source comes from the production APK via its actual factory. */
public final class PlaybackProbe {
    static void need(boolean ok, String message) throws IOException {
        if(!ok)throw new IOException(message);
    }
    static final class Result {
        String codec,format;
        int packets,buffers;
        long bytes;
        ArrayList<Long> times = new ArrayList<>();
        MessageDigest pcm;
        Result()throws Exception{pcm=MessageDigest.getInstance("SHA-256");}
    }

    static String describe(MediaFormat format,boolean sound){
        if(sound)return format.getInteger(MediaFormat.KEY_SAMPLE_RATE)+" Hz / "+
            format.getInteger(MediaFormat.KEY_CHANNEL_COUNT)+" ch / PCM "+
            format.getInteger(MediaFormat.KEY_PCM_ENCODING,AudioFormat.ENCODING_PCM_16BIT);
        return format.getInteger("width")+"x"+format.getInteger("height")+" / "+
            format.getInteger("color-standard",-1)+" / "+format.getInteger("color-transfer",-1)+
            " / "+format.getInteger("color-range",-1);
    }

    static Result decode(Live file,boolean second,boolean sound)throws Exception{
        MediaExtractor extractor=new MediaExtractor();
        MediaCodec decoder=null;
        Result r=new Result();
        Class<?> player=Class.forName("studio.luma.live.OfflinePlayer");
        try(MediaDataSource source=(MediaDataSource)player.getDeclaredMethod(
                "source",Live.class,boolean.class).invoke(null,file,second)){
            extractor.setDataSource(source);
            String mime=sound?"audio/mp4a-latm":"video/hevc";
            int selected=-1;
            for(int i=0;i<extractor.getTrackCount();i++)
                if(mime.equals(extractor.getTrackFormat(i).getString(MediaFormat.KEY_MIME)))selected=i;
            need(selected>=0,"missing track");
            extractor.selectTrack(selected);
            MediaFormat f=extractor.getTrackFormat(selected);
            decoder=MediaCodec.createDecoderByType(mime);
            r.codec=decoder.getName();
            decoder.configure(f,null,null,0);
            decoder.start();
            MediaCodec.BufferInfo info=new MediaCodec.BufferInfo();
            boolean endIn=false,endOut=false;
            long last=SystemClock.elapsedRealtime();
            while(!endOut){
                need(SystemClock.elapsedRealtime()-last<25000,"decoder timeout");
                if(!endIn){
                    int index=decoder.dequeueInputBuffer(3000);
                    if(index>=0){
                        ByteBuffer input=decoder.getInputBuffer(index);
                        need(input!=null,"input buffer");
                        input.clear();
                        int n=extractor.readSampleData(input,0);
                        if(n<0){
                            decoder.queueInputBuffer(index,0,0,0,MediaCodec.BUFFER_FLAG_END_OF_STREAM);
                            endIn=true;
                        }else{
                            need(n>0 && n==extractor.getSampleSize(),"incomplete sample");
                            int flags=(extractor.getSampleFlags()&MediaExtractor.SAMPLE_FLAG_SYNC)!=0?
                                    MediaCodec.BUFFER_FLAG_KEY_FRAME:0;
                            decoder.queueInputBuffer(index,0,n,extractor.getSampleTime(),flags);
                            r.packets++;
                            need(r.packets<=2048,"too many packets");
                            extractor.advance();
                        }
                        last=SystemClock.elapsedRealtime();
                    }
                }
                int idx=decoder.dequeueOutputBuffer(info,4000);
                if(idx==MediaCodec.INFO_OUTPUT_FORMAT_CHANGED){
                    String next=describe(decoder.getOutputFormat(),sound);
                    need(r.format==null||next.equals(r.format),"unexpected format change");
                    r.format=next;
                }else if(idx>=0){
                    try{
                        if(info.size>0&&(info.flags&MediaCodec.BUFFER_FLAG_CODEC_CONFIG)==0){
                            ByteBuffer buf=decoder.getOutputBuffer(idx);
                            need(buf!=null && buf.remaining()==info.size,"incomplete output");
                            if(sound)r.pcm.update(buf.duplicate());
                            if(r.format==null)r.format=describe(decoder.getOutputFormat(idx),sound);
                            r.buffers++;
                            r.times.add(info.presentationTimeUs);
                            r.bytes+=info.size;
                        }
                        endOut=(info.flags&MediaCodec.BUFFER_FLAG_END_OF_STREAM)!=0;
                        last=SystemClock.elapsedRealtime();
                    }finally{decoder.releaseOutputBuffer(idx,false);}
                }
            }
            need(endIn&&r.packets>0&&r.buffers>0&&r.bytes>0&&r.format!=null,"no decoded output");
            return r;
        }finally{
            if(decoder!=null)decoder.release();
            extractor.release();
        }
    }

    static void compare(JSONObject output,String tag,Live a,Live b,boolean sub,boolean audio)throws Exception{
        Result x=decode(a,sub,audio),y=decode(b,sub,audio);
        boolean same=x.packets==y.packets && x.buffers==y.buffers && x.times.equals(y.times)
            && x.codec.equals(y.codec) && x.format.equals(y.format);
        output.put(tag+"_decoder",y.codec);
        output.put(tag+"_format",y.format);
        output.put(tag+"_inputs",y.packets);
        output.put(tag+"_outputs",y.buffers);
        output.put(tag+"_bytes",y.bytes);
        if(audio){
            boolean pcm=x.bytes==y.bytes && MessageDigest.isEqual(x.pcm.digest(),y.pcm.digest());
            output.put("pcm_equal",pcm);
            same&=pcm;
        }else{
            same&=x.buffers==x.packets && y.buffers==y.packets;
        }
        output.put(tag,same);
    }
    // Same callback interface as OfflinePlayer. Compare every timestamp and
    // count, while intentionally keeping RGB data and digests out of receipts.
    private native void frames(byte[] data,int offset,int length,boolean primary);
    private final ArrayList<Long> stamps=new ArrayList<>();
    private int width,height,angle,duration;
    private boolean good=true;
    public boolean addFrame(int[] rgb,int w,int h,int turn,int at,int total){
        if(stamps.isEmpty()){width=w;height=h;angle=turn;duration=total;}
        good&=w>0 && h>0 && (long)w*h==rgb.length && width==w && height==h &&
              turn==angle && angle%90==0 && total==duration && at>=0 && at<=total &&
              (stamps.isEmpty() || at>=stamps.get(stamps.size()-1)) && stamps.size()<2048 &&
              (rgb[rgb.length/2]>>>24)==255;
        if(good)stamps.add((long)at);
        return good;
    }
    static PlaybackProbe play(Live x,boolean sub){
        PlaybackProbe p=new PlaybackProbe();
        p.frames(x.data,sub?x.second:x.video,sub?x.sub:x.main,!sub);
        return p;
    }
    static void nativeCompare(JSONObject output,String tag,Live a,Live b,boolean sub)throws Exception{
        PlaybackProbe x=play(a,sub),y=play(b,sub);
        boolean same=x.good && y.good && !x.stamps.isEmpty() && x.stamps.equals(y.stamps) &&
                x.duration==y.duration && x.width==y.width && x.height==y.height && x.angle==y.angle;
        output.put(tag+"_decoder","libluma.so / OfflinePlayer.frames");
        output.put(tag+"_monitor",y.width+"x"+y.height);
        output.put(tag+"_inputs",x.stamps.size());
        output.put(tag+"_outputs",y.stamps.size());
        output.put(tag,same);
    }
    public static void main(String[] args)throws Exception{
        JSONObject report=new JSONObject();
        try{
            DataInputStream s=new DataInputStream(new BufferedInputStream(System.in));
            Live a=PlatformProbe.read(s),b=PlatformProbe.read(s);
            report.put("main10_advertised",Class.forName("studio.luma.live.OfflinePlayer")
                .getDeclaredMethod("supportsMain10").invoke(null));
            need((a.sub==0)==(b.sub==0),"secondary mismatch");
            boolean app=args.length>1 && args[0].equals("decoder");
            if(app){
                System.load(args[1]+"/libluma.so");
                System.load(args[1]+"/libplaycheck.so");
            }
            report.put("video_route",app?"apk_native":"android_mediacodec");
            for(String k:new String[]{"audio","main","sub"}){
                if(k.equals("sub")&&a.sub==0)continue;
                try{
                    if(app&&!k.equals("audio"))nativeCompare(report,k,a,b,k.equals("sub"));
                    else compare(report,k,a,b,k.equals("sub"),k.equals("audio"));
                }
                catch(Throwable err){report.put(k+"_error",err.getClass().getSimpleName()+" "+err.getMessage());}
            }
        }catch(Throwable err){report.put("error",err.getClass().getSimpleName()+" "+err.getMessage());}
        System.out.println(report.toString());
    }
}
