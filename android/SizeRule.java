package studio.luma.live;

import java.math.BigDecimal;
import java.util.Locale;
import static studio.luma.live.Codec.*;

/** A size rule is resolved for the current input, never for the whole batch.
 * Units are whole pixels, thousandths of a percent, or thousandths of a MP.
 * Dimensions follow JPEG storage order. No orientation inference or cropping.
 */
final class SizeRule {
    static final int BOX=1, SHORT=2, SCALE=3, PIXELS=4, ROTATE=5;
    static boolean active(int[] o){return o.length==17&&o[RULE]!=0;}
    static boolean resizing(int[] o){return o[EDGE]!=0||active(o);}
    static void fixed(int[] o,int cap){
        if(o.length==17)o[RULE]=o[FIRST]=o[SECOND]=0;
        o[EDGE]=cap;
        if(cap==0)o[ADAPTIVE]&=5;
    }
    static boolean valid(int[] o){
        if(o.length!=14&&o.length!=17)return false;
        int a=o[ADAPTIVE];
        if(a<0 || (a>3 && ((a!=5 && a!=7) || !Recipe.canPolish(o))))return false;
        if((o[LOCKED]&3)!=0&&resizing(o))return false;
        if(!active(o))return (o.length==14||o[FIRST]==0&&o[SECOND]==0)&&
            (o[EDGE]==0?(a&2)==0:o[EDGE]>=1280&&o[EDGE]<=8192);
        if(o[EDGE]!=0||o[FIRST]<1)return false;
        int v=o[FIRST],b=o[SECOND];
        switch(o[RULE]){
            case BOX:case ROTATE:return v<=99999&&b>=1&&b<=99999;
            case SHORT:return v<=99999&&b==0;
            case SCALE:return v<=100000&&b==0;
            case PIXELS:return v<=999999&&b==0;
            default:return false;
        }
    }
    static int parse(String input,boolean fraction){
        String s=input.trim().replace(',','.');
        if(!fraction)return s.matches("[0-9]{1,5}")?Integer.parseInt(s):0;
        if(!s.matches("(?:[0-9]{1,3}(?:[.][0-9]{1,3})?|[.][0-9]{1,3})"))return 0;
        return new BigDecimal(s).movePointRight(3).intValueExact();
    }
    static String decimal(int n){return BigDecimal.valueOf(n,3).stripTrailingZeros().toPlainString();}
    static String label(int[] o){
        if(!active(o))return o[EDGE]==0?"原分辨率":"长边 ≤ "+o[EDGE]+" px";
        switch(o[RULE]){
            case ROTATE:return "随横竖 ≤ "+o[FIRST]+" × "+o[SECOND];
            case BOX:return "宽高 ≤ "+o[FIRST]+" × "+o[SECOND];
            case SHORT:return "短边 ≤ "+o[FIRST]+" px";
            case SCALE:return "长边 "+decimal(o[FIRST])+"%";
            default:return "像素 ≤ "+decimal(o[FIRST])+" MP";
        }
    }
    static boolean fits(int[] o,PhotoSize original,PhotoSize p){
        switch(o[RULE]){
            case ROTATE:return (p.w<=o[FIRST]&&p.h<=o[SECOND])||(p.w<=o[SECOND]&&p.h<=o[FIRST]);
            case BOX:return p.w<=o[FIRST]&&p.h<=o[SECOND];
            case SHORT:return Math.min(p.w,p.h)<=o[FIRST];
            case SCALE:return (long)p.longer()*100000<=(long)original.longer()*o[FIRST];
            case PIXELS:return (long)p.w*p.h<=(long)o[FIRST]*1000;
            default:throw new IllegalArgumentException("不支持的尺寸设置");
        }
    }
    static int cap(int[] o,PhotoSize src){
        if(!valid(o))throw new IllegalArgumentException("尺寸与锁定冲突或超出范围");
        if(!active(o))return o[EDGE];
        if(src.w<32||src.h<32||src.longer()>8192||((src.w|src.h)&1)!=0||(long)src.w*src.h>27000000)
            throw new IllegalArgumentException("原片不支持尺寸换算，请保留原分辨率");
        if(fits(o,src,src))return 0;
        int low=640,high=src.longer()/2-1,best=0;
        while(low<=high){
            int step=(low+high)/2;
            PhotoSize p=src.fit(step*2);
            if(fits(o,src,p)){best=step*2;low=step+1;}else high=step-1;
        }
        if(best==0||Math.min(src.fit(best).w,src.fit(best).h)<32)
            throw new IllegalArgumentException("本张无法满足尺寸，缩图长边至少 1280 px，短边至少 32 px");
        return best;
    }
    static int[] resolve(int[] o,PhotoSize src){
        if(!active(o))return o;
        int[] resolved=o.clone();
        fixed(resolved,cap(o,src));
        return resolved;
    }
    static String preview(int[] o,PhotoSize before){
        int bound=cap(o,before);
        PhotoSize p=before.fit(bound);
        return "本张   "+before+"   →   "+p+"\n增益图 "+p.w/2+" × "+p.h/2+
            "   ·   保留 "+String.format(Locale.ROOT,"%.1f%%",100.0*p.w*p.h/((long)before.w*before.h))+" 像素";
    }
}
