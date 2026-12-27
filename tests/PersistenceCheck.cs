#if DEBUG
// Copy into an isolated Debug build with StartupObject=Luma.PersistenceCheck.
// Start in an empty scratch directory. No Show, Application.Run, real
// settings, files from a camera, clipboard, engine or interactive dialogs.
using System.IO;
using System.Text.Json;
using System.Windows;

namespace Luma;
public static class PersistenceCheck {
    [STAThread] public static int Main(){
        try{Shell.VerifyPersistence();return 0;}
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}

public partial class Shell {
    sealed class BrokenReport(int failures,bool close) : StringWriter {
        public int Attempts;
        public override void WriteLine(string value){
            if(++Attempts<=failures)throw new IOException("模拟报表磁盘写入失败");
            base.WriteLine(value);
        }
        protected override void Dispose(bool disposing){
            base.Dispose(disposing);
            if(close && disposing)throw new IOException("模拟报表关闭失败");
        }
    }
    // The stub publishes a synthetic byte marker and returns a receipt. It
    // neither invokes the engine nor claims to test image integrity.
    static void VerifyReports(string root,Action<bool,string> require){
        foreach(string scenario in new[]{"ok","transient","persistent","close","open","encode","both"}){
            var ui=new Shell{folder=Path.Combine(root,scenario),recipe=new Recipe()};
            Directory.CreateDirectory(ui.folder);
            var attempted=new List<string>();
            var fault=new BrokenReport(scenario=="transient"?1:scenario is "persistent" or "both"?2:0,scenario=="close");
            for(int i=0;i<2;i++){
                string path=Path.Combine(ui.folder,$"source-{i}.jpg");
                File.WriteAllText(path,"synthetic input "+i);
                var p=new Photo(path){
                    width=32,height=32,size=10000000,hash="test",sizes=[2048,1,1,0],
                    individual=i==0?new Recipe(rule:3,first:100000):null
                };
                ui.photos.Add(p);ui.Queue.Items.Add(p);
            }
            Task<JsonElement> Encode(Photo p,string dir,Recipe plan){
                attempted.Add(p.path);
                if(attempted.Count==1 && scenario is "encode" or "both")throw new IOException("模拟编码失败");
                int edge=plan.EdgeFor(p.width,p.height);
                string file="copy-"+attempted.Count+".jpg";
                using(var f=File.Open(Path.Combine(dir,file),FileMode.CreateNew))f.Write(new byte[1024]);
                return Task.FromResult(JsonSerializer.SerializeToElement(new{
                    file,width=p.width,height=p.height,edge,primary=1024,output=1024,original=p.size,source_sha256=p.hash,
                    output_sha256=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(new byte[1024]))
                }));
            }
            TextWriter Log(string dir){
                if(scenario=="open")File.WriteAllText(Path.Combine(dir,"report.jsonl"),"prior report");
                return scenario is "ok" or "open" or "encode"?OpenReport(dir):fault;
            }
            ui.ExportBatch(Encode,Log).GetAwaiter().GetResult();
            var first=ui.photos[0];var second=ui.photos[1];
            int saved=ui.photos.Count(p=>File.Exists(p.result));
            string status=ui.Status.Text;
            Console.WriteLine($"report {scenario} | encoded {attempted.Count} | saved {saved} | {status}");
            require(!ui.busy && !ui.IsVisible && ui.photos.All(p=>p.Pending==!File.Exists(p.result)) &&
                ui.photos.Select((p,i)=>File.ReadAllText(p.path)=="synthetic input "+i).All(x=>x),
                scenario+" preserves inputs and restores queue controls");
            string report=Path.Combine(ui.latest,"report.jsonl");
            if(scenario=="open"){
                require(attempted.Count==0 && saved==0 && File.ReadAllText(report)=="prior report" &&
                    status.Contains("无法创建报表") && ui.Start.IsEnabled,"existing report never overwritten");
                continue;
            }
            if(scenario is "transient" or "persistent"){
                require(fault.Attempts==1 && attempted.Count==1 && saved==1 && first.error=="" &&
                    first.Marker=="✓" && !first.Pending && second.Pending && ui.Bar.Value==50 &&
                    status.Contains("报表不完整") && status.Contains("检查结果文件夹") &&
                    status.Contains("成功 1 张") && status.Contains("失败 0 张") && status.Contains("未处理 1 张"),
                    scenario+" report error does not invalidate a committed photo");
                var original=first.result;
                ui.ExportBatch(Encode,OpenReport).GetAwaiter().GetResult();
                require(attempted.SequenceEqual(new[]{first.path,second.path}) && first.result==original &&
                    File.Exists(first.result) && File.Exists(second.result) && !ui.Start.IsEnabled,
                    scenario+" manual resume encodes only the remaining photo");
            }else if(scenario=="both"){
                require(first.error=="模拟编码失败" && saved==0 && second.Pending && fault.Attempts==1 &&
                    status.Contains("失败 1 张") && status.Contains("报表不完整"),"report error preserves actual encoding failure");
            }else if(scenario=="close"){
                require(saved==2 && fault.Attempts==2 && status.Contains("报表不完整") &&
                    status.Contains("成功 2 张") && status.Contains("失败 0 张") && !ui.Start.IsEnabled,
                    "late close fault preserves both completed outputs");
            }else{
                var lines=File.ReadAllLines(report).Select(x=>JsonSerializer.Deserialize<JsonElement>(x)).ToArray();
                require(lines.Length==2 && lines[0].GetProperty("individual").GetBoolean() &&
                    lines[0].GetProperty("settings").GetProperty("rule").GetInt32()==3 &&
                    !lines[1].GetProperty("individual").GetBoolean() && status.Contains("原件已保留") &&
                    !status.Contains("节省") && !status.Contains("释放"),scenario+" report keeps per-item settings and accurate size label");
                if(scenario=="ok")require(saved==2 && !ui.Start.IsEnabled && status.Contains("成功 2 张") &&
                    status.Contains("失败 0 张") && !status.Contains("报表不完整"),"normal export success");
                else require(saved==1 && first.Pending && !second.Pending && lines[0].GetProperty("error").GetString()=="模拟编码失败" &&
                    status.Contains("失败 1 张") && ui.Start.IsEnabled,"encoding error is still retriable");
            }
        }
    }
    internal static void VerifyPersistence(){
        string root=Path.GetFullPath(".build/ui-check");
        if(Directory.Exists(Path.GetFullPath(".build")) || SettingsPath!=Path.Combine(root,"presets-045.json"))
            throw new InvalidOperationException("Use a fresh isolated working directory and Debug settings");
        Directory.CreateDirectory(root);
        int n=0;
        void Require(bool ok,string label){
            if(!ok)throw new InvalidDataException(label);
            Console.WriteLine($"{++n}. {label}");
        }
        string old3=Path.Combine(root,"presets-03.json"),old4=Path.Combine(root,"presets-04.json");
        var original=new Recipe(adaptive:0);
        string before3=JsonSerializer.Serialize(new object[]{new{target=3000000},null,null});
        File.WriteAllText(old3,before3);
        Require(ReadChoices().SequenceEqual(new Recipe[]{original,null,null}),"03 missing fields use old JPEG settings");
        var shared=new Recipe(target:2876000,edge:1887,adaptive:3);
        string before4=JsonSerializer.Serialize(new Recipe[]{shared,null,null});
        File.WriteAllText(old4,before4);
        var a=new Shell();var b=new Shell();
        Require(a.recipe==shared && b.recipe==shared && !a.IsVisible && !b.IsVisible,"04 overrides 03 without showing windows");
        a.Edit(null,null);b.Edit(null,null);
        var dynamicPlan=new Recipe(rule:5,first:2560,second:1920);
        a.Fill(dynamicPlan);a.Slot(a.SaveA,null);
        Require(ReadChoices().SequenceEqual(new Recipe[]{shared,dynamicPlan,null}),"storing a slot does not apply it");
        var other=new Recipe(target:4000000);
        b.Fill(other);b.Slot(b.SaveA,null);
        Require(b.EditHint.Text.Contains("未覆盖") && b.Draft()==other && b.slots[0]==dynamicPlan &&
            ReadChoices()[1]==dynamicPlan,"same-slot conflict preserves both disk and draft");
        b.ApplyEditor(null,null);
        Require(ReadChoices().SequenceEqual(new Recipe[]{other,dynamicPlan,null}),"changing default preserves another window's slot");
        string intact=File.ReadAllText(SettingsPath);
        using(var guard=new FileStream(SettingsPath+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
            a.Slot(a.SaveB,null);
            Require(a.EditHint.Text.Contains("未能保存") && a.slots[1]==null &&
                File.ReadAllText(SettingsPath)==intact,"busy slot does not report success or mutate disk");
            b.Edit(null,null);b.Fill(original);b.ApplyEditor(null,null);
            Require(b.Status.Text.Contains("未能保存") && b.recipe==original &&
                File.ReadAllText(SettingsPath)==intact,"busy default applies in memory and keeps the warning");
        }
        var added=new Recipe(rule:3,first:75125);
        a.Fill(added);a.Slot(a.SaveB,null);
        Require(ReadChoices().SequenceEqual(new Recipe[]{other,dynamicPlan,added}),"slot retry preserves latest default");
        b.Edit(null,null);b.Slot(b.LoadB,null);
        Require(b.Draft()==added && b.recipe==original,"refreshing slots does not change active defaults");
        b.DismissEditor(null,null);
        var c=new Shell();var d=new Shell();
        c.Edit(null,null);d.Edit(null,null);
        var third=new Recipe(rule:4,first:6125);
        Require(c.Persist(1,third,out _),"separate update to first slot");
        d.Fill(original);d.ApplyEditor(null,null);
        Require(ReadChoices().SequenceEqual(new Recipe[]{original,third,added}),"stale apply cannot erase recent edits");
        Require(!a.Persist(1,new Recipe(),out var issue) && issue.Contains("未覆盖") &&
            ReadChoices()[1]==third,"stale overwrite refused");
        Require(File.ReadAllText(old3)==before3 && File.ReadAllText(old4)==before4,"legacy files remain intact");

        var ui=new Shell();
        Photo Mock(int index)=>new(Path.Combine(root,"absent-"+index+".jpg")){
            width=3072,height=2304,videos=2,size=10000000,hash="fixture",sizes=[4200000,800000,3700000,1200000]
        };
        var rows=Enumerable.Range(0,6).Select(Mock).ToArray();
        rows[0].individual=dynamicPlan;rows[1].individual=other;
        rows[4].result="already-completed";rows[5].hash="";
        foreach(var p in rows){ui.photos.Add(p);ui.Queue.Items.Add(p);}
        ui.Queue.SelectedIndex=2;
        ui.Edit(null,null);ui.BudgetSpace.Text="0.006";
        Require(ui.BudgetCount.Text=="2" && ui.BudgetScope.Text.Contains("另有 2 张") &&
            ui.BatchEstimate.Text.Contains("统一设置适用 2 张"),"exclude complete, invalid and individually assigned photos");
        ui.PerItem.IsChecked=true;
        Require(ui.BudgetCount.Text=="1" && ui.BudgetScope.Text.Contains("仅本张"),"single-photo budget");
        ui.BudgetCount.Text="5000";ui.PerItem.IsChecked=false;
        Require(ui.BudgetCount.Text=="5000","explicit album count survives scope change");
        ui.BudgetCount.Text="1";
        Require(ui.BudgetScope.Text.Contains("超出预算"),"warn about too few budgeted photos");
        ui.BudgetCount.Text="2";ui.ApplyBudget(null,null);ui.ApplyEditor(null,null);
        Require(ui.recipe.mode==1 && ui.recipe.target==3000000 && rows[0].individual==dynamicPlan &&
            rows[1].individual==other && ui.Status.Text.Contains("另有 2 张"),"keep overrides and report exact coverage");
        foreach(var p in rows.Where(p=>p.Pending)){p.tested=p.individual??ui.recipe;p.measured=2600000;}
        ui.UpdateTotals();
        Require(ui.Estimate.Text.Contains("试算 4/4") && ui.Estimate.Text.Contains("2 张沿用单独设置"),"trial counts retain exceptions");
        ui.Queue.SelectedIndex=0;ui.Edit(null,null);
        Require(ui.PerItem.IsChecked==true && ui.BudgetCount.Text=="1","editing an existing exception starts scoped");
        ui.PerItem.IsChecked=false;
        Require(ui.BudgetCount.Text=="3" && ui.BudgetScope.Text.Contains("另有 1 张"),"return one photo to shared settings");
        ui.ApplyEditor(null,null);
        Require(rows[0].individual==null && rows[1].individual==other && rows[0].tested==null &&
            rows[1].tested==other,"only the changed photo loses its trial");
        ui.Queue.SelectedIndex=4;ui.Edit(null,null);ui.PerItem.IsChecked=true;
        Require(ui.BudgetCount.Text=="" && ui.BudgetScope.Text.Contains("重新入队"),"completed photo requires requeue");
        ui.DismissEditor(null,null);
        ui.Queue.SelectedIndex=2;ui.Edit(null,null);ui.Fill(new Recipe(locked:4,rule:3,first:50000,adaptive:3));ui.ApplyEditor(null,null);
        Require(ui.Hint.Text.Contains("长边 50%") && ui.Hint.Text.Contains("高光优化") && ui.Hint.Text.Contains("锁定 主视频"),
            "video locks do not hide geometry and HDR");
        VerifyReports(root,Require);
        const string damaged="[invalid";
        File.WriteAllText(SettingsPath,damaged);
        var broken=new Shell();
        Require(!broken.Persist(0,new Recipe(),out _) && File.ReadAllText(SettingsPath)==damaged,
            "corrupt file retained instead of being replaced by a default");
        Require(new[]{a,b,c,d,ui,broken}.All(x=>!x.IsVisible),"all windows stayed unshown");
        Console.WriteLine("PASS "+n);
    }
}
#endif
