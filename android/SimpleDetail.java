package studio.luma.live;

import android.app.Dialog;
import android.content.pm.ActivityInfo;
import android.graphics.Bitmap;
import android.graphics.Color;
import android.view.*;
import android.widget.*;

/** Read-only zoom. Movie playback remains a separate action on the photo. */
final class SimpleDetail {
    private SimpleDetail(){}
    private static Bitmap load(SimpleFiles files,SimpleBatch.Item item,boolean saved,int sample)throws Exception{
        return Imaging.preview(files.open(item,saved),sample);
    }
    static void open(Start h,SimpleFiles source,SimpleBatch.Item item,boolean output){
        if(h.dialog!=null||h.closed||h.stopped||h.background||h.isFinishing())return;
        FrameLayout view=new FrameLayout(h);
        Dialog d=Viewer.screen(h,view,output?"副本":"原片");
        TextView title=view.findViewWithTag("luma.compare.badge");
        TextView hint=h.label("正在打开照片…",14,false);
        hint.setGravity(Gravity.CENTER);hint.setTextColor(Color.WHITE);
        hint.setPadding(h.dp(15),h.dp(8),h.dp(15),h.dp(8));
        hint.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        FrameLayout.LayoutParams place=new FrameLayout.LayoutParams(-1,-2,Gravity.CENTER);
        view.addView(hint,place);
        d.show();
        h.worker.execute(()->{
            if(h.closed)return;
            long available=Runtime.getRuntime().maxMemory();
            int sample=available>=480_000_000L?1:available>=200_000_000L?2:4;
            Bitmap photo=null,other=null;
            for(int scale=sample;scale<=4&&photo==null;scale*=2){
                try{photo=load(source,item,output,scale);sample=scale;}
                catch(OutOfMemoryError low){/* fall back to a smaller display bitmap */}
                catch(Exception|LinkageError unsupported){break;}
            }
            if(output&&photo!=null){
                try{other=load(source,item,false,sample);}
                catch(Exception|OutOfMemoryError|LinkageError unavailable){/* the copy still opens */}
            }
            final Bitmap image=photo,original=other;
            h.runOnUiThread(()->{
                if(h.closed||h.stopped||h.dialog!=d||!d.isShowing()){
                    if(image!=null)image.recycle();
                    if(original!=null)original.recycle();
                    return;
                }
                if(image==null){hint.setText("无法打开"+(output?"副本":"原片")+"。"+SimplePage.openHelp(output));return;}
                boolean pair=original!=null;
                Viewer.Split zoom=new Viewer.Split(h,pair?original:image,pair?image:null);
                view.addView(zoom,0,new FrameLayout.LayoutParams(-1,-1));
                if(pair)title.setText("原片                 副本");
                Display screen=h.getWindow().getDecorView().getDisplay();
                boolean hdr=screen!=null&&screen.isHdr()&&Imaging.has(image)&&(!pair||Imaging.has(original));
                if(hdr)d.getWindow().setColorMode(ActivityInfo.COLOR_MODE_HDR);
                title.setBackgroundColor(0xa3090f1c);
                place.gravity=Gravity.BOTTOM|Gravity.CENTER_HORIZONTAL;
                place.bottomMargin=h.dp(72);hint.setLayoutParams(place);
                hint.setBackgroundColor(0x98090f1c);
                hint.setText(pair?"拖动分隔线对比，双指放大":output?"暂时无法对比，当前只显示副本":"双指放大，双击还原");
            });
        });
    }
}
