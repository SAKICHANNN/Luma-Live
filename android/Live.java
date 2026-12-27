package studio.luma.live;

import java.nio.charset.StandardCharsets;
import java.nio.ByteBuffer;
import java.util.Arrays;
import java.util.regex.*;
import java.util.HashSet;
import java.io.ByteArrayInputStream;
import javax.xml.parsers.SAXParserFactory;
import org.xml.sax.SAXException;
import org.xml.sax.helpers.DefaultHandler;

/** Only accepts the observed OLive v2 JPEG, MPF and jxrs layout. */
final class Live {
    final byte[] data;
    final int mpf, base, gain, video, main, sub, second, head, end, sizePos;
    static final Pattern ENTRY=Pattern.compile("\\{\"length\":([0-9]+),\"name\":\"([a-zA-Z.]+)\",\"offset\":([0-9]+),\"version\":1\\}");
    static void require(boolean yes) {
        if(!yes) throw new IllegalArgumentException("不支持此实况格式，或文件不完整");
    }
    static int u16(byte[] a,int p) {
        require(p>=0 && p<=a.length-2);
        return ((a[p]&255)<<8)|(a[p+1]&255);
    }
    static int header(byte[] a){
        return header(a,0);
    }
    static int header(byte[] a,int start){
        require(u16(a,start)==0xffd8);
        int i=start+2;
        while((u16(a,i)&0xfff0)==0xffe0){
            int n=u16(a,i+2);require(n>=2);i+=2+n;
        }
        require(u16(a,i)==0xffdb);
        return i;
    }
    static final String XMP="http://ns.adobe.com/xap/1.0/\0";
    static void xml(byte[] data,int start,int end){
        String block=ascii(data,start,end-start);
        int x=block.indexOf(XMP);
        require(x>=4 && x==block.lastIndexOf(XMP));
        x+=start;
        int p=x+XMP.length(),limit=x-2+u16(data,x-2);
        require(u16(data,x-4)==0xffe1 && p<limit && limit<=end);
        String body=ascii(data,p,limit-p);
        require(!body.contains("<!DOCTYPE")&&!body.contains("<!ENTITY")&&!body.contains("\0"));
        try{
            SAXParserFactory f=SAXParserFactory.newInstance();f.setNamespaceAware(true);
            f.newSAXParser().parse(new ByteArrayInputStream(data,p,limit-p),new DefaultHandler(){
                @Override public org.xml.sax.InputSource resolveEntity(String id,String system)throws SAXException{
                    throw new SAXException("External references are disabled");
                }
            });
        }catch(Exception e){throw new IllegalArgumentException("照片的 XMP 信息不完整，已跳过");}
    }
    static String ascii(byte[] a,int start,int size){
        require(start>=0 && size>=0 && start<=a.length-size);
        return new String(a,start,size,StandardCharsets.ISO_8859_1);
    }
    static int number(Matcher m){
        require(m.find());return Integer.parseInt(m.group(1));
    }
    Live(byte[] a){
        require(a!=null && a.length>=256 && a.length<=80000000);
        data=a;
        ByteBuffer b=ByteBuffer.wrap(a);
        head=header(a);
        xml(a,0,head);
        String xml=ascii(a,0,head);
        mpf=xml.indexOf("MPF\0MM\0*");
        require(mpf>0 && mpf+86<=head && xml.lastIndexOf("MPF\0MM\0*")==mpf && xml.contains("OpCamera:OLivePhotoVersion=\"2\""));
        base=mpf+4+b.getInt(mpf+78);
        gain=b.getInt(mpf+74);
        require(base>head && base<a.length && gain>0 && gain<a.length-base);
        video=base+gain;
        require(u16(a,base-2)==0xffd9 && u16(a,base)==0xffd8 && u16(a,video-2)==0xffd9);
        int gainHead=header(a,base);
        require(gainHead<video);
        xml(a,base,gainHead);
        require(ascii(a,base,Math.min(2048,gain)).contains("hdrgm:GainMapMax="));
        Matcher m=Pattern.compile("Item:Length=\"([0-9]+)\"").matcher(xml);
        require(number(m)==0 && number(m)==gain && number(m)==a.length-video && !m.find());
        main=number(Pattern.compile("OpCamera:VideoLength=\"([0-9]+)\"").matcher(xml));
        require(main>12 && main<=a.length-video-13 && ascii(a,video+4,8).equals("ftypmp42"));
        int tail=video+main, n=a.length;
        require(b.getInt(tail)==n-tail && ascii(a,n-9,5).equals("\0jxrs"));
        end=n-Integer.reverseBytes(b.getInt(n-4));
        require(end>tail && end<n-9 && n-end<8192);
        String toc=ascii(a,end,n-9-end);
        Matcher entry=ENTRY.matcher(toc);
        int pos=1, movie=0, digits=0, marker=0;
        java.util.TreeMap<Integer,Integer> spans=new java.util.TreeMap<>();
        HashSet<String> names=new HashSet<>();
        require(toc.startsWith("[") && toc.endsWith("]"));
        while(entry.find()){
            require(entry.start()==pos && (pos==1 || toc.charAt(pos-1)==','));
            pos=entry.end()+1;
            int len=Integer.parseInt(entry.group(1)), off=Integer.parseInt(entry.group(3));
            String name=entry.group(2);
            require(names.add(name) && off>=len && len>0 && off<=end-tail && spans.put(end-off,len)==null);
            if(name.equals("live.subVideo")){require(off==len);movie=len;}
            if(name.equals("live.subVideoSize")){digits=len;marker=end-off;}
            if(name.equals("private.emptyspace"))require(len==4 && end-off==tail);
        }
        require(pos==toc.length() && names.containsAll(Arrays.asList("capture.mode","fb.param","hdr.transform.data","master.mode.preset.info","private.emptyspace","watermark.device")));
        int next=tail;
        for(int start:spans.keySet()){require(start==next);next+=spans.get(start);}
        require(next==end && names.size()==(movie==0?6:8));
        sub=movie;second=end-sub;sizePos=sub>0?marker:end;
        if(sub!=0)require(digits>0 && sizePos+digits==second && sub>12 && ascii(a,second+4,8).equals("ftypmp42") && ascii(a,sizePos,digits).equals(sub+"\0"));
    }
    static byte[] latin(String s){return s.getBytes(StandardCharsets.ISO_8859_1);}
    static void same(byte[] a,int start,byte[] b,int offset,int n){
        require(start>=0 && offset>=0 && n>=0 && start<=a.length-n && offset<=b.length-n);
        for(int i=0;i<n;i++)require(a[start+i]==b[offset+i]);
    }
    int[] spans(){return new int[]{base,gain,main,sub,second};}

