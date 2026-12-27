"""Truth source = the Android Java copied into this run. Only platform and encoding are fake."""
from pathlib import Path
import runpy, re

here=Path(__file__).resolve().parent
common=runpy.run_path(str(here/"session46.py"))
ns=common["ns"]
once=common["once"]
method=ns["method"]
source=common["source"]
src=lambda name:(ns["ANDROID"]/(name+".java")).read_text(encoding="utf-8-sig")
cases,fields,mocks=(here/"Range46.java.in").read_text(encoding="utf-8").split("// ---\n")
ns["TESTS"]=ns["TESTS"].split("    static String id(")[0]+cases
home=ns["HOME"]
home=once(home,"final int[] common={0};","int[] common=new int[17];")
home=once(home,"final int MODE=0;","final int MODE=1;")
home=once(home,"    void apply(int[] plan,boolean single){options=plan;}",common["overloads"]("apply"))
home=once(home,"        return new Codec(Arrays.copyOf(x.data,3));", """
        if(recipe[10]==99)throw new IllegalArgumentException("模拟编码失败");
        byte[] bytes=Arrays.copyOf(x.data,emitBytes);
        if(changeDigest)bytes[0]^=1;
        if(stopOnEncode==encoded)cancel();
        return new Codec(bytes);
""")
home=once(home,"    AlertDialog.Builder.Fn neutral,positive;","    AlertDialog.Builder.Fn neutral,positive,negative;")
home=once(home,"    void enable(Label l,boolean value){}","    void enable(Label l,boolean value){l.enabled=value;}")
ns["HOME"]="\n".join([home,fields,method(source.replace("@Override protected void onActivityResult","protected void onActivityResult"),"onActivityResult"),
        *(method(source,n) for n in ("singleSetting","currentTrial","filtered","confirmBatch"))])
mock=ns["MOCKS"]
mock=once(mock,'class BatchScopeSheet {static void open(Home h,BatchTrial trial){}}',
          re.sub(r"(?m)^(?:package|import) [^\n]+$","",src("BatchScopeSheet")))
mock=once(mock,'class Context {','class Context {protected void onActivityResult(int a,int b,Intent c){}')
mock=once(mock,'    static final int MODE=0;','    static final int MODE=1,RATIO=11,TARGET=0;')
mock=once(mock,"static int limit=10;static int target(int[] r,int bytes){return limit;}",method(src("Codec"),"target"))
mock=once(mock,'class Live {','class Live {static void require(boolean ok){if(!ok)throw new IllegalArgumentException();}')
mock=mock.replace("uri.equals(first)||uri.equals(second)","uri.id()>=1&&uri.id()<=8")
mock=once(mock,"class android {static class os {","class android {static class R{static class style{static final int Theme_Material_Light_Dialog_NoActionBar=1;}}static class os {")
mock=once(mock,"class Intent {","class Intent { ClipData clip; ClipData getClipData(){return clip;} Uri getData(){return null;}")
mock=once(mock,'class Label {String value="";','class Label {boolean enabled=true;String value="";')
mock=once(mock,"    Builder setNegativeButton(String s,Fn f){return this;}","    Builder setNegativeButton(String s,Fn f){h.negative=f;return this;}")
mock=once(mock,'this.h=h;h.neutral=null;','this.h=h;h.negative=null;h.neutral=null;')
ns["MOCKS"]=mock+"\n"+mocks
