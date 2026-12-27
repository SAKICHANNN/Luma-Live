"""Run the unmodified 33 range cases, then the retry cases, with one JVM adapter."""
from pathlib import Path
import re,runpy
here=Path(__file__).resolve().parent
base=runpy.run_path(str(here/'range46.py'))
ns,once,src=[base[k] for k in ('ns','once','src')]
def stripped(name):return re.sub(r'(?m)^(?:package|import) [^\n]+$', '', src(name))
tests,widgets=(here/'Retry47.java.in').read_text(encoding='utf-8').split('// ---\n')
tests=once(tests,'public static void main(String[] args){','static void previous47(){')
tests=tests.rstrip()[:-1]+(here/'Steps48.java.in').read_text(encoding='utf-8')
tests=once(tests,'public static void main(String[] args){','static void previous48(){')
tests=tests.rstrip()[:-1]+(here/'Choose49.java.in').read_text(encoding='utf-8')
tests=once(tests,'public static void main(String[] args){','static void previous49(){')
tests=tests.rstrip()[:-1]+(here/'Picked50.java.in').read_text(encoding='utf-8')
widgets=once(widgets,'class TextView extends Label {}','''class TextView extends Label {
    int liveRegion,visibility;
    void setAccessibilityLiveRegion(int mode){liveRegion=mode;}
    void setVisibility(int v){visibility=v;} int getVisibility(){return visibility;}
}''')
widgets=once(widgets,'void setSingleLine(){}','boolean single=true;int type;void setSingleLine(){}void setSingleLine(boolean v){single=v;}')
widgets=once(widgets,'void setInputType(int i){}','void setInputType(int i){type=i;}')
widgets=once(widgets,'TYPE_CLASS_NUMBER=1','TYPE_CLASS_TEXT=4,TYPE_TEXT_FLAG_MULTI_LINE=8,TYPE_TEXT_FLAG_NO_SUGGESTIONS=16,TYPE_CLASS_NUMBER=1')
ns['HEADER']='package studio.luma.live;\n'+ns['HEADER']
ns['TESTS']=once(ns['TESTS'],'public static void main(String[] args){','static void original(){')
ns['TESTS']=ns['TESTS'].rstrip()[:-1]+tests
home=once(ns['HOME'],'final Map<Uri,int[]> individual','Map<Uri,int[]> individual')
home=once(home,'Label label(String text,int size,boolean bold){Label l=new Label();','TextView label(String text,int size,boolean bold){TextView l=new TextView();')
home=once(home,'    boolean changeDigest;', '''    boolean changeDigest;
    boolean isFinishing(){return false;}
    boolean varySize;
    int throwAt=-1;
    final ArrayDeque<Integer> responses=new ArrayDeque<>();
    final List<int[]> attempts=new ArrayList<>();
    EditText editor(){return (EditText)sheet.root.labels().stream().filter(v->v instanceof EditText).findFirst().get();}
    CheckBox toggle(){return (CheckBox)sheet.root.labels().stream().filter(v->v instanceof CheckBox).findFirst().get();}''')
home=once(home,'    void runOnUiThread(Runnable r){r.run();}', '''    Runnable beforeUI;
    void runOnUiThread(Runnable r){if(beforeUI!=null){Runnable done=beforeUI;beforeUI=null;done.run();}r.run();}''')
home=once(home,'byte[] bytes=Arrays.copyOf(x.data,emitBytes);','''attempts.add(recipe.clone());
        if(recipe[14]==SizeRule.SCALE&&throwAt==recipe[15])throw new IllegalArgumentException("模拟编码失败");
        int emitted=responses.isEmpty()?emitBytes:responses.remove();
        byte[] bytes=Arrays.copyOf(x.data,emitted+(varySize&&x.data[0]<=8?1:0));''')
