package studio.luma.live;

import java.util.*;
import static studio.luma.live.Recipe.*;

/** Local, immutable named recipes. Text contains only deliberate names and codes. */
final class Book {
    static final int LIMIT=128, LENGTH=32768;
    static final class Item {
        final String name,code;
        Item(String n,String c) {
            name=label(n);
            if(fromShare(c)==null || !c.equals(c.trim()))throw new IllegalArgumentException("方案码无效");
            code=c;
        }
        int[] values(){return fromShare(code);}
        String line(){return name+"\t"+code;}
    }
    static String label(String s) {
        if(s==null)throw new IllegalArgumentException("请输入名称");
        // Trim Unicode space separators consistently across Android and Windows.
        int a=0,b=s.length();
        while(a<b && Character.getType(s.charAt(a))==Character.SPACE_SEPARATOR)a++;
        while(b>a && Character.getType(s.charAt(b-1))==Character.SPACE_SEPARATOR)b--;
        String t=s.substring(a,b);
        if(t.isEmpty() || t.length()>32)throw new IllegalArgumentException("名称长度应在 1 到 32 之间");
        for(int i=0;i<t.length();) {
            int c=t.codePointAt(i);i+=Character.charCount(c);
            if(Character.isISOControl(c) || c>=0xd800 && c<=0xdfff ||
               c>=0x2028 && c<=0x202e || c>=0x2066 && c<=0x2069 || c==0xfeff || c==0xfffe || c==0xffff)
                throw new IllegalArgumentException("名称中有换行或不可见控制符");
        }
        return t;
    }
    final List<Item> items;
    Book(){this(new ArrayList<>());}
    private Book(ArrayList<Item> src){items=Collections.unmodifiableList(src);}
    static Book stored(String value) {
        if(value.isEmpty())return new Book();
        Book book=new Book().merge(value);
        if(!book.text().equals(value))throw new IllegalArgumentException("方案列表不完整");
        return book;
    }
    String text() {
        StringBuilder b=new StringBuilder();
        for(Item item:items){if(b.length()>0)b.append('\n');b.append(item.line());}
        return b.toString();
    }
    int find(String code){
        for(int i=0;i<items.size();i++)if(code.equals(items.get(i).code))return i;
        return -1;
    }
    Book merge(String text){
        if(text==null || text.length()>LENGTH)throw new IllegalArgumentException("清单过长，请分次导入");
        ArrayList<Item> next=new ArrayList<>(items);
        HashSet<String> codes=new HashSet<>();
        for(Item item:items)codes.add(item.code);
        String[] lines=text.replace("\r\n","\n").replace('\r','\n').split("\n",-1);
        int read=0;
        for(int i=0;i<lines.length;i++) {
            String row=lines[i];
            if(row.trim().isEmpty())continue;
            read++;
            String[] pair=row.split("\t",-1);
            Item item;
            try{
                if(pair.length>2)throw new IllegalArgumentException("每行只能放一套方案");
                String name=pair.length==1 || pair[0].isEmpty()?"方案 "+(next.size()+1):pair[0];
                item=new Item(name,pair[pair.length-1].trim());
            }catch(IllegalArgumentException e){
                throw new IllegalArgumentException("第 "+(i+1)+" 行"+e.getMessage()+"。清单未改动");
            }
            if(!codes.add(item.code))continue;
            if(next.size()>=LIMIT)throw new IllegalArgumentException("最多可存 128 套。清单未改动");
            next.add(item);
        }
        if(read==0)throw new IllegalArgumentException("请先粘贴方案码或清单");
        return new Book(next);
    }
    Book rename(int at,String name){
        ArrayList<Item> next=new ArrayList<>(items);
        next.set(at,new Item(name,next.get(at).code));
        return new Book(next);
    }
    Book remove(int at){
        ArrayList<Item> next=new ArrayList<>(items);
        next.remove(at);
        return new Book(next);
    }
}
