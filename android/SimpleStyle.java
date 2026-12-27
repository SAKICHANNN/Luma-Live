package studio.luma.live;

import android.content.res.ColorStateList;
import android.graphics.*;
import android.graphics.drawable.*;
import android.view.*;
import android.widget.*;

/** Shared optical rhythm and tap targets for the regular flow. */
class SimpleStyle {
    static final int INK=0xff152643, SOFT=0xff425678, BLUE=0xff2454d2, GREEN=0xff03725f;
    static final int CLEAR=0, GLASS=1, ACTION=2;
    final Start h;
    SimpleStyle(Start home){h=home;}
    int dp(int px){return h.dp(px);}
    LinearLayout col(){return h.stack(false);}
    LinearLayout row(){return h.stack(true);}
    void block(LinearLayout parent,View view,int gap){
        LinearLayout.LayoutParams p=new LinearLayout.LayoutParams(-1,-2);
        p.topMargin=dp(gap);parent.addView(view,p);
    }
    void fixed(LinearLayout parent,View view,int width,int height,int gap){
        LinearLayout.LayoutParams p=new LinearLayout.LayoutParams(width<0?width:dp(width),height<0?height:dp(height));
        p.topMargin=dp(gap);p.gravity=Gravity.CENTER;
        parent.addView(view,p);
    }
    void weighted(LinearLayout parent,View v,int gap){
        LinearLayout.LayoutParams p=new LinearLayout.LayoutParams(0,-2,1);
        p.leftMargin=dp(gap);parent.addView(v,p);
    }
    void space(LinearLayout parent,int min,float weight){
        parent.addView(new Space(h),new LinearLayout.LayoutParams(-1,dp(min),weight));
    }
    TextView label(String text,int size,int color,boolean heavy){
        TextView t=h.label(text,size,heavy);
        t.setTextColor(color);
        t.setGravity(Gravity.CENTER);
        t.setIncludeFontPadding(false);
        t.setLineSpacing(dp(4),1);
        if(!heavy)t.setTypeface(Typeface.create("sans-serif",Typeface.NORMAL));
        return t;
    }
    TextView heading(String text){
        TextView v=label(text,28,INK,true);
        v.setAccessibilityHeading(true);
        return v;
    }
    GradientDrawable glass(int radius){
        GradientDrawable g=new GradientDrawable(GradientDrawable.Orientation.TL_BR,
                new int[]{0xfaffffff,0xaff7faff,0xcafefeff});
        g.setStroke(dp(1),0xfaffffff);
        g.setCornerRadius(dp(radius));
        return g;
    }
    Button button(String text,int kind,Runnable run){
        final long ticket=h.surface;
        Button b=h.button(text,v->{if(h.accepts(ticket))run.run();});
        b.setMinHeight(dp(kind==ACTION?60:48));
        b.setMinimumHeight(dp(kind==ACTION?60:48));
        b.setPadding(dp(10),dp(8),dp(10),dp(8));
        b.setTextColor(kind==ACTION?Color.WHITE:kind==GLASS?INK:BLUE);
        b.setTypeface(Typeface.create("sans-serif-medium",Typeface.NORMAL));
        b.setTextSize(kind==ACTION?18:15);
        b.setAllCaps(false);
        GradientDrawable chip=glass(32);
        if(kind==ACTION){
            chip.setOrientation(GradientDrawable.Orientation.LEFT_RIGHT);
            chip.setColors(new int[]{0xff126bea,0xff3154ed,0xff6343e4});
            chip.setStroke(dp(1),0xccf4ffff);
            b.setElevation(dp(7));
            b.setOutlineAmbientShadowColor(0xff4a5feb);
            b.setOutlineSpotShadowColor(0xff4355ec);
        }
        if(kind==CLEAR){chip.setColor(0);chip.setStroke(0,0);}
        GradientDrawable mask=new GradientDrawable();mask.setColor(Color.WHITE);mask.setCornerRadius(dp(32));
        StateListDrawable under=new StateListDrawable();
        GradientDrawable focus=glass(32);
        focus.setStroke(dp(2),0xff0e418f);
        if(kind==ACTION)focus.setColor(0xff1742c4);
        under.addState(new int[]{android.R.attr.state_focused},focus);
        under.addState(new int[]{},chip);
        b.setBackground(new RippleDrawable(ColorStateList.valueOf(kind==ACTION?0x44ffffff:0x243151ca),under,mask));
        return b;
    }
    Button arrow(boolean next,Runnable run){
        Button b=button("",GLASS,run);
        b.setContentDescription(next?"下一张":"上一张");
        b.setForeground(new Glyph(next?1:2,INK));
        b.setElevation(dp(2));
        return b;
    }
    final class Glyph extends Drawable {
        final int type;
        final Paint p=new Paint(Paint.ANTI_ALIAS_FLAG);
        Glyph(int type,int color){this.type=type;p.setColor(color);p.setStrokeCap(Paint.Cap.ROUND);
            p.setStrokeJoin(Paint.Join.ROUND);}
        public int getIntrinsicWidth(){return dp(20);}
        public int getIntrinsicHeight(){return dp(20);}
        public void draw(Canvas c){
            Rect r=getBounds();
            c.save();c.translate(r.exactCenterX(),r.exactCenterY());c.scale(dp(20)/20f,dp(20)/20f);
            p.setStyle(Paint.Style.STROKE);p.setStrokeWidth(1.8f);
            Path v=new Path();
            switch(type){
                case 0:
                    p.setStyle(Paint.Style.FILL);
                    for(int n=-1;n<=1;n++)c.drawCircle(n*6.4f,0,1.8f,p);break;
                case 1:case 2:case 3:
                    c.rotate(type==1?0:type==2?180:90);
                    v.moveTo(-2.5f,-5);v.lineTo(2.5f,0);v.lineTo(-2.5f,5);c.drawPath(v,p);break;
                case 4:
                    p.setStrokeWidth(1.5f);
                    v.moveTo(0,-8);v.lineTo(6.4f,-5.6f);v.lineTo(6.4f,-1);
                    v.quadTo(6,5,0,8);v.quadTo(-6,5,-6.4f,-1);v.lineTo(-6.4f,-5.6f);v.close();
                    v.moveTo(-2.9f,0);v.lineTo(-.7f,2.1f);v.lineTo(3,-2);
                    c.drawPath(v,p);break;
                case 5:
                    p.setStyle(Paint.Style.FILL);v.moveTo(-4,-6);v.lineTo(6,0);v.lineTo(-4,6);v.close();
                    c.drawPath(v,p);break;
                case 6:
                    v.moveTo(-5.8f,0);v.lineTo(-1.7f,4.2f);v.lineTo(6.2f,-4.3f);c.drawPath(v,p);break;
            }
            c.restore();
        }
        public void setAlpha(int alpha){p.setAlpha(alpha);}
        public void setColorFilter(ColorFilter color){p.setColorFilter(color);}
        public int getOpacity(){return PixelFormat.TRANSLUCENT;}
    }
    View safety(String text){
        LinearLayout pill=row();pill.setGravity(Gravity.CENTER);
        ImageView shield=new ImageView(h);shield.setImageDrawable(new Glyph(4,SOFT));
        pill.addView(shield,dp(19),dp(19));
        TextView note=label(text,13,SOFT,false);note.setPadding(dp(5),0,0,0);
        pill.addView(note,new LinearLayout.LayoutParams(-2,-2));return pill;
    }
    // The orbit belongs to the app artwork. It is never drawn over a user's photo.
    final class Orbit extends View {
        final Paint p=new Paint(Paint.ANTI_ALIAS_FLAG);
        Orbit(){super(SimpleStyle.this.h);}
        private void bead(Canvas c,float x,float y,float r){
            p.setShader(new RadialGradient(x-r*.25f,y-r*.45f,r*1.52f,
                new int[]{0xeeffffff,0x31ffffff,0x57b5cfff,0xbeffffff},
                new float[]{0,.4f,.76f,1},Shader.TileMode.CLAMP));
            p.setStyle(Paint.Style.FILL);c.drawCircle(x,y,r,p);
            p.setShader(null);p.setStyle(Paint.Style.STROKE);p.setStrokeWidth(.85f);
            p.setColor(0xceffffff);c.drawCircle(x,y,r,p);
        }
        @Override protected void onDraw(Canvas c){
            float a=getWidth()*.5f,b=getHeight()*.5f;
            float factor=Math.min(a/159,b/108);
            if(factor<=0)return;
            c.save();c.translate(a,b);c.scale(factor,factor);
            p.setStyle(Paint.Style.FILL);
            p.setShader(new RadialGradient(1,2,105,new int[]{0xfcffffff,0x75ffffff,0x00ffffff},
                new float[]{0,.65f,1},Shader.TileMode.CLAMP));
            c.drawCircle(1,2,105,p);p.setShader(null);
            c.save();c.rotate(-18);
            p.setStyle(Paint.Style.STROKE);p.setStrokeWidth(1.05f);p.setColor(0xc5ffffff);
            c.drawOval(-158,-58,158,58,p);c.restore();
            bead(c,-122,70,11);bead(c,124,-70,14);bead(c,139,-33,5);c.restore();
        }
    }
    FrameLayout art(int height){
        FrameLayout stage=new FrameLayout(h);
        stage.addView(new Orbit(),-1,-1);
        ImageView img=new ImageView(h);
        img.setImageResource(R.drawable.hero);img.setScaleType(ImageView.ScaleType.FIT_CENTER);
        int w=(int)(height*1.05f);
        stage.addView(img,new FrameLayout.LayoutParams(dp(w),dp((int)(height*.8f)),Gravity.CENTER));
        return stage;
    }
    LinearLayout header(boolean menu,Runnable more){
        LinearLayout r=row();
        ImageView icon=new ImageView(h);
        icon.setImageResource(R.drawable.luma);
        r.addView(icon,dp(34),dp(34));
        TextView title=label("Luma",24,INK,true);
        title.setGravity(Gravity.START|Gravity.CENTER_VERTICAL);
        weighted(r,title,9);
        if(menu){
            Button dots=button("",GLASS,more);
            dots.setForeground(new Glyph(0,INK));
            dots.setContentDescription("更多");
            r.addView(dots,dp(48),dp(48));
        }else r.setMinimumHeight(dp(48));
        return r;
    }
}
