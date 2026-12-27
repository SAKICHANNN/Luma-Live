package studio.luma.live;

import android.app.AlertDialog;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.DialogInterface;
import android.content.SharedPreferences;
import android.text.InputType;
import android.view.Gravity;
import android.widget.*;
import java.io.*;
import java.util.*;

import static studio.luma.live.Codec.*;
import static studio.luma.live.Recipe.*;

/** One page of the existing settings editor. Loading only changes the draft. */
final class LibraryPage {
    private final Home h;
    private final Tuner tuner;
    private final LinearLayout body;
    private final SharedPreferences store;
    private final ArrayList<String[]> stock=new ArrayList<>();
    private static final String KEY="named-045";
    private String storedText(){
        return store.getString(store.contains(KEY)?KEY:"named","");
    }
    private Book book=new Book(),undo;
    private boolean mine,readable=true;
    private int first;
    private String feedback="",query="";
    private static final int PAGE=6;

    LibraryPage(Tuner t){
        h=t.h;tuner=t;body=t.body;
        store=h.getSharedPreferences("lumaBook",Home.MODE_PRIVATE);
        try{book=Book.stored(storedText());}
        catch(RuntimeException err){readable=false;}
        try(BufferedReader f=new BufferedReader(new InputStreamReader(h.getAssets().open("measured.tsv"),"UTF-8"))){
            String line;
            while((line=f.readLine())!=null){
                String[] fields=line.split("\t",-1);
                if(fields.length!=14 || fromShare(fields[1])==null)throw new IOException();
                for(int k=2;k<=4;k++)Integer.parseInt(fields[k]);
                for(int k=10;k<=13;k++)Integer.parseInt(fields[k]);
                stock.add(fields);
            }
            if(stock.size()!=15)throw new IOException();
        }catch(IOException|RuntimeException e){stock.clear();}
    }
    private void refresh(boolean personal,String message){
        if(personal!=mine)query="";
        mine=personal;first=0;feedback=message;
        tuner.page(3);
    }
    private void message(String text){
        Toast.makeText(h,text,Toast.LENGTH_SHORT).show();
    }
    private void take(String name,String code){
        int[] v=fromShare(code);
        if(v==null){message("方案损坏，未载入");return;}
        tuner.o=v;tuner.page(0);
        message("已载入「"+name+"」，请核对设置");
    }
    private void save(Book next,boolean removed){
        if(!readable)throw new IllegalArgumentException("原清单未能读取，已停止写入");
        String before=book.text();
        if(next.text().equals(before))return;
        try{
            if(!before.equals(storedText()))throw new IOException();
            if(!store.edit().putString(KEY,next.text()).commit()){
                store.edit().putString(KEY,before).commit();
                throw new IOException();
            }
            undo=removed?book:null;book=next;
        }catch(IOException|RuntimeException e){
            readable=false;
            throw new IllegalArgumentException("保存失败或清单已变化，请重新打开方案库");
        }
    }
    private void copy(String value,boolean names){
        try{
            ClipboardManager cm=h.getSystemService(ClipboardManager.class);
            cm.setPrimaryClip(ClipData.newPlainText("Luma",value));
            message(names?"清单已复制，包含方案名称":"已复制方案码");
        }catch(RuntimeException e){message("系统剪贴板暂不可用");}
    }
    private interface Accept{void read(String text);}
    private void prompt(String title,String placeholder,String start,String action,boolean lines,Accept accept){
        EditText text=new EditText(h);
        text.setInputType(InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS|
                (lines?InputType.TYPE_TEXT_FLAG_MULTI_LINE:0));
        text.setTextSize(lines?14:16);text.setTextColor(Home.INK);
        text.setMaxLines(lines?5:1);text.setSingleLine(!lines);
        text.setHint(placeholder);text.setContentDescription(title+"输入");text.setText(start);
        if(!lines)text.setSelectAllOnFocus(true);
        // Validate the actual length on submit. Never silently truncate a paste.
        LinearLayout box=h.stack(false);
        box.setPadding(h.dp(22),h.dp(6),h.dp(22),h.dp(4));
        h.add(box,text,lines?106:54,0);
        if(lines)h.add(box,h.label("每行一套。相同方案会跳过，任一行有误则整份不导入。",13,false),-2,5);
        ScrollView container=new ScrollView(h);container.addView(box);
        AlertDialog modal=new AlertDialog.Builder(h).setTitle(title).setView(container)
            .setPositiveButton(action,null).setNegativeButton("取消",null).create();
        modal.setOnShowListener(d->modal.getButton(DialogInterface.BUTTON_POSITIVE).setOnClickListener(v->{
            try{accept.read(text.getText().toString());modal.dismiss();}
            catch(IllegalArgumentException e){text.setError(e.getMessage());text.requestFocus();}
        }));
        modal.show();
    }
    private void remember(){
        String key=share(tuner.o);
        if(fromShare(key)==null){message("先检查设置，至少允许压缩一项");return;}
        int found=book.find(key);
        if(found>=0){rename(found);return;}
        prompt("保存当前方案","输入名称，最多 32 个字符","","保存",false,name->{
            Book.Item item=new Book.Item(name,key);
            save(book.merge(item.line()),false);
            query="";mine=true;first=(book.items.size()-1)/PAGE*PAGE;
            feedback="已保存「"+item.name+"」";tuner.page(3);
        });
    }
    private void rename(int n){
        Book.Item item=book.items.get(n);
        prompt("重命名方案","输入名称，最多 32 个字符",item.name,"确定",false,name->{
            save(book.rename(n,name),false);mine=true;query="";first=n/PAGE*PAGE;
            feedback="已保存「"+book.items.get(n).name+"」";tuner.page(3);
        });
    }
    private void paste(){
        prompt("导入清单","粘贴方案码或带名称的清单","","导入",true,raw->{
            int old=book.items.size();
            save(book.merge(raw),false);
            int count=book.items.size()-old;
            query="";mine=true;first=count>0?old/PAGE*PAGE:0;
            feedback=count==0?"方案已存在，清单未改动":"已加入 "+count+" 套，重复方案已跳过";
            tuner.page(3);
        });
    }
    private boolean matches(String s){
        return s.toLowerCase(Locale.ROOT).contains(query.toLowerCase(Locale.ROOT));
    }
    private String labelFor(int[] v){
        String size=v[MODE]==2?"按画质":sizeLabel(v)+(v[MODE]==1?" 上限":"");
        return size+"  ·  "+geometry(v)+(polish(v)?"  ·  余量精修":"")+"  ·  "+speeds[v[SPEED]]+"编码";
    }
    private void row(int n,boolean personal){
        String[] detail=personal?null:stock.get(n);
        Book.Item item=personal?book.items.get(n):new Book.Item(detail[0],detail[1]);
        int[] v=item.values();
        boolean current=Arrays.equals(v,tuner.o);
        LinearLayout card=h.panel();h.add(body,card,-2,10);
        LinearLayout head=h.stack(true);h.add(card,head,-2,0);
        TextView title=h.label(item.name,16,true);if(current)title.setTextColor(Home.BLUE);
        h.add(head,title,-2,0);
        Button load=h.button(current?"当前":"载入",x->take(item.name,item.code));
        load.setContentDescription("载入 "+item.name);h.style(load,true);
        head.addView(load,h.dp(64),h.dp(45));
        if(!personal){
            h.add(card,h.label(detail[9],13,false),-2,5);
            String summary=String.format(Locale.ROOT,"平均 %.3f  ·  最大 %.3f MB",Integer.parseInt(detail[2])/1e6,
                    Integer.parseInt(detail[3])/1e6);
            TextView bytes=h.label(summary,14,true);bytes.setTextColor(Home.BLUE);h.add(card,bytes,-2,6);
            int[] parts=new int[4];int total=0;
            for(int i=0;i<parts.length;i++){parts[i]=Integer.parseInt(detail[10+i]);total+=parts[i];}
            Home.Allocation mix=h.new Allocation(parts,total);
            mix.setContentDescription(String.format(Locale.ROOT,
                "主图 %.2f MB，增益图 %.2f MB，主视频 %.2f MB，副视频 %.2f MB",
                parts[0]/1e6,parts[1]/1e6,parts[2]/1e6,parts[3]/1e6));
            h.add(card,mix,7,9);
            h.add(card,h.label("主图 "+detail[5]+" dB  ·  HDR "+detail[6]+" EV\n主视频 "+detail[7]+"  ·  副视频 "+detail[8]+
                    ("0".equals(detail[4])?"":"\n高于目标 "+detail[4]+" / 7 张"),12,false),-2,4);
        }else{
            h.add(card,h.label(labelFor(v),13,false),-2,6);
            String mode=v[MODE]==2?"CRF ":"QP ≤ ";
            h.add(card,h.label("主图 "+v[PHOTO]+"  ·  增益 "+v[GAIN]+"  ·  "+mode+v[VIDEO]+
                (v[LOCKED]==0?"":"  ·  锁定 "+Integer.bitCount(v[LOCKED])+" 项"),13,false),-2,4);
            LinearLayout actions=h.stack(true);h.add(card,actions,-2,8);
            Button copy=h.button("复制码",x->copy(item.code,false));
            Button rename=h.button("重命名",x->rename(n));
            Button remove=h.button("移出",x->{
                try{
                    save(book.remove(n),true);feedback="已移出「"+item.name+"」";
                    tuner.page(3);
                }catch(IllegalArgumentException e){message(e.getMessage());}
            });
            copy.setContentDescription("复制方案码 "+item.name);
            rename.setContentDescription("重命名 "+item.name);
            remove.setContentDescription("移出 "+item.name);
            h.add(actions,copy,44,0);h.add(actions,rename,44,5);h.add(actions,remove,44,5);
        }
    }
    void show(){
        tuner.choices(new String[]{"实测  "+stock.size(),"我的  "+book.items.size()},mine?1:0,
                i->refresh(i==1,""));
        if(!readable)tuner.note("清单未能读取，写入已停用。可继续选择实测方案。");
        if(mine && !readable)return;
        if(!feedback.isEmpty()){
            TextView result=h.label(feedback,14,true);result.setTextColor(Home.BLUE);
            result.setAccessibilityLiveRegion(android.view.View.ACCESSIBILITY_LIVE_REGION_POLITE);
            h.add(body,result,-2,10);
        }
        if(mine && undo!=null){
            h.add(body,h.button("撤销移出",x->{
                try{save(undo,false);refresh(true,"已恢复");}
                catch(IllegalArgumentException e){message(e.getMessage());}
            }),46,6);
        }
        LinearLayout actions=h.stack(true);h.add(body,actions,-2,10);
        if(readable){
            int found=book.find(share(tuner.o));
            h.add(actions,h.button(found<0?"存当前方案":"已存 · 改名",x->remember()),46,0);
        }
        h.add(actions,h.button(query.isEmpty()?"查找方案":"清除查找",x->{
            if(!query.isEmpty()){query="";refresh(mine,"");return;}
            prompt("查找方案","名称、体积或像素","","查找",false,s->{if(s.length()>64)throw new IllegalArgumentException("查找内容请控制在 64 字以内");query=s.trim();refresh(mine,"");});
        }),46,6);
        if(mine){
            LinearLayout clips=h.stack(true);h.add(body,clips,-2,7);
            h.add(clips,h.button("导入清单",x->paste()),46,0);
            Button all=h.button("复制全部",x->copy(book.text(),true));h.enable(all,!book.items.isEmpty());
            h.add(clips,all,46,6);
            tuner.note("可存 128 套。复制全部时会带上名称，单独复制方案码只含参数。");
        }else{
            tuner.note(stock.isEmpty()?"无法读取内置清单。":"同组 7 张实拍。色条依次为主图、增益图、主视频、副视频。载入后可微调。");
        }
        if(!query.isEmpty())tuner.note("查找「"+query+"」");
        ArrayList<Integer> selection=new ArrayList<>();
        for(int i=0;i<(mine?book.items.size():stock.size());i++){
            String[] row=mine?null:stock.get(i);
            Book.Item item=mine?book.items.get(i):new Book.Item(row[0],row[1]);
            if(matches(item.name+" "+labelFor(item.values())))selection.add(i);
        }
        if(selection.isEmpty()){
            tuner.note(query.isEmpty()?"尚未收藏方案，可先保存当前设置或粘贴清单。":"没有匹配的方案。");
            return;
        }
        int step=mine?PAGE:15;
        if(first>=selection.size()||!mine)first=(selection.size()-1)/step*step;
        if(selection.size()>step)pages(selection.size());
        for(int i=first;i<Math.min(first+step,selection.size());i++)row(selection.get(i),mine);
        if(selection.size()>step)pages(selection.size());
        if(!mine)tuner.note("照片 PSNR 与视频 SSIM 越高越好，HDR 亮度误差越低越好。实测最大值只覆盖这 7 张。");
    }
    private void pages(int n){
        LinearLayout line=h.stack(true);h.add(body,line,-2,10);
        Button prev=h.button("上一页",x->{first-=PAGE;tuner.page(3);});h.enable(prev,first>0);
        Button next=h.button("下一页",x->{first+=PAGE;tuner.page(3);});h.enable(next,first+PAGE<n);
        TextView pos=h.label((first/PAGE+1)+" / "+((n+PAGE-1)/PAGE),14,true);pos.setGravity(Gravity.CENTER);
        h.add(line,prev,44,0);h.add(line,pos,-2,0);h.add(line,next,44,0);
    }
}
