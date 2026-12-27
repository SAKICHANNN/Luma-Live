package studio.luma.live;

import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import static studio.luma.live.Codec.*;
import static studio.luma.live.Recipe.*;

/** Read-only planning. Results contain no bytes, URI, path, timestamp or GPS.
 * This checks the settings and container headers, not that an encode will fit.
 */
final class BatchPlan {
    static final int READY=0,CAUTION=1,BLOCKED=2;
    // Match the profile whitelist used by hdrfit::supported in native/gainfit.h.
    static final String COLOR="d0ebfc5bbfab1749053a304e200f0d1403f082603ea1ed7f3ec02d4201ca1e8a";
    static final String MAP="b51de386187a797e72db523e6563604ec4098e2497ad96dc34fe7d13d59f10c3";
    static boolean is(byte[] data,int at,int len,String expected){
        if(at<0||len<1||at>data.length-len)return false;
        try{
            MessageDigest digest=MessageDigest.getInstance("SHA-256");
            digest.update(data,at,len);
            byte[] value=digest.digest();
            for(int i=0;i<value.length;i++){
                int hi=Character.digit(expected.charAt(i*2),16),lo=Character.digit(expected.charAt(i*2+1),16);
                if((value[i]&255)!=hi*16+lo)return false;
            }
            return true;
        }catch(NoSuchAlgorithmException e){throw new IllegalStateException("无法检查增益图参数");}
    }
    static boolean supports(Live x){
        if(x.gain<666||Live.u16(x.data,x.base+664)!=0xffdb||!is(x.data,x.base,664,MAP))return false;
        int count=0;
        for(int p=2;p<x.head;){
            int n=Live.u16(x.data,p+2);
            if(n<2||p+2+n>x.head)return false;
            if(Live.u16(x.data,p)==0xffe2 && n>=14 && Live.ascii(x.data,p+4,12).equals("ICC_PROFILE\0")){
                if(n!=564||!is(x.data,p+4,n-2,COLOR))return false;
                count++;
            }
            p+=n+2;
        }
        return count==1;
    }
    static boolean noReduction(int[] opt,int budget,int bytes,boolean smaller){
        return opt[MODE]!=2&&!smaller&&budget>=bytes+128;
    }
    final int index;
    int state=READY,bytes,target;
    boolean smaller,dual;
    String goal="",description="",note="";
    BatchPlan(int ordinal,String problem){
        index=ordinal;
        issue(BLOCKED,problem);
    }
    void issue(int next,String problem){
        state=Math.max(state,next);
        if(!note.isEmpty())note+="。";
        note+=problem;
    }
    BatchPlan(int ordinal,int[] opt,Live x){
        index=ordinal;bytes=x.data.length;dual=x.sub!=0;
        PhotoSize src=PhotoSize.of(x);
        target=opt[MODE]==2?0:Codec.target(opt,bytes);
        goal=opt[MODE]==2?"按画质":modes[opt[MODE]]+" "+number(target)+" MB";
        description=src.toString();
        try{
            int cap=SizeRule.cap(opt,src);
            PhotoSize dst=src.fit(cap);
            smaller=!src.same(dst);
            if(smaller){
                description+="  →  "+dst;
                if(Math.min(dst.w,dst.h)<32)issue(BLOCKED,"尺寸过窄，请提高上限");
                PhotoSize g=PhotoSize.read(x.data,x.base,x.video);
                if(g.w*2!=src.w||g.h*2!=src.h)issue(BLOCKED,"增益图比例不匹配，请保留原分辨率");
                if(fitHdr(opt)&&!supports(x))issue(BLOCKED,"高光优化与本张参数不匹配，请选标准缩放");
            }else description+="  ·  保留原尺寸";
        }catch(IllegalArgumentException e){issue(BLOCKED,e.getMessage());}
        int present=dual?15:7;
        if((opt[LOCKED]&present)==present)issue(BLOCKED,"本张可用部分均已锁定，请至少解锁一项");
        if(opt[MODE]!=2){
            Allocation alloc=new Allocation(opt,bytes,x.spans());
            int reserved=alloc.budget-alloc.room;
            if(state==READY&&noReduction(opt,alloc.budget,bytes,smaller))
                issue(BLOCKED,"已小于目标，无需再次压缩。要继续减小可降低目标或缩图");
            else if(alloc.room<=0){
                if(opt[MODE]==1)issue(BLOCKED,"保留项及封装已占满上限，请提高目标或解除锁定");
                else issue(CAUTION,"锁定内容或预留已达目标，成品可能偏大");
            }else if(target<=reserved)issue(CAUTION,"目标接近锁定项与封装体积，建议先试算");
            else if(alloc.budget!=target)issue(CAUTION,"按比例计算的目标超出 0.5 至 64 MB 分配范围");
        }
        if(state==READY)note=(dual?"双视频":"单视频")+(smaller&&fitHdr(opt)?"  ·  匹配高光参数":"");
    }
}
