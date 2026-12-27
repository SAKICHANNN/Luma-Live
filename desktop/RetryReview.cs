using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Luma;

public partial class Shell {
    // A skipped step has no attempt number. Only validated trial receipts
    // supply a byte count. The log and checkmarks live in the modal only.
    sealed class RetryStep(string label) {
        public Recipe Plan;
        public int Attempt;
        public string Ordinal=>Attempt==0?"—":$"第 {Attempt} 次";
        public string Label=>label;
        public string Size {get;set;}="—";
        public string Bytes {get;private set;}="—";
        public string Outcome {get;private set;}="未试算";
        public string Note {get;private set;}
        public Brush Tone {get;private set;}=slate;
        public void Skip(string why,string detail=null){
            Outcome="跳过  ·  "+why;
            Note=detail??why;
        }
        public void Fail(string why){
            Outcome="试算失败";
            Note=why;
            Tone=amber;
        }
        public void Record(int bytes,int excess){
            Bytes=$"{bytes:N0} B";
            Outcome=excess>0?$"超出 {excess:N0} B":$"余量 {-excess:N0} B";
            Tone=excess>0?amber:Brushes.Teal;
        }
        public override string ToString()=>$"{Ordinal}  {Label}  {Size}  {Bytes}  {Outcome}";
    }
    static string RetryStepLabel(int kind,int value)=>kind switch{
        StepDown or 3=>Recipe.Fraction(value)+"%",
        4=>Recipe.Fraction(value)+" MP",
        2=>$"短边 {value} px",
        _=>$"长边 {value} px"
    };

    bool TraceOpen=>RetryTracePane.Visibility==Visibility.Visible;
    bool ReviewingRetry=>RetrySelection.Visibility==Visibility.Visible;
    bool CanReviewRetry=>Retrying && ReviewingRetry && !retryWorking && !TraceOpen;
    Proposal[] ChosenRetries()=>proposals.Where(r=>r.CanPick && r.Chosen).ToArray();

    void ResetRetryReview(){
        RetryTracePane.Visibility=RetrySelection.Visibility=Visibility.Collapsed;
        RetryTraceRows.ItemsSource=null;
        RetryTraceTitle.Text=RetryTraceInfo.Text=RetryTraceHint.Text="";
        RetryOverview.Visibility=RetryIntro.Visibility=Visibility.Visible;
        RetrySelection.IsEnabled=RetryRows.IsEnabled=true;
        RetryChanges.Text="";
    }
    void BeginRetryReview(int over,int failed,int skipped){
        foreach(var row in proposals){
            row.Reviewed=true;
            row.RequestChoice=SetRetryChoice;
            row.Chosen=row.CanPick;
        }
        RetrySelection.IsEnabled=RetryRows.IsEnabled=true;
        RetrySelection.Visibility=Visibility.Visible;
        RetryIntro.Visibility=StepsGuide.Visibility=Visibility.Collapsed;
        RetryRows.Items.Refresh();
        RetryRows.SelectedIndex=0;
        RetryRows.ScrollIntoView(proposals[0]);
        int count=proposals.Count(r=>r.CanPick);
        RetryNotice.Text=$"达标 {count} 张  ·  仍超标 {over} 张  ·  失败 {failed} 张  ·  跳过 {skipped} 张\n"+
            (count>0?"只更新勾选项，未勾选的保留原试算。修改选项会清空重试记录。":"未更改原试算。可查看各张记录，调整选项后再试。");
        RefreshRetryChoice();
    }
    void RefreshRetryChoice(){
        int eligible=proposals.Count(r=>r.CanPick);
        var rows=ChosenRetries();
        long before=rows.Sum(r=>(long)r.Item.measured);
        long after=rows.Sum(r=>(long)r.Result.Bytes);
        RetryCount.Text=$"已选 {rows.Length} / {eligible} 张达标照片";
        RetryAll.IsEnabled=rows.Length<eligible;
        RetryNone.IsEnabled=rows.Length>0;
        RetryChanges.Text=eligible==0?"本次没有达标的方案":rows.Length==0?"勾选达标方案，查看试算体积变化":
            $"已选试算  {before:N0} B  →  {after:N0} B   ·   减少 {before-after:N0} B";
        AutomationProperties.SetName(RetryChanges,RetryCount.Text+"  "+RetryChanges.Text);
        RetryAction.Content=eligible==0?"暂无达标项":$"采用 {rows.Length} 张";
        RetryAction.IsEnabled=rows.Length>0;
    }
    void SelectRetries(object sender,RoutedEventArgs e){
        if(!CanReviewRetry)return;
        foreach(var row in proposals)if(row.CanPick)row.Chosen=sender==RetryAll;
        RefreshRetryChoice();
    }
    void SetRetryChoice(Proposal row,bool on){
        if(!CanReviewRetry || !row.CanPick || !proposals.Contains(row))return;
        row.Chosen=on;
        RefreshRetryChoice();
    }
    void RetryRowKey(object sender,KeyEventArgs e){
        if(!Retrying || retryWorking || TraceOpen || Keyboard.Modifiers!=ModifierKeys.None ||
           e.OriginalSource is not ListBoxItem {DataContext:Proposal row})return;
        e.Handled=RetryShortcut(row,e.Key,e.IsRepeat);
    }
    bool RetryShortcut(Proposal row,Key key,bool repeated){
        if(key is not (Key.Space or Key.Enter))return false;
        if(!repeated){
            if(key==Key.Space)SetRetryChoice(row,!row.Chosen);
            else ShowRetryTrace(row);
        }
        return true;
    }
    void InspectRetry(object sender,RoutedEventArgs e){
        if(sender is Button {DataContext:Proposal row})ShowRetryTrace(row);
    }
    void ShowRetryTrace(Proposal row){
        if(!Retrying || retryWorking || TraceOpen || !row.HasRecord || !proposals.Contains(row))return;
        RetryRows.SelectedItem=row;
        var p=row.Item;
        RetryTraceTitle.Text=row.Name;
        RetryTraceInfo.Text=$"原片 {p.width} × {p.height}  ·  上次试算 {p.measured:N0} B  ·  目标 {p.tested.Limit(p.size):N0} B";
        RetryTraceHint.Text=$"尝试 {row.Attempts} 次  ·  "+(row.CanPick?
            (row.Chosen?"已勾选此方案，返回后可确认采用。":"未勾选此方案，保留上次试算。"):
            row.Attempts==0?row.Detail:row.State=="试算失败"?"试算失败。"+row.Detail:"各档均超出目标，保留上次试算。");
        RetryTraceRows.ItemsSource=row.History;
        RetryOverview.Visibility=Visibility.Collapsed;
        RetryTracePane.Visibility=Visibility.Visible;
        RetryTraceBack.Focus();
    }
    void CloseRetryTrace(object sender,RoutedEventArgs e){
        if(!TraceOpen)return;
        var selected=RetryRows.SelectedItem;
        RetryTracePane.Visibility=Visibility.Collapsed;
        RetryTraceRows.ItemsSource=null;
        RetryOverview.Visibility=Visibility.Visible;
        if(selected==null){RetryRows.Focus();return;}
        RetryRows.ScrollIntoView(selected);
        RetryRows.UpdateLayout();
        if(RetryRows.ItemContainerGenerator.ContainerFromItem(selected) is ListBoxItem entry)entry.Focus();
        else RetryRows.Focus();
    }
}
