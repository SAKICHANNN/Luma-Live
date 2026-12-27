using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Luma;

public partial class Shell {
    // Capture the queue, including items outside this scope. The chooser is
    // transient and never stores a flag on a photo or in saved preferences.
    sealed record PickSource(RetrySource Trial,string Error,string Result,string Review,string ReviewName,bool Over,PendingReceipt Held);
    PickSource PickSnapshot(Photo photo)=>new(RetrySource.Capture(photo),photo.error,photo.result,
        photo.reviewDirectory,photo.reviewName,photo.oversize,unconfirmed.GetValueOrDefault(photo.hash));

    sealed class PickRow(int index,Photo item,Recipe plan,Action changed):INotifyPropertyChanged {
        public readonly Photo Item=item;
        public string Index=>index.ToString();
        public string Name=>Item.FileName;
        public string Bytes=>$"{Item.measured:N0} B";
        public int Delta=>plan.mode==2?0:plan.Limit(Item.size)-Item.measured;
        public bool Over=>Delta<0;
        public string Mode=>plan.mode==2?"按画质":plan.mode==1?"严格上限":"接近目标";
        public string Difference=>plan.mode==2?"无体积目标":Over?$"超出 {-Delta:N0} B":$"余量 {Delta:N0} B";
        public Brush Tone=>Over?amber:plan.mode==2?slate:Brushes.Teal;
        public string Label=>$"另存队列第 {Index} 张  {Name}  {Bytes}  {Mode}  {Difference}";
        public string Hint=>Item.path+"\n"+Mode+"  ·  "+(plan.mode==2?Difference:$"目标 {plan.Limit(Item.size):N0} B  ·  "+Difference);
        public event PropertyChangedEventHandler PropertyChanged;
        public bool Picked {
            get;
            set {
                if(field==value)return;
                field=value;
                PropertyChanged?.Invoke(this,new(nameof(Picked)));
                changed();
            }
        }=true;
    }
    bool Picking=>PickLayer?.Visibility==Visibility.Visible;
    bool CanPickScope=>exportTarget is ExportTarget.Tested or ExportTarget.Within;
    PickSource[] pickSources=[];
    PickRow[] pickRows=[];
    Recipe pickBase;
    string pickFolder;
    ExportTarget pickScope;
    bool changingPicks;
    bool PickAllowed(Photo p)=>!unconfirmed.ContainsKey(p.hash) && p.Pending && Include(p,Current);
    void OpenPicker(object sender,RoutedEventArgs e){
        if(busy || Picking || Retrying || Comparing || Curtain.Visibility==Visibility.Visible || !CanPickScope)return;
        var rows=photos.Select((p,i)=>(p,i)).Where(x=>PickAllowed(x.p))
            .Select(x=>new PickRow(x.i+1,x.p,ExportPlan(x.p),RefreshPicks)).ToArray();
        if(rows.Length==0)return;
        pickScope=exportTarget;pickBase=recipe;pickFolder=folder;
        pickSources=photos.Select(PickSnapshot).ToArray();
        pickRows=rows;
        busy=true;
        MainArea.IsEnabled=false;
        MainArea.Effect=new BlurEffect{Radius=10};
        PickLayer.Visibility=Visibility.Visible;
        PickTitle.Text=pickScope==ExportTarget.Within?"未超标  ·  严格封顶":"试算通过  ·  保留各张模式";
        PickHint.Text=pickScope==ExportTarget.Within?
            "只显示试算未超标的照片。另存时逐张严格封顶，未勾选的保留原试算。":
            "接近目标的照片可能超标，按画质不限制体积。未勾选的保留原试算。";
        PickRows.ItemsSource=rows;
        PickRows.SelectedIndex=0;
        PickRows.ScrollIntoView(rows[0]);
        RefreshPicks();
        PickRows.UpdateLayout();
        if(PickRows.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem first)first.Focus();
        else PickRows.Focus();
    }
    void RefreshPicks(){
        if(!Picking || changingPicks)return;
        int count=0,over=0;long total=0;
        foreach(var row in pickRows)if(row.Picked){
            count++;total+=row.Item.measured;
            if(row.Over)over++;
        }
        PickCount.Text=$"已选 {count} / {pickRows.Length} 张";
        PickVolume.Text=$"试算合计  {total:N0} B";
        PickWarning.Text=over>0?$"所选照片中有 {over} 张超标，将按原模式另存":"";
        AutomationProperties.SetName(PickVolume,PickCount.Text+"  "+PickVolume.Text+"  "+PickWarning.Text);
        PickAll.IsEnabled=count<pickRows.Length;
        PickNone.IsEnabled=PickCommit.IsEnabled=count>0;
        PickCommit.Content=$"只另存所选 {count} 张";
    }
    void ChangePicks(object sender,RoutedEventArgs e){
        if(!Picking || changingPicks)return;
        changingPicks=true;
        try{
            foreach(var row in pickRows)row.Picked=sender==PickInvert?!row.Picked:sender==PickAll;
        }finally{changingPicks=false;}
        RefreshPicks();
    }
    void PickRowKey(object sender,KeyEventArgs e){
        if(e.OriginalSource is ListBoxItem {DataContext:PickRow row})
            e.Handled=PickShortcut(row,e.Key,Keyboard.Modifiers,e.IsRepeat);
    }
    bool PickShortcut(PickRow row,Key key,ModifierKeys modifiers,bool repeat){
        if(!Picking || key!=Key.Space || modifiers!=ModifierKeys.None || !pickRows.Contains(row))return false;
        if(!repeat)row.Picked=!row.Picked;
        return true;
    }
    void CancelPicker(object sender,RoutedEventArgs e){
        if(!Picking)return;
        PickLayer.Visibility=Visibility.Collapsed;
        PickRows.ItemsSource=null;pickRows=[];pickSources=[];pickBase=null;pickFolder=null;
        MainArea.Effect=null;MainArea.IsEnabled=true;busy=false;
        UpdateTotals();
        if(PickEntry.Visibility==Visibility.Visible)PickEntry.Focus();else Queue.Focus();
    }
    async void SavePicked(object sender,RoutedEventArgs e)=>await ConfirmPicks(EncodeCopy,OpenReport);
    async Task ConfirmPicks(Func<Photo,string,Recipe,Task<JsonElement>> encode,Func<string,System.IO.TextWriter> openReport){
        if(!Picking || !busy || changingPicks)return;
        var batch=pickRows.Where(r=>r.Picked).Select(r=>r.Item).ToArray();
        if(batch.Length==0)return;
        bool valid=pickScope==exportTarget && CanPickScope && recipe==pickBase && folder==pickFolder &&
            pickSources.SequenceEqual(photos.Select(PickSnapshot)) && Queue.Items.Cast<object>().SequenceEqual(photos) &&
            pickRows.Select(x=>x.Item).SequenceEqual(photos.Where(PickAllowed));
        // Consume the modal before any asynchronous work. A second activation
        // cannot reuse the old picks or reach the normal stop/start handler.
        CancelPicker(null,null);
        if(!valid){Say("队列、设置或位置已变化，未另存。请重新挑选。");return;}
        await ExportBatch(encode,openReport,batch);
    }
}
