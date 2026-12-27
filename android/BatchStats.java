package studio.luma.live;

import java.util.HashSet;
import java.util.Locale;

/** Receipts for both rehearsal and export. Counts refer to completed work only. */
final class BatchStats {
    final int total;
    final boolean trial;
    final HashSet<String> processed=new HashSet<>();
    int finished,skipped,failed,over,missed,recovered,attention=-1;
    int reused;
    int smallest=Integer.MAX_VALUE,largest;
    long original,output,elapsed;
    private long excess;
    private final StringBuilder trouble=new StringBuilder();
    private final StringBuilder exceed=new StringBuilder();
    private String unconfirmed;
    String scope;
    static String bytes(long n){return String.format(Locale.ROOT,"%,d 字节",n);}
    BatchStats(int total,boolean trial){this.total=total;this.trial=trial;}
    void record(int index,String id,int before,int after,int[] recipe){
        finished++;original+=before;output+=after;
        smallest=Math.min(smallest,after);largest=Math.max(largest,after);
        if(trial)processed.add(id);
        int limit=recipe[Codec.MODE]==0?Codec.target(recipe,before):Integer.MAX_VALUE;
        if(after>limit){
            if(attention<0)attention=index;
            excess+=after-limit;
            if(over++<8)exceed.append("\n第 ").append(index+1).append(" 张  ·  ")
                .append(bytes(after)).append("，超出 ").append(bytes(after-limit));
        }
    }
    void error(int index,String message){
        if(attention<0)attention=index;
        if(failed++<10)trouble.append("\n第 ").append(index+1).append(" 张  ·  ").append(message);
    }
    void uncertain(int index,String message){
        // This terminal outcome takes priority over earlier warnings, even
        // when the list of ordinary errors is already full.
        attention=index;
        failed++;
        unconfirmed="第 "+(index+1)+" 张  ·  "+message;
    }
    int rest(){return total-finished-skipped-failed;}
    String title(boolean cancelled){
        return (unconfirmed!=null?"第 "+(attention+1)+" 张待确认  ·  ":cancelled?"已停止  ·  ":"")+(trial?"试算通过 ":"已保存 ")+finished+" 张"+
            (skipped>0?"，重复 "+skipped+" 张":"");
    }
    String details(){
        StringBuilder text=new StringBuilder();
        if(unconfirmed!=null)text.append(unconfirmed).append("\n\n");
        if(scope!=null)text.append(scope).append("\n编号按原选片顺序。\n");
        if(trial)text.append("本轮未保存照片，未读写续做记录。\n");
        if(trial&&finished>0)text.append("可从通过项中筛选另存。重新选片、改设置或重开应用后需重新试算。\n");
        if(finished>0){
            text.append(String.format(Locale.ROOT,
                "原片 %.2f MB  →  副本 %.2f MB\n平均 %.3f MB  ·  减少 %.1f%%\n范围 %.3f 至 %.3f MB\n",
                original/1e6,output/1e6,output/(finished*1e6),100.0*(1.-(double)output/original),
                smallest/1e6,largest/1e6));
            if(trial)text.append("另存会额外占用副本空间，原片仍在。\n");
        }
        text.append("未通过 ").append(failed).append(unconfirmed==null?" 张":" 张（含 1 张待确认）")
            .append("  ·  未处理 ").append(rest()).append(" 张\n")
            .append("超出近似目标 ").append(over).append(" 张");
        if(over>0)text.append("，合计多 ").append(bytes(excess)).append(exceed)
            .append(over>8?"\n仅列出前 8 张超标明细":"");
        if(recovered>0)text.append("\n复核并沿用此前保存的副本 ").append(recovered).append(" 张");
        if(reused>0)text.append("\n另存时复用已核对的试算结果 ").append(reused).append(" 张");
        if(missed>0)text.append("\n续做记录有 ").append(missed).append(" 次读写失败，请检查存储空间");
        text.append(String.format(Locale.ROOT,"\n本轮耗时 %.1f 秒（含暂停）",elapsed/1000.0));
        text.append(trouble);
        if(failed-(unconfirmed==null?0:1)>10)text.append("\n其他失败仅列出前 10 项");
        return text.toString();
    }
}
