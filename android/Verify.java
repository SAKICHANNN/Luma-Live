package studio.luma.live;
import java.io.*;
import java.nio.file.*;
import javax.imageio.*;
import java.util.*;
public class Verify {
 public static void main(String[] args)throws Exception{
  int count=0,dual=0;
  for(String s:Files.readAllLines(Paths.get(args[0]))){
   byte[] data=Files.readAllBytes(Paths.get(s));
   Live x=new Live(data);
   ByteArrayOutputStream out=new ByteArrayOutputStream();
   ImageIO.write(ImageIO.read(new ByteArrayInputStream(data,0,x.base)),"jpeg",out);
   Live y=new Live(x.replace(out.toByteArray()));
   if(!Arrays.equals(data,x.base,data.length,y.data,y.base,y.data.length))throw new AssertionError();
   if(ImageIO.read(new ByteArrayInputStream(y.data))==null)throw new AssertionError();
   try{new Live(Arrays.copyOf(data,data.length-1));throw new AssertionError();}catch(IllegalArgumentException expected){}
   count++;if(x.sub>0)dual++;
  }
  System.out.println(count+" verified, "+dual+" dual");
 }
}