home=once(home,'static String serialize(int[] v){return Arrays.toString(v);}','static String serialize(int[] v){return Recipe.serialize(v);}')
ns['HOME']=home
mock=once(ns['MOCKS'],'static final int MODE=1,RATIO=11,TARGET=0;',re.search(r'static final int TARGET=.*?;',src('Codec'))[0]+'\n'+ns['method'](src('Codec'),'defaults'))
mock=once(mock,'class Button extends Label {','class Button extends Label {boolean selected;void setSelected(boolean v){selected=v;}')
mock=once(mock,'class Live {','class Live {int[] spans(){return new int[4];}')
mock=once(mock,'void setChecked(boolean v){checked=v;}','''BiConsumer<CheckBox,Boolean> listener;
    void setOnCheckedChangeListener(BiConsumer<CheckBox,Boolean> l){listener=l;}
    void setChecked(boolean v){
        if(v==checked)return;checked=v;if(listener!=null)listener.accept(this,v);
    }
    @Override void click(){if(enabled)setChecked(!checked);}''')
mock=once(mock,'else all.add(c);','else if(!(c instanceof TextView tv)||tv.visibility==View.VISIBLE)all.add(c);')
mock=once(mock,'class Dialog {','''class Dialog {
    int width,height;
    void setLayout(int w,int h){width=w;height=h;}''')
mock=once(mock,'class LinearLayout extends Label {','class LinearLayout extends Label {void setPadding(int a,int b,int c,int d){}')
mock=once(mock,'class Sheet {Sheet(Object... args){}}','''class WindowInsets {
    int getSystemWindowInsetLeft(){return 0;}int getSystemWindowInsetRight(){return 0;}
    int getSystemWindowInsetTop(){return 24;}int getSystemWindowInsetBottom(){return 48;}
}
class View {
    static final int VISIBLE=0,GONE=8,ACCESSIBILITY_LIVE_REGION_POLITE=1;
    int getWidth(){return 320;}int getHeight(){return 320;}
    WindowInsets getRootWindowInsets(){return new WindowInsets();}
    void setVisibility(int visibility){}
}
class Sheet {
    final Home home;final Dialog d;final LinearLayout panel;final View frame=new View();
    final View header=null,summary=null,smallReset=null;
    Sheet(Home h,Dialog dialog,LinearLayout p,Object... ignored){home=h;d=dialog;panel=p;resize();}
'''+ns['method'](src('Sheet'),'resize')+'}')
if mock.count('uri.id()>=1&&uri.id()<=8')!=2:raise ValueError('resolver drift')
mock=mock.replace('uri.id()>=1&&uri.id()<=8','uri.id()>=1&&uri.id()<=26')
ns['MOCKS']=mock+'\n'+widgets+'\n'+stripped('BatchRetry')+'\nclass PhotoSize {\n'+src('PhotoSize').split('final class PhotoSize {')[1].split('    static PhotoSize read(')[0]+'''
    static PhotoSize of(Live x){return new PhotoSize(3072,2304);}
'''+'    boolean same('+src('PhotoSize').split('    boolean same(')[1].split('    static int u16(')[0]+'}\n'

def assemble(readback=False):
    if not readback:
        return ns["assemble"]()
    # Count delete invocations as well as successful removals. Expose normal URI fields.
    ns["MOCKS"]=once(ns["MOCKS"],"record Uri(int id) {}",'''record Uri(int id) {
        String getScheme(){return "content";} String getAuthority(){return "local";}
        boolean isHierarchical(){return true;} String getPath(){return "/item/"+id;}
    }''')
    ns["MOCKS"]=once(ns["MOCKS"],"class ContentResolver {",
                    'class ContentResolver {int deleteCalls; static final String SCHEME_CONTENT="content";')
    sig="int delete(Uri uri,String where,String[] args){"
    ns["MOCKS"]=once(ns["MOCKS"],sig,sig+"deleteCalls++;")
    ns["MOCKS"]=once(ns["MOCKS"],"Uri getData(){return null;}","Uri single; Uri getData(){return single;}")
    return ns["assemble"]()