    // Rebuild only XMP lengths, MPF entries, the secondary length field and the
    // jxrs directory. All other extension bytes are opaque and must survive.
    Live assemble(byte[][] changed,int[] stats){
        int[] old=spans(), sizes=new int[4], starts={0,base,video,second};
        byte[][] src=new byte[4][];
        for(int i=0;i<4;i++){
            sizes[i]=changed[i]==null?old[i]:changed[i].length;
            require(sizes[i]==stats[6+i] && sizes[i]<=old[i]);
            src[i]=changed[i]==null?data:changed[i];
            if(changed[i]!=null)starts[i]=0;
        }
        same(data,0,src[0],starts[0],head);
        int tail=video+main;
        byte[] digits=sub==0?new byte[0]:latin(sizes[3]+"\0");
        int delta=sizes[3]+digits.length-(end-sizePos);
        Matcher entries=ENTRY.matcher(ascii(data,end,data.length-9-end));
        StringBuilder toc=new StringBuilder("[");
        while(entries.find()){
            int len=Integer.parseInt(entries.group(1)), off=Integer.parseInt(entries.group(3))+delta;
            String name=entries.group(2);
            if(name.equals("live.subVideo")){len=sizes[3];off=len;}
            if(name.equals("live.subVideoSize"))len=digits.length;
            if(toc.length()>1)toc.append(',');
            toc.append("{\"length\":").append(len).append(",\"name\":\"").append(name)
               .append("\",\"offset\":").append(off).append(",\"version\":1}");
        }
        byte[] index=latin(toc.append("]\0jxrs").toString());
        int footer=end-tail+delta+index.length+4;
        int[] directory={0,sizes[1],sizes[2]+footer};
        int x=ascii(data,0,head).indexOf("http://ns.adobe.com/xap/1.0/")-2;
        require(x>2 && u16(data,x-2)==0xffe1);
        int stop=x+u16(data,x);
        require(stop<=mpf && stop>x+2);
        String xml=ascii(data,x+2,stop-x-2);
        Matcher lengths=Pattern.compile("Item:Length=\"[0-9]+\"").matcher(xml);
        StringBuffer sb=new StringBuffer();
        int k=0;
        while(lengths.find()){require(k<3);lengths.appendReplacement(sb,"Item:Length=\""+directory[k++]+"\"");}
        lengths.appendTail(sb);require(k==3);
        byte[] xmp=latin(sb.toString().replaceFirst("OpCamera:VideoLength=\"[0-9]+\"","OpCamera:VideoLength=\""+sizes[2]+"\""));
        require(xmp.length+2<=65535);
        int shift=xmp.length+2-(stop-x), primary=sizes[0]+shift, j=mpf+shift;
        int total=primary+sizes[1]+directory[2];
        if(total>=data.length)throw new IllegalArgumentException("当前设置不会缩小文件，请降低目标或调整保留项");
        ByteBuffer out=ByteBuffer.allocate(total);
        out.put(data,0,x).putShort((short)(xmp.length+2)).put(xmp).put(src[0],stop,sizes[0]-stop);
        out.putInt(j+58,primary).putInt(j+74,sizes[1]).putInt(j+78,primary-j-4);
        out.put(src[1],starts[1],sizes[1]).put(src[2],starts[2],sizes[2]).putInt(footer);
        out.put(data,tail+4,sizePos-tail-4).put(digits).put(src[3],starts[3],sizes[3]);
        out.put(index).putInt(Integer.reverseBytes(index.length+4));
        require(!out.hasRemaining());
        Live check=new Live(out.array());
        require(check.base==primary && check.gain==sizes[1] && check.main==sizes[2] && check.sub==sizes[3]);
        require(check.head==head+shift && check.mpf==j && out.getInt(j+58)==primary);
        same(data,tail+4,check.data,check.video+check.main+4,sizePos-tail-4);
        same(src[0],head,check.data,check.head,sizes[0]-head);
        same(src[1],starts[1],check.data,check.base,sizes[1]);
        same(src[2],starts[2],check.data,check.video,sizes[2]);
        same(src[3],starts[3],check.data,check.second,sizes[3]);
        return check;
    }
    // All bytes starting at the gain map are identical. No XMP length changes.
    byte[] replace(byte[] jpeg){
        int skip=header(jpeg),size=head+jpeg.length-skip;
        require(u16(jpeg,jpeg.length-2)==0xffd9);
        if(size>=base)throw new IllegalArgumentException("原图已经很小，未生成副本");
        byte[] result=new byte[size+data.length-base];
        System.arraycopy(data,0,result,0,head);
        System.arraycopy(jpeg,skip,result,head,jpeg.length-skip);
        System.arraycopy(data,base,result,size,data.length-base);
        ByteBuffer.wrap(result).putInt(mpf+58,size).putInt(mpf+78,size-mpf-4);
        Live check=new Live(result);
        require(check.base==size && check.main==main && check.sub==sub);
        return result;
    }
}
