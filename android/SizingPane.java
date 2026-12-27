package studio.luma.live;

import android.app.AlertDialog;
import android.content.DialogInterface;
import android.text.InputType;
import android.view.Gravity;
import android.view.WindowManager;
import android.widget.*;
import static studio.luma.live.Codec.*;
import static studio.luma.live.SizeRule.*;

/** Inline part of Tuner. Changes affect only its working copy until Apply. */
final class SizingPane {
    private final Tuner t;
    private final Home h;
    private final int[] o;
    private final int[] order={SCALE,SHORT,BOX,PIXELS};
    static final class Draft {
        final int[] owner;
        final int[][] values={{2560,0},{2560,1920},{1440,0},{75000,0},{6000,0}};
        boolean rotate;
        int last=SCALE;
        Draft(int[] o){owner=o;}
        void capture(){
            if(owner[EDGE]!=0)values[0][0]=owner[EDGE];
            if(!active(owner))return;
            last=owner[RULE];
            int slot=last==ROTATE?BOX:last;
            if(slot==BOX)rotate=last==ROTATE;
            values[slot][0]=owner[FIRST];
            values[slot][1]=owner[SECOND];
        }
    }
    final Draft draft;
    SizingPane(Tuner owner){
        t=owner;h=t.h;o=t.o;
        if(t.sizes==null||t.sizes.owner!=o)t.sizes=new Draft(o);
        draft=t.sizes;draft.capture();
    }
    void update(){
        int y=t.scroll.getScrollY();
        t.page(1);t.scroll.post(()->t.scroll.scrollTo(0,y));
    }
    void show(){
        t.choices(new String[]{"原分辨率","限制长边","逐张换算"},active(o)?2:o[EDGE]==0?0:1,k->{
            if(k==0)Recipe.originalSize(o);
            if(k==1)fixed(o,draft.values[0][0]);
            if(k==2&&!active(o))pick(draft.last);
            update();
        });
        if(!resizing(o)){
            t.note("保留照片的像素尺寸。需要缩图时可统一限长边，也可以按每张原片分别换算。");
            return;
        }
        if(active(o))rules();else capEntry();
        if(h.live!=null){
            TextView line;
            try{
                PhotoSize src=PhotoSize.of(h.live);
                String info=preview(o,src);
                boolean reduced=!src.same(src.fit(cap(o,src))),warn=false;
                if(Recipe.fitHdr(o)){
                    if(!reduced)info+="\n本张不缩小，高光优化不会生效。";
                    else if(BatchPlan.supports(h.live))info+="\n本张匹配高光优化所需的参数。";
                    else{warn=true;info+="\n本张参数不匹配，请切换至标准缩放。";}
                }
                line=h.label(info,13,true);
                line.setTextColor(warn?0xff893810:0xff184d72);
            }catch(IllegalArgumentException invalid){
                line=h.label(invalid.getMessage()+"，将跳过本张。",13,true);
                line.setTextColor(0xff893810);
            }
            line.setBackground(h.glass(false));line.setPadding(h.dp(13),h.dp(9),h.dp(13),h.dp(9));
            h.add(t.body,line,-2,9);
        }
        t.choices(new String[]{"标准缩放","高光优化"},Recipe.fitHdr(o)?1:0,k->{
            o[ADAPTIVE]=(o[ADAPTIVE]&5)|(k*2);update();
        });
        t.note(Recipe.fitHdr(o)?"仅在缩图时结合主图亮度重算增益图。限已验证的 Display P3 与 HDR 参数。不匹配时请选标准缩放。":
            "主图和增益图同步缩小，不裁剪、不放大，视频尺寸不变。只有实际缩小时才会应用高光优化。");
    }
    void capEntry(){
        final int[] values={1920,2560,3072};
        t.choices(new String[]{"1920","2560","3072"},o[EDGE]==1920?0:o[EDGE]==2560?1:o[EDGE]==3072?2:-1,
            k->{fixed(o,values[k]);update();});
        h.add(t.body,h.button("自定长边    "+o[EDGE]+" px    ›",v->
            Tuner.numeric(h,"长边上限",o[EDGE],1280,8192," px",n->{fixed(o,n);update();})),48,8);
    }
    void pick(int rule){
        if(rule==BOX&&draft.rotate)rule=ROTATE;
        if(o[RULE]==rule)return;
        int[] values=draft.values[rule==ROTATE?BOX:rule];
        o[EDGE]=0;o[RULE]=rule;o[FIRST]=values[0];o[SECOND]=values[1];
    }
    void rules(){
        int selected=0;
        for(int i=0;i<order.length;i++)if((o[RULE]==ROTATE?BOX:o[RULE])==order[i])selected=i;
        t.choices(new String[]{"比例","短边","宽高","像素数"},selected,k->{pick(order[k]);update();});
        if(o[RULE]==BOX||o[RULE]==ROTATE){
            LinearLayout row=h.stack(true);h.add(t.body,row,-2,8);
            entry(row,"宽度上限","宽",FIRST," px",99999,false);
            entry(row,"高度上限","高",SECOND," px",99999,false);
            CheckBox rotate=new CheckBox(h);
            rotate.setTextColor(Home.INK);rotate.setTextSize(14);
            rotate.setText("随横竖自动交换宽高上限");
            rotate.setChecked(o[RULE]==ROTATE);
            rotate.setOnCheckedChangeListener((b,checked)->{o[RULE]=checked?ROTATE:BOX;update();});
            h.add(t.body,rotate,h.flexible(rotate,46),3);
        }else if(o[RULE]==SHORT)entry(t.body,"短边上限","短边上限",FIRST," px",99999,false);
        else if(o[RULE]==SCALE)entry(t.body,"长边比例","原长边的",FIRST,"%",100000,true);
        else entry(t.body,"总像素上限","总像素上限",FIRST," MP",999999,true);
        String msg=o[RULE]==ROTATE?"较长的上限跟随照片长边，不旋转照片。":
            o[RULE]==BOX?"按文件像素方向同时限制宽和高。":
            o[RULE]==SCALE?"按每张照片的原始长边计算。50% 长边约为 25% 像素。":
            o[RULE]==SHORT?"按较短的一边限制横图和竖图。":"1 MP 为一百万像素，与文件体积 MB 不同。";
        t.note(msg+"长边取偶数，缩到 1280 px 仍不满足的照片会跳过。");
    }
    void entry(LinearLayout row,String title,String label,int field,String unit,int max,boolean fraction){
        String current=fraction?decimal(o[field]):Integer.toString(o[field]);
        Button b=h.button(label+"   "+current+unit+"   ›",v->{
            if(!fraction)Tuner.numeric(h,title,o[field],1,max,unit,n->{o[field]=n;update();});
            else prompt(title,current,unit,max,field);
        });
        b.setContentDescription("编辑"+title+"，当前 "+current+unit);
        b.setTextSize(o[RULE]==BOX||o[RULE]==ROTATE?13:14);
        h.add(row,b,h.flexible(b,48),row==t.body?8:field==FIRST?0:6);
    }
    void prompt(String title,String initial,String unit,int max,int field){
        EditText value=new EditText(h);
        value.setSingleLine();value.setTextSize(23);value.setGravity(Gravity.CENTER);
        value.setInputType(InputType.TYPE_CLASS_NUMBER|InputType.TYPE_NUMBER_FLAG_DECIMAL);
        value.setText(initial);value.setSelectAllOnFocus(true);
        LinearLayout host=h.stack(false);
        host.setPadding(h.dp(22),h.dp(6),h.dp(22),0);h.add(host,value,56,0);
        String guide="大于 0，最多 "+decimal(max)+unit+"，最多三位小数。";
        AlertDialog dialog=new AlertDialog.Builder(h).setTitle(title).setMessage(guide).setView(host)
            .setPositiveButton("确定",null).setNegativeButton("取消",null).create();
        dialog.setOnShowListener(v->{
            Button done=dialog.getButton(DialogInterface.BUTTON_POSITIVE);
            done.setOnClickListener(x->{
                int n=parse(value.getText().toString(),true);
                if(n<=0||n>max){value.setError(guide);return;}
                o[field]=n;dialog.dismiss();update();
            });
            value.setOnEditorActionListener((x,id,event)->{done.performClick();return true;});
            value.requestFocus();value.selectAll();
        });
        dialog.getWindow().setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_STATE_ALWAYS_VISIBLE);
        dialog.show();
    }
}
