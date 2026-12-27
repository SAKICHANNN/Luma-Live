package studio.luma.live;

import android.app.Dialog;
import android.view.*;
import android.widget.LinearLayout;

/** Keep actions in the current safe area while a dialog is open during a
 * rotation or a window-size change. Never recreate a pending edit or trial. */
final class Sheet implements View.OnLayoutChangeListener {
    final Home home;
    final Dialog d;
    final View frame,header,summary,smallReset;
    final LinearLayout panel;
    Sheet(Home h,Dialog dialog,LinearLayout root,View title,View info,View reset) {
        home=h;d=dialog;panel=root;header=title;summary=info;smallReset=reset;
        frame=h.getWindow().getDecorView();
        frame.addOnLayoutChangeListener(this);
        d.setOnDismissListener(v->frame.removeOnLayoutChangeListener(this));
        resize();
    }
    @Override public void onLayoutChange(View v,int l,int t,int r,int b,int ol,int ot,int or,int ob){
        if(d.isShowing())resize();
    }
    void resize(){
        int width=frame.getWidth(),height=frame.getHeight();
        if(width<=0 || height<=0)return;
        WindowInsets in=frame.getRootWindowInsets();
        int sides=0,bars=home.dp(56);
        if(in!=null){
            sides=in.getSystemWindowInsetLeft()+in.getSystemWindowInsetRight();
            bars=Math.max(bars,in.getSystemWindowInsetTop()+in.getSystemWindowInsetBottom());
        }
        boolean shortScreen=height-bars<home.dp(410);
        if(summary!=null)summary.setVisibility(shortScreen?View.GONE:View.VISIBLE);
        if(header!=null)header.setVisibility(shortScreen?View.GONE:View.VISIBLE);
        if(smallReset!=null)smallReset.setVisibility(shortScreen?View.VISIBLE:View.GONE);
        int vertical=home.dp(shortScreen?5:13),horiz=home.dp(shortScreen?12:16);
        panel.setPadding(horiz,vertical,horiz,vertical);
        int w=width-sides-home.dp(18),h=height-bars-home.dp(shortScreen?6:12);
        d.getWindow().setLayout(Math.min(Math.max(w,1),home.dp(shortScreen?700:510)),
            Math.min(Math.max(h,1),home.dp(834)));
    }
}
