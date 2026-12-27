package studio.luma.live;

import java.math.BigDecimal;
import java.util.Locale;
import static studio.luma.live.Codec.*;

/** Pure recipe helpers. UI, batch and the native adapter use one set of values. */
final class Recipe {
    static final String[] names={"主图","HDR 增益图","主视频","副视频"};
    static final String[] modes={"接近目标","严格上限","按画质"};
    static final String[] speeds={"快速","均衡","精细"};
    static final String[] styles={"均衡","重照片","重实况","重增益"};
    static final int[][] shares={{46,19,76},{32,18,76},{56,22,76},{40,29,80}};
    static final int[] min={500000,0,0,40,40,12,10,5,0,0,1,0,0,0,0,0,0};
    static final int[] max={64000000,2,15,100,100,51,90,60,95,2,8,95,7,8192,5,999999,99999};
    static String sizeLabel(int[] o){
        return o[RATIO]==0?number(o[TARGET])+" MB":o[RATIO]+"%";
    }
    static int[] decode(String saved){
        try{
            String[] fields=saved.split(",");
            int[] opt=defaults();
            if(fields.length!=opt.length && fields.length!=14 && fields.length!=12 && fields.length!=11)return opt;
            if(fields.length<=12)opt[ADAPTIVE]=0;
            for(int i=0;i<fields.length;i++){
                opt[i]=Integer.parseInt(fields[i]);
                if(opt[i]<min[i]||opt[i]>max[i])return defaults();
            }
            if(opt[MAIN]>0 && opt[MAIN]<10)return defaults();
            if(opt[RATIO]>0 && opt[RATIO]<5)return defaults();
            if(!SizeRule.valid(opt) || (polish(opt) && fields.length!=17))return defaults();
            return opt;
        }catch(RuntimeException e){return defaults();}
    }
    static String serialize(int[] opt){
        StringBuilder s=new StringBuilder();
        int length=polish(opt)||SizeRule.active(opt)?17:opt[ADAPTIVE]==0 && opt[EDGE]==0?12:14;
        for(int i=0;i<length;i++){if(i>0)s.append(',');s.append(opt[i]);}
        return s.toString();
    }
    // Keep the v4-v6 wire representation byte-for-byte. Bit 0 enables adaptive
    // tables, bit 1 controls HDR reduction, bit 2 opts into a second budget pass.
    static boolean polish(int[] opt){return (opt[ADAPTIVE]&4)!=0;}
    static boolean canPolish(int[] opt){
        return (opt[MODE]==0||opt[MODE]==1) && (opt[LOCKED]&3)!=3;
    }
    static void jpeg(int[] opt,int preset){
        if(preset<0 || preset>2 || (preset==2&&!canPolish(opt)))
            throw new IllegalArgumentException("请选择按体积压缩，并解锁主图或增益图");
        opt[ADAPTIVE]=(opt[ADAPTIVE]&2)|(preset==2?5:preset);
    }
    static int[][] jpegTrials(int[] base){
        if(!canPolish(base))throw new IllegalArgumentException("按体积压缩并解锁主图或增益图后，可比较三种编码");
        int[][] out={base.clone(),base.clone(),base.clone()};
        for(int i=0;i<3;i++)jpeg(out[i],i);
        return out;
    }
    static boolean fitHdr(int[] opt){return (opt[ADAPTIVE]&2)!=0;}
    static void originalSize(int[] o){SizeRule.fixed(o,0);}
    static String share(int[] opt){
        return (polish(opt)?"LUMA7/":SizeRule.active(opt)?"LUMA6/":fitHdr(opt)?"LUMA5/":opt[ADAPTIVE]==0 && opt[EDGE]==0?"LUMA3/":"LUMA4/")+serialize(opt);
    }
    static int[] fromShare(String raw){
        if(raw==null||raw.length()>100)return null;
        String s=raw.trim();
        if(!s.startsWith("LUMA3/") && !s.startsWith("LUMA4/") && !s.startsWith("LUMA5/") && !s.startsWith("LUMA6/") && !s.startsWith("LUMA7/"))return null;
        int[] read=decode(s.substring(6));
        return read[LOCKED]!=15 && read[TARGET]%1000==0 && share(read).equals(s)?read:null;
    }
    static int parseSize(String s){
        s=s.trim().replace(',','.');
        if(!s.matches("(?:[0-9]{1,2}(?:[.][0-9]{0,3})?|[.][0-9]{1,3})"))return 0;
        int n=new BigDecimal(s).movePointRight(6).intValueExact();
        return n>=min[TARGET]&&n<=max[TARGET]?n:0;
    }
    static int splitBudget(String gigabytes,String count){
        String raw=gigabytes.trim().replace(',','.');
        if(!raw.matches("[0-9]{1,5}(?:[.][0-9]{1,6})?") || !count.trim().matches("[0-9]{1,7}"))return 0;
        int n=Integer.parseInt(count.trim());
        if(n<1)return 0;
        long step=new BigDecimal(raw).movePointRight(6).longValueExact()/n;
        return step<500 || step>64000?0:(int)step*1000;
    }
    static String geometry(int[] o){
        return SizeRule.label(o)+(fitHdr(o)?"  ·  高光优化":"");
    }
    static String number(int n){
        return BigDecimal.valueOf(n,6).stripTrailingZeros().toPlainString();
    }
    static String mb(int n){return String.format(Locale.ROOT,"%.2f MB",n/1e6);}
    static void mode(int[] opt,int next){
        if((opt[MODE]==2)!=(next==2)){
            opt[PHOTO]=next==2?90:72;opt[GAIN]=next==2?92:76;opt[VIDEO]=next==2?22:41;
        }
        opt[MODE]=next;
        if(!canPolish(opt))opt[ADAPTIVE]&=3;
    }
    static void style(int[] opt,int style){
        opt[MOTION]=shares[style][0];opt[HDR]=shares[style][1];opt[GAIN]=shares[style][2];
        opt[MAIN]=0;
    }
    static String summary(int[] o){
        String s=modes[o[MODE]]+"  ·  "+speeds[o[SPEED]]+"编码";
        if(SizeRule.resizing(o))s+="  ·  "+geometry(o);
        if(polish(o))s+="  ·  余量精修";
        return s+(o[LOCKED]==0?"":"  ·  锁定 "+Integer.bitCount(o[LOCKED])+" 项");
    }
    // Keep a single file budget, the user's geometry and locks while trying
    // the three existing allocations. No file is written by planning a trial.
    static int[][] splitTrials(int[] base){
        if(base[MODE]==2)throw new IllegalArgumentException("按画质模式没有固定体积");
        int[][] plans={base.clone(),base.clone(),base.clone()};
        style(plans[0],1);style(plans[1],0);style(plans[2],2);
        return plans;
    }
    private static int[] moveQuality(int[] base,int step){
        int[] o=base.clone();
        if((o[LOCKED]&1)==0)o[PHOTO]=Math.max(40,Math.min(100,o[PHOTO]+step*5));
        if((o[LOCKED]&2)==0)o[GAIN]=Math.max(40,Math.min(100,o[GAIN]+step*5));
        if((o[LOCKED]&12)!=12)o[VIDEO]=Math.max(12,Math.min(51,o[VIDEO]-step*4));
        return o;
    }
    // Each candidate starts from the original recipe including its locks and allocation.
    // Sort size targets at the edges so neither end of the slider creates duplicates.
    static int[][] trials(int[] base){
        int[][] result={base.clone(),base.clone(),base.clone()};
        if(base[MODE]==2){
            result[0]=moveQuality(base,-1);
            result[2]=moveQuality(base,1);
            if(java.util.Arrays.equals(result[0],base)){
                result[1]=result[2];result[2]=moveQuality(base,2);
            }
            if(java.util.Arrays.equals(result[2],base)){
                result[1]=result[0];result[0]=moveQuality(base,-2);
            }
            return result;
        }
        int field=base[RATIO]==0?TARGET:RATIO;
        int step=field==RATIO?10:Math.min(4000000,Math.max(250000,(base[TARGET]+1500)/3000*1000));
        int current=base[field],lo=field==RATIO?5:min[field],hi=max[field];
        if(current==lo)result[1][field]=lo+step;
        if(current==hi)result[1][field]=hi-step;
        result[0][field]=Math.max(lo,result[1][field]-step);
        result[2][field]=Math.min(hi,result[1][field]+step);
        return result;
    }
    // Include the requested long edge when it actually reduces the photo.
    // Store the exact setting, but deduplicate by the even output dimension.
    static int[][] pixelTrials(int[] base,PhotoSize source){
        if(!SizeRule.active(base))return pixelTrials(base,source.longer());
        int[] local=SizeRule.resolve(base,source);
        int[][] result=pixelTrials(local,source.longer());
        // Preserve the requested rule when adopting its own trial.
        for(int i=0;i<3;i++){
            if(result[i][EDGE]==local[EDGE])result[i]=base.clone();
            // Resolving a no-op rule deliberately skips gain reconstruction.
            // Comparison sizes can still reduce this same photo.
            else if(result[i][EDGE]>0&&result[i][EDGE]<source.longer())result[i][ADAPTIVE]=base[ADAPTIVE];
        }
        return result;
    }
    static int[][] pixelTrials(int[] base,int longest){
        if(SizeRule.active(base))throw new IllegalArgumentException("请先读取本张照片尺寸");
        if((base[LOCKED]&3)!=0)throw new IllegalArgumentException("请先解锁主图和 HDR 增益图");
        if(longest<=1282 || longest>8192)throw new IllegalArgumentException("原片尺寸不足以对照三档");
        int largest=(longest-1)&~1;
        int mid=Math.min(2560,largest),small=Math.min(1920,mid-2);
        if(mid<2560){
            mid=Math.min(mid,Math.max(1282,((longest*4/5)&~1)));
            small=Math.min(mid-2,Math.max(1280,((longest*3/5)&~1)));
        }
        int edge=base[EDGE];
        if(edge>=1280 && edge<longest){
            if((edge&~1)<mid)small=edge;
            else mid=edge;
        }
        int[][] out={base.clone(),base.clone(),base.clone()};
        out[0][EDGE]=small;
        out[1][EDGE]=mid;
        originalSize(out[2]);
        return out;
    }
    static String trialLabel(int[] o){
        return o[MODE]==2?"按画质":sizeLabel(o)+(o[MODE]==1?" 上限":"");
    }
    static int lockedSize(int[] opt,Live source){
        if(source==null)return 0;
        int[] lengths=source.spans();
        int bytes=source.data.length;
        for(int i=0;i<4;i++)if((opt[LOCKED]&(1<<i))==0)bytes-=lengths[i];
        return bytes;
    }
}
