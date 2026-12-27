package studio.luma.live;

import java.math.BigDecimal;

/** Transient input only. A chosen step is an ordinary SizeRule.SCALE value. */
final class RetrySteps {
    private static IllegalArgumentException invalid(){
        return new IllegalArgumentException("请输入 2 至 6 个严格递减的百分比，每档 0.001 至 100，最多三位小数。");
    }
    static int[] parse(String input){
        if(input==null)throw invalid();
        // Do not trim arbitrary control characters. Preserve empty slash fields.
        String normalized=input.replaceAll("[\\x09-\\x0D \\u3000]+"," ")
                .replaceAll("^ | $","").replaceAll(" ?/ ?","/");
        String[] parts=normalized.split("[ /]",-1);
        if(parts.length<2||parts.length>6)throw invalid();
        int[] steps=new int[parts.length];
        for(int i=0;i<parts.length;i++){
            String s=parts[i];
            if(!s.matches("(?:[0-9]{1,3}(?:[.,][0-9]{1,3})?|[.,][0-9]{1,3})[%％]?"))throw invalid();
            if(s.endsWith("%")||s.endsWith("％"))s=s.substring(0,s.length()-1);
            int value=new BigDecimal(s.replace(',','.')).movePointRight(3).intValueExact();
            if(value<1||value>100000||i>0&&steps[i-1]<=value)throw invalid();
            steps[i]=value;
        }
        return steps;
    }
}
