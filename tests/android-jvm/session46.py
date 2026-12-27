"""Extend the existing fake resolver. Extract the real Java methods; no SDK or device at runtime."""
import runpy
from pathlib import Path

HERE = Path(__file__).resolve().parent
base = runpy.run_path(str(HERE / "batch_safety44.py"))
ns = base["assemble"].__globals__
source = (ns["ANDROID"]/"Home.java").read_text(encoding="utf-8-sig")

def once(text,old,new):
    if text.count(old)!=1:
        raise ValueError("Legacy harness drift: "+old)
    return text.replace(old,new)

def overloads(name):
    first = ns["method"](source,name)
    second = ns["method"](source[source.index(first)+len(first):],name)
    return first+"\n"+second

cases, fields, ui = (HERE/"Session46.java.in").read_text(encoding="utf-8").split("// ---\n")
ns["TESTS"] = ns["TESTS"].split("    static void recovered(")[0]+cases
home = ns["HOME"].split("    void task(")[0]
home = once(home,"boolean busy=true,inBatch;","boolean busy,inBatch;")
home = once(home,"void load(int n){}","void load(int n){index=n;}")
home = once(home,"final List<Uri> items=List.of(cr.first,cr.second);",
            "final List<Uri> items=new ArrayList<>(List.of(cr.first,cr.second));")
home = once(home,"        encoded++;","        encoded++;if(badEncoding)throw new IllegalArgumentException(\"模拟失败\");")
ns["HOME"] = "\n".join([home,fields,overloads("publish"),overloads("task"),ns["method"](source,"preparePreview")])
mock = ns["MOCKS"].split("class AlertDialog {")[0]
mock = once(mock,"class Imaging {","class Imaging {static void verify(Bitmap a,Bitmap b,Live c,Live d){}")
mock = once(mock,"    Live output;","    Live output; int[] stats=new int[6];int intact;")
mock = once(mock,"static int target(int[] r,int bytes){return 10;}",
            "static int limit=10;static int target(int[] r,int bytes){return limit;}")
mock = once(mock,'Uri uri=new Uri(100+(++inserts));',
            'lastName=(String)v.get("name");Uri uri=new Uri(100+(++inserts));')
mock = once(mock,"    int inserts,writes", "    String lastName;int inserts,writes")
mock = once(mock,"    boolean swapped,truncate,", "    int failuresBeforeUncertain;boolean swapped,truncate,")
mock = once(mock,"        sourceReads++;",
            '        sourceReads++;if(failuresBeforeUncertain>0){failuresBeforeUncertain--;throw new IllegalArgumentException("bad row "+sourceReads);}')
ns["MOCKS"]=mock+ui
