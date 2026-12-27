package studio.luma.live;

import static studio.luma.live.Codec.*;

/** Same first pass as native/codec.cpp. These are provisional allocations,
 * never candidate byte counts, upper bounds or simulated quality scores. */
final class Allocation {
    final int[] component=new int[4];
    final int budget,reserve,room;
    Allocation(int[] o,int bytes,int[] sizes){
        if(o[MODE]==2)throw new IllegalArgumentException("按画质时不分配体积");
        int extra=bytes;
        for(int i=0;i<4;i++)extra-=sizes[i];
        if(extra<0||sizes[2]<=0)throw new IllegalArgumentException("无法核对照片组成");
        reserve=extra+128;
        budget=o[RATIO]==0?o[TARGET]:Math.max(500000,Math.min(64000000,target(o,bytes)));
        double motion=o[MOTION]/100.0,hdr=o[HDR]/100.0;
        double main=sizes[3]==0?1:o[MAIN]>0?o[MAIN]/100.0:(double)sizes[2]/(sizes[2]+sizes[3]);
        double[] weight={(1-motion)*(1-hdr),(1-motion)*hdr,motion*main,motion*(1-main)};
        int available=budget-reserve;
        for(int i=0;i<4;i++)if(sizes[i]==0||(o[LOCKED]&(1<<i))!=0){
            weight[i]=0;
            available-=sizes[i];component[i]=sizes[i];
        }
        room=available;
        for(int pass=0;pass<4;pass++){
            double sum=0;
            for(double w:weight)sum+=w;
            if(sum<=0)break;
            boolean again=false;
            for(int i=0;i<4;i++)if(weight[i]>0){
                component[i]=Math.max(0,(int)Math.round(available*weight[i]/sum));
                if(component[i]>=sizes[i]){
                    component[i]=sizes[i];available-=sizes[i];weight[i]=0;
                    again=true;break;
                }
            }
            if(!again)break;
        }
    }
}
