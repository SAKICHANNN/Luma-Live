package studio.luma.live;

import java.io.*;
import java.util.*;

/** Private emulator harness. The entrypoint and its stdin protocol are excluded from the app. */
public final class Probe {
    public static void main(String[] args)throws Exception{
        if(args.length<1||args.length>2||(args.length==2&&!"--legacy14".equals(args[1])))throw new IOException();
        System.load(args[0]);
        DataInputStream in=new DataInputStream(new BufferedInputStream(System.in));
        DataOutputStream out=new DataOutputStream(new BufferedOutputStream(System.out));
        int count=in.readInt();
        if(count<1 || count>100)throw new IOException();
        for(int n=0;n<count;++n){
            int size=in.readInt(), cancelAt=in.readInt();
            int[] values=Codec.defaults();
            // Earlier runners send the 14 native/ratio fields. Newer
            // size-rule tests also send the three per-file fields.
            int fields=args.length==2?14:values.length;
            if(fields>values.length)throw new IOException();
            for(int i=0;i<fields;i++)values[i]=in.readInt();
            if(size<1 || size>80000000)throw new IOException();
            byte[] source=new byte[size];in.readFully(source);
            int[] events={0};
            long start=System.nanoTime();
            try {
                Live original=new Live(source);
                Codec result=new Codec(original,values,(i,p)->cancelAt<0 || ++events[0]<cancelAt);
                out.writeInt(result.output.data.length);
                out.writeLong((System.nanoTime()-start)/1000000);
                for(int v:result.stats)out.writeInt(v);
                out.write(result.output.data);
            }catch(Throwable e){
                byte[] why=(e.getClass().getSimpleName()+" "+e.getMessage()).getBytes("UTF-8");
                out.writeInt(-why.length);out.write(why);
            }
            out.flush();
        }
    }
}
