package studio.luma.live;

import java.io.*;
import java.nio.charset.StandardCharsets;
import java.util.Arrays;
import static studio.luma.live.Codec.*;

/** Pipe only scalar settings and dimensions, without paths or photographs.
 * This class is never in the APK. All tested code is in the signed package.
 */
public final class RuleProbe {
    private static void verify(boolean test){
        if(!test)throw new IllegalStateException("inconsistent rule");
    }
    static void inspect()throws Exception{
        DataInputStream in=new DataInputStream(new BufferedInputStream(System.in));
        int size=in.readInt(),count=in.readInt();
        verify(size>0&&size<=80000000&&count>=1&&count<=256);
        byte[] source=new byte[size];
        in.readFully(source);
        java.security.MessageDigest sha=java.security.MessageDigest.getInstance("SHA-256");
        byte[] digest=sha.digest(source);
        Live file=new Live(source);
        PhotoSize original=PhotoSize.of(file);
        verify(original.w>0&&original.h>0);
        System.out.println(original.w+" "+original.h+" "+(file.sub>0?2:1)+" "+(BatchPlan.supports(file)?1:0));
        for(int i=0;i<count;i++){
            String text=in.readUTF();
            int[] o=Recipe.fromShare(text);
            verify(o!=null);
            BatchPlan p=new BatchPlan(i,o,file);
            verify(p.index==i&&p.dual==(file.sub>0)&&p.bytes==size&&p.note.length()>0&&p.goal.length()>0);
            int cap=-1;
            try{cap=SizeRule.cap(o,original);}
            catch(IllegalArgumentException ex){verify(p.state==BatchPlan.BLOCKED);}
            if(cap>=0)verify(original.same(original.fit(cap))!=p.smaller);
            System.out.println(p.state+" "+cap+" "+p.target+" "+(p.smaller?1:0));
            verify(text.equals(Recipe.share(o)));
        }
        verify(Arrays.equals(digest,sha.digest(source)));
        System.out.flush();
    }
    public static void main(String[] args)throws Exception{
        if(args.length==1&&args[0].equals("plan")){inspect();return;}
        if(args.length!=0)throw new IllegalArgumentException("stdin only");
        BufferedReader input=new BufferedReader(new InputStreamReader(System.in,StandardCharsets.US_ASCII));
        PrintWriter out=new PrintWriter(new BufferedWriter(new OutputStreamWriter(System.out,StandardCharsets.US_ASCII)));
        int count=0;
        for(String line;(line=input.readLine())!=null;){
            if(++count>16000||line.length()>250)throw new IllegalArgumentException("bad record");
            String[] part=line.split("\t",-1);
            if(part.length==2){
                out.println("integer "+SizeRule.parse(part[0],part[1].equals("1")));continue;
            }
            if(part.length!=8)throw new IllegalArgumentException("bad data");
            int[] opt=Recipe.fromShare(part[0]);
            if(opt==null){out.println("invalid");continue;}
            verify(part[0].equals(Recipe.share(opt))&&Arrays.equals(opt,Recipe.decode(Recipe.serialize(opt))));
            int[] backup=opt.clone();
            int width=Integer.parseInt(part[1]),height=Integer.parseInt(part[2]);
            PhotoSize p=new PhotoSize(width,height);
            int[] local;
            try{local=SizeRule.resolve(opt,p);}
            catch(IllegalArgumentException e){
                verify(Arrays.equals(opt,backup));out.println("skip");continue;
            }
            int edge=local[EDGE];
            verify(!SizeRule.active(local)&&SizeRule.valid(local)&&Arrays.equals(local,Recipe.fromShare(Recipe.share(local))));
            PhotoSize q=p.fit(edge);
            verify(SizeRule.preview(opt,p).contains(q.toString()));
            if((opt[LOCKED]&3)==0&&p.longer()>1282&&p.longer()<=8192){
                int[][] variants=Recipe.pixelTrials(opt,p);
                int last=0;
                boolean found=false;
                for(int[] v:variants){
                    verify((v[LOCKED]&opt[LOCKED])==opt[LOCKED]);
                    verify(Arrays.equals(v,Recipe.fromShare(Recipe.share(v))));
                    int longEdge=p.fit(SizeRule.cap(v,p)).longer();
                    verify(longEdge>last);
                    if(longEdge<p.longer())verify(v[ADAPTIVE]==opt[ADAPTIVE]);
                    if(longEdge==q.longer())found=true;
                    last=longEdge;
                }
                verify(found);
            }
            StringBuilder value=new StringBuilder(part[0]).append(" ").append(Recipe.share(local));
            value.append(" ").append(edge).append(" ").append(q.w).append(" ").append(q.h);
            if(opt[MODE]!=2){
                int[] sizes=new int[4];
                for(int i=0;i<4;i++)sizes[i]=Integer.parseInt(part[i+4]);
                Allocation a=new Allocation(opt,Integer.parseInt(part[3]),sizes);
                for(int s:a.component)value.append(" ").append(s);
                value.append(" ").append(a.reserve).append(" ").append(a.room).append(" ").append(a.budget);
            }
            verify(Arrays.equals(opt,backup));
            out.println(value);
        }
        if(count==0)throw new IOException("empty");
        out.flush();if(out.checkError())throw new IOException("output");
    }
}
