package studio.luma.live;

import java.util.Arrays;
import static studio.luma.live.Codec.*;

/** Pure checks. Runs both on the host and against the installed code on ART. */
public final class PolishProbe {
    static void require(boolean condition,String why){
        if(!condition)throw new AssertionError(why);
    }
    static String wire(int[] o){
        StringBuilder b=new StringBuilder("LUMA7/");
        for(int i=0;i<o.length;i++){
            if(i>0)b.append(',');
            b.append(o[i]);
        }
        return b.toString();
    }
    static void test(int[] o,boolean good,boolean extra){
        int[] backup=o.clone();
        require(SizeRule.valid(o)==good,"flag validity");
        String code=wire(o);
        int[] recovered=Recipe.fromShare(code);
        boolean accept=good&&extra&&o[LOCKED]!=15;
        require((recovered!=null)==accept,"version "+code);
        if(accept){
            require(Arrays.equals(o,recovered)&&code.equals(Recipe.share(o)),"round trip");
            require(Recipe.fromShare(code.replace("LUMA7","LUMA6"))==null,"v6 label");
            require(Recipe.fromShare(code.substring(0,code.lastIndexOf(',')))==null,"truncation");
            require(Recipe.fromShare(code+",0")==null,"unbound suffix");
            require(Recipe.fromShare(code.substring(0,6)+"0"+code.substring(6))==null,"noncanonical");
            int[] v=o.clone();
            Recipe.mode(v,2);
            require(!Recipe.polish(v)&&Recipe.fitHdr(v)==Recipe.fitHdr(o),"explicit quality clears only polish");
            Recipe.mode(v,0);
            require(!Recipe.polish(v),"no silent opt in");
            Recipe.jpeg(v,2);
            Recipe.originalSize(v);
            require(v[ADAPTIVE]==5&&!SizeRule.resizing(v),"no HDR resize without geometry");
            require(Arrays.equals(v,Recipe.fromShare(Recipe.share(v))),"reset geometry");
            if(SizeRule.active(o)){
                int[] noOp=SizeRule.resolve(o,new PhotoSize(1920,1440));
                require(noOp[ADAPTIVE]==5&&noOp[EDGE]==0,"no-op");
                int[][] px=Recipe.pixelTrials(o,new PhotoSize(1920,1440));
                require(Recipe.polish(px[0])&&Recipe.polish(px[1])&&Recipe.polish(px[2]),"no-op: budget pass");
                require(Arrays.equals(px[2],o),"keep the user's rule for adoption");
                int[] actual=SizeRule.resolve(px[2],new PhotoSize(1920,1440));
                require(!Recipe.fitHdr(actual)&&Recipe.polish(actual)&&Recipe.fitHdr(px[0])==Recipe.fitHdr(o),"resize-only bit");
            }
        }
        if(good&&o[LOCKED]!=15){
            boolean enabled=o[MODE]!=2&&(o[LOCKED]&3)!=3;
            if(enabled){
                int[][] rows=Recipe.jpegTrials(o);
                require(rows.length==3,"trials");
                for(int i=0;i<rows.length;i++){
                    int[] expected=o.clone();expected[ADAPTIVE]=(o[ADAPTIVE]&2)|(i==2?5:i);
                    require(Arrays.equals(expected,rows[i])&&Arrays.equals(expected,Recipe.fromShare(Recipe.share(rows[i]))),"trial settings");
                }
                rows[0][TARGET]=1000000;
                require(rows[1][TARGET]==o[TARGET]&&rows[2][TARGET]==o[TARGET],"detached trials");
            }else{
                boolean rejected=false;
                try{Recipe.jpegTrials(o);}catch(IllegalArgumentException e){rejected=true;}
                require(rejected,"invalid comparison");
            }
        }
        require(Arrays.equals(backup,o),"source recipe changed");
    }
    public static void main(String[] args){
        int cases=0, accepted=0;
        for(int m=0;m<3;m++)for(int f=-1;f<=8;f++)for(int l=0;l<16;l++)for(int k=0;k<3;k++){
            int[] o=defaults();
            o[MODE]=m;o[ADAPTIVE]=f;o[LOCKED]=l;
            if(k==1)o[EDGE]=2560;
            else if(k==2){o[RULE]=SizeRule.ROTATE;o[FIRST]=2560;o[SECOND]=1920;}
            boolean extra=f==5||f==7;
            boolean valid=(f>=0&&f<=3||extra&&m!=2&&(l&3)!=3)
                    && (k==0?(f&2)==0:(l&3)==0);
            test(o,valid,extra);cases++;
            if(valid&&extra)accepted++;
        }
        require(cases==1440&&accepted==56,"coverage "+accepted);
        System.out.println("PASS "+cases+" "+accepted);
    }
}
