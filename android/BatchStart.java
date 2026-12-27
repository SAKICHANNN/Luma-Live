package studio.luma.live;

import android.app.Dialog;
import android.content.res.ColorStateList;
import android.graphics.Color;
import android.graphics.drawable.ColorDrawable;
import android.graphics.drawable.GradientDrawable;
import android.view.*;
import android.widget.*;

/** A single scrolling body keeps the scope, opt-ins and explanations together.
 * The action bar never scrolls away, including when the window is resized. */
final class BatchStart {
    private final Home h;
    private final Dialog dialog;
    private boolean answered;

    static void show(Home home, LinearLayout controls, String plan,
                     Runnable trial, Runnable cancel, Runnable publish){
        new BatchStart(home, controls, plan, trial, cancel, publish);
    }

    private BatchStart(Home home, LinearLayout controls, String plan,
                       Runnable trial, Runnable cancel, Runnable publish) {
        h=home;
        dialog=new Dialog(h,android.R.style.Theme_Material_Light_Dialog_NoActionBar);
        LinearLayout panel=h.stack(false);
        GradientDrawable glow=new GradientDrawable(GradientDrawable.Orientation.TL_BR,
            new int[]{0xffddf5ff,0xffe8edff,0xfff9eefb});
        glow.setCornerRadius(h.dp(27));
        glow.setStroke(h.dp(1),Color.WHITE);
        panel.setBackground(glow);
        String title="批量处理 "+h.items.size()+" 张";
        dialog.setTitle(title);

        LinearLayout titleRow=h.stack(true);
        TextView heading=h.label(title,21,true);
        heading.setAccessibilityHeading(true);
        titleRow.addView(heading,new LinearLayout.LayoutParams(0,-2,1));
        Button back=action("取消",false,cancel);
        back.setMinWidth(h.dp(70));
        titleRow.addView(back,new LinearLayout.LayoutParams(-2,-2));
        h.add(panel,titleRow,-2,0);

        ScrollView scroll=new ScrollView(h);
        scroll.setVerticalFadingEdgeEnabled(true);
        scroll.setFadingEdgeLength(h.dp(8));
        scroll.setClipToPadding(false);
        scroll.setPadding(0,h.dp(8),0,h.dp(8));
        panel.addView(scroll,new LinearLayout.LayoutParams(-1,0,1));
        LinearLayout body=h.stack(false);
        scroll.addView(body);
        LinearLayout info=h.panel();
        TextView summary=h.label(plan,16,true);
        summary.setTextColor(Home.BLUE);
        h.add(info,summary,-2,0);
        h.add(info,h.label("处理全部选片。预检筛选只影响查看，原片有变化时请重新预检。",13,false),-2,7);
        h.add(body,info,-2,1);

        h.add(body,h.label("先试算，或直接另存",16,true),-2,15);
        h.add(body,h.label("只试算会计算体积，之后可以挑选另存。直接另存会向 Pictures/Luma 添加副本，跳过已核对的同一原片和方案。",14,false),-2,5);
        h.add(body,h.label("两种方式都保留原片。处理时请保持应用在前台。",14,true),-2,6);

        controls.setBackground(h.glass(false));
        controls.setPadding(h.dp(12),h.dp(7),h.dp(12),h.dp(13));
        for(int n=0;n<controls.getChildCount();n++){
            View item=controls.getChildAt(n);
            if(item instanceof CheckBox){
                CheckBox choice=(CheckBox)item;
                choice.setMinHeight(h.dp(48));choice.setSingleLine(false);
                choice.setButtonTintList(new ColorStateList(
                    new int[][]{{android.R.attr.state_checked},{}},
                    new int[]{Home.BLUE,0xff547096}));
            }else if(item instanceof TextView){
                item.setPadding(h.dp(9),0,h.dp(3),h.dp(3));
            }
        }
        h.add(body,controls,-2,13);
        h.add(body,h.label("重新选片会清空单张设置。重试过的照片须恢复同一方案才能续做，进度记录无法保证全局去重。",13,false),-2,11);
        LinearLayout actions=h.stack(true);
        h.add(actions,action("只试算",true,trial),-2,0);
        h.add(actions,action("开始另存",false,publish),-2,9);
        h.add(panel,actions,-2,7);
        dialog.setContentView(panel);
        dialog.getWindow().setBackgroundDrawable(new ColorDrawable(Color.TRANSPARENT));
        dialog.getWindow().setDimAmount(.34f);
        dialog.setOnCancelListener(d->{if(!answered){answered=true;cancel.run();}});
        dialog.show();
        new Sheet(h,dialog,panel,null,null,null);
        // No default positive action. Focus belongs to the scrollable body.
        scroll.requestFocus();
    }
    private Button action(String title,boolean primary,Runnable callback){
        Button button=h.button(title,v->{
            if(answered||!dialog.isShowing())return;
            answered=true;
            dialog.dismiss();
            if(!h.isFinishing()&&!h.isDestroyed())callback.run();
        });
        button.setSingleLine(false);h.style(button,primary);button.setMinHeight(h.dp(48));
        button.setPadding(h.dp(12),h.dp(8),h.dp(12),h.dp(8));
        return button;
    }
}
