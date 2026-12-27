using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Luma;

public partial class Shell {
    StackPanel SheetItems;
    void EasyKey(KeyEventArgs e){
        if(EasyShortcut(e.Key,Keyboard.Modifiers,e.IsRepeat))e.Handled=true;
    }
    bool EasyShortcut(Key key,ModifierKeys mods,bool repeat){
        if(!SimpleMode)return false;
        if(verifyingCopies || (repeat && key is Key.Enter or Key.Space))return true;
        if(DetailOpen)return DetailKey(key,mods,repeat);
        if(key==Key.Escape){
            if(repeat)return true;
            if(inlineSession!=null){StopInline();return true;}
            if(SheetOpen)DismissSheet(null,null);
            else if(EasyWorking)RequestEasyStop();
            else if(step!=SimpleStep.Home)ShowHome();
            return true;
        }
        if(!CanChange)return false;
        if(key==Key.O && mods==ModifierKeys.Control){
            if(!repeat)ChooseEasy(null,null);
            return true;
        }
        if(mods==ModifierKeys.None && key is Key.Left or Key.Right && onStage.Length>1){
            EasyNavigate(key==Key.Left?EasyPrev:EasyNext,null);
            return true;
        }
        return false;
    }
    void PrepareSheet(string title,Button owner,bool menu=false){
        StopInline();
        sheetOwner=owner;
        SheetTitle.Text=title;
        SheetScroll.Content=SheetItems=new StackPanel();
        Sheet.HorizontalAlignment=menu?HorizontalAlignment.Right:HorizontalAlignment.Center;
        Sheet.VerticalAlignment=menu?VerticalAlignment.Top:VerticalAlignment.Center;
        Sheet.Margin=menu?new Thickness(14,EasySurface.Margin.Top+44,EasySurface.Margin.Right,14):new Thickness(18);
        Sheet.Width=menu?280:496;
        EasySurface.IsEnabled=false;
        EasyOverlay.Visibility=Visibility.Visible;
        SheetScroll.ScrollToTop();
    }
    Button FirstChoice()=>SheetItems.Children.OfType<Button>().FirstOrDefault(b=>b.Tag is true) ??
        SheetItems.Children.OfType<Button>().FirstOrDefault();
    void FocusSheet(){
        Sheet.UpdateLayout();
        var first=FirstChoice();
        if(first!=null)first.Focus();
        else if(SheetScroll.ScrollableHeight>0)SheetScroll.Focus();
        else SheetClose.Focus();
    }
    void DismissSheet(object sender,RoutedEventArgs e){
        EasyOverlay.Visibility=Visibility.Collapsed;
        EasySurface.IsEnabled=true;
        SheetScroll.Content=SheetItems=null;
        sheetOwner?.Focus();
        sheetOwner=null;
    }
    void OutsideSheet(object s,MouseButtonEventArgs e){
        e.Handled=true;
        DismissSheet(null,null);
    }
    void AddChoice(string title,Action action,bool selected=false){
        var choice=new Button{Content=selected?"✓    "+title:title,Margin=new Thickness(0,2,0,5),
            Style=(Style)EasyRoot.FindResource("Quiet"),FontSize=16,Padding=new Thickness(12,10,12,10),
            Background=selected?new SolidColorBrush(Color.FromRgb(218,231,255)):Brushes.White};
        AutomationProperties.SetName(choice,title+(selected?"，当前选择":""));
        choice.Tag=selected;
        choice.Click+=(_,_)=>{
            if(!SheetOpen || !SheetItems.Children.Contains(choice))return;
            DismissSheet(null,null);action();
        };
        SheetItems.Children.Add(choice);
    }
    void AddNote(string text,bool heading=false){
        SheetItems.Children.Add(new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,
            FontSize=heading?16:14,FontWeight=heading?FontWeights.SemiBold:FontWeights.Normal,
            Foreground=new SolidColorBrush(heading?Color.FromRgb(20,44,86):Color.FromRgb(55,77,112)),
            Margin=new Thickness(2,heading?8:2,9,6),LineHeight=22});
    }
    void Explain(string title,string detail,Button owner){
        if(!CanChange)return;
        PrepareSheet(title,owner);AddNote(detail);FocusSheet();
    }
    void MoreClick(object s,RoutedEventArgs e){
        if(!CanChange)return;
        PrepareSheet("更多",More,true);
        AddChoice("专业模式",OpenProfessional);
        AddChoice("使用帮助",()=>{
            PrepareSheet("使用帮助",More);
            AddNote("怎么保存？",true);
            AddNote("选好 OPPO 实况照片，确认预计大小和保存位置，再点保存。每次都会新建一个文件夹，原片不会被替换或删除。");
            AddNote("照片会有变化吗？",true);
            AddNote("照片和视频会有损压缩。预计大小按每张的目标相加，实际大小会有差别。需要精细调整时，可以进入专业模式。");
            AddNote("请先检查副本",true);
            AddNote("这里用普通亮度预览实况。请在 OPPO 相册确认 HDR、声音和播放效果。副本可能保留位置和声音，分享前请留意。Luma 只在本机处理，不会自动同步。");
            AddNote("Ctrl + O 选择照片，← / → 切换照片，Esc 返回或停止。");
            FocusSheet();
        });
        FocusSheet();
    }
    void TargetClick(object s,RoutedEventArgs e){
        if(!CanChange || step!=SimpleStep.Ready)return;
        PrepareSheet("每张大约多大？",EasyTarget);
        foreach(var (size,text) in new[]{(2,"更省空间"),(3,"日常推荐"),(4,"多留细节")}){
            AddChoice($"{text}      {size} MB",()=>{simpleTarget=size*1_000_000;ReviewSelection();},simpleTarget==size*1_000_000);
        }
        AddNote("实际大小会有差别。原片已不超过目标时会自动跳过。");
        FocusSheet();
    }
    void DetailsClick(object s,RoutedEventArgs e){
        if(!CanChange)return;
        PrepareSheet(step==SimpleStep.Finished?"保存详情":"选择详情",EasyDetails);
        if(step==SimpleStep.Finished){
            var saved=toSave.Where(p=>p.result!="").ToArray();
            if(saved.Length>0){
                AddNote($"已保存 {saved.Length} 张副本",true);
                AddNote(simpleOutput);
                foreach(var p in saved)AddNote(p.FileName+"   →   "+Path.GetFileName(p.result)+"   ·   "+FriendlyBytes(p.bytes));
            }
            foreach(var p in toSave.Where(p=>p.NeedsReview)){
                AddNote("请先核对保存结果",true);
                AddNote(p.FileName+" 可能已经保存。请先查看文件夹，需要重试时再到专业模式核对。");
                AddNote(p.reviewDirectory);
            }
            if(failures.Count>0){
                AddNote($"未能保存 {failures.Count} 张",true);
                foreach(var note in failures)AddNote(note.Name+"   ·   "+note.Reason);
            }
            if(remaining>0){
                AddNote($"未处理 {remaining} 张",true);
                foreach(var p in toSave.TakeLast(remaining))AddNote(p.FileName);
            }
        }
        int skipped=omitted.Count+simplePhotos.Count-toSave.Length;
        if(skipped>0){
            AddNote($"本次选择 {simplePhotos.Count+omitted.Count+notChecked} 张，跳过 {skipped} 张",true);
            foreach(var note in omitted)AddNote(note.Name+"   ·   "+note.Reason);
            var excluded=simplePhotos.Except(toSave).ToArray();
            foreach(var p in excluded)AddNote(p.FileName+"   ·   "+OmitWhy(p));
            var previous=excluded.Where(p=>!NeedsAttention(p) && AlreadySaved(p)).ToArray();
            if(previous.Length>0)AddChoice("查看之前的副本",()=>_ = RevealCopies(previous,OpenFolder));
        }
        if(notChecked>0)AddNote($"检查已停止，还有 {notChecked} 张未检查。");
        FocusSheet();
    }
}
