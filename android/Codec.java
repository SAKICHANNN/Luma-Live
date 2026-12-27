package studio.luma.live;

import java.util.Locale;

/** Java writer owns all container edits. JNI never receives a path or a writable URI. */
final class Codec {
    interface Observer {boolean progress(int part,int percent);}
    static final int TARGET=0,MODE=1,LOCKED=2,PHOTO=3,GAIN=4,VIDEO=5,MOTION=6,HDR=7,MAIN=8,SPEED=9,THREADS=10,RATIO=11,ADAPTIVE=12,EDGE=13,RULE=14,FIRST=15,SECOND=16;
    static int[] defaults(){return new int[]{3000000,0,0,72,76,41,46,19,0,1,4,0,1,0,0,0,0};}
    static int target(int[] opt,int bytes){
        if(opt[RATIO]==0||opt[MODE]==2)return opt[TARGET];
        Live.require(opt[RATIO]>=5&&opt[RATIO]<=95);
        return (int)((long)bytes*opt[RATIO]/100);
    }
    final Live output;
    // Source spans used by Live.assemble. Encoded size equality alone does not
    // prove that a component retained its original bitstream.
    final int intact;
    final int[] stats=new int[10];
    private static synchronized native byte[][] transform(byte[] source,int[] lengths,int[] options,int[] stats,Observer cb);
    Codec(Live source,int[] opt,Observer cb){
        if(!SizeRule.valid(opt))throw new IllegalArgumentException("尺寸或锁定设置不兼容");
        if(SizeRule.active(opt))opt=SizeRule.resolve(opt,PhotoSize.of(source));
        int limit=target(opt,source.data.length);
        int[] options=java.util.Arrays.copyOf(opt,13);
        options[11]=opt[ADAPTIVE];options[12]=opt[EDGE];
        if(opt[RATIO]!=0)options[TARGET]=Math.max(500000,Math.min(64000000,limit));
        if(!cb.progress(4,0))throw new IllegalArgumentException("已取消，未保存副本");
        byte[][] changed=transform(source.data,source.spans(),options,stats,cb);
        Live.require(changed!=null && changed.length==4);
        for(int i=0;i<4;i++)if((options[LOCKED]&(1<<i))!=0)Live.require(changed[i]==null);
        if(!cb.progress(4,80))throw new IllegalArgumentException("已取消，未保存副本");
        int mask=0;
        for(int i=0;i<4;i++)if(changed[i]==null)mask|=1<<i;
        intact=mask;
        output=source.assemble(changed,stats);
        if(opt[EDGE]>0)PhotoSize.finish(source,output,opt[EDGE]);
        if(options[MODE]==1 && output.data.length>limit)
            throw new IllegalArgumentException(String.format(Locale.ROOT,
                "按当前画质需 %.3f MB，超出上限。未保存，请提高上限或调整保留项。",output.data.length/1e6));
        if(!cb.progress(4,100))throw new IllegalArgumentException("已取消，未保存副本");
    }
}
