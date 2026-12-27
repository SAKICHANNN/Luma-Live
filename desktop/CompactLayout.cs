using System.Windows;
using System.Windows.Controls;

namespace Luma;

public partial class Shell {
    // WorkArea and Window dimensions are both in DIPs and include the frame.
    // Use the primary work area explicitly so that measuring and placement
    // cannot disagree about which monitor owns the first window.
    void PlaceOnDesktop(Rect area){
        if(area.Width<=0 || area.Height<=0)return;
        MinWidth=Math.Min(MinWidth,area.Width);
        MinHeight=Math.Min(MinHeight,area.Height);
        Width=Math.Min(Width,area.Width);
        Height=Math.Min(Height,area.Height);
        Left=area.Left+(area.Width-Width)/2;
        Top=area.Top+(area.Height-Height)/2;
    }

    void KeepSelectionInView(object sender,SizeChangedEventArgs e){
        if(e.NewSize.Height<e.PreviousSize.Height && Current is {} selected)
            Queue.ScrollIntoView(selected);
    }

    // On short screens let the preview and side selectors use the footer
    // row. The trial commands stay below the independently scrolling cards.
    void FitComparison(bool tight){
        if((Grid.GetRowSpan(TrialPreview)==2)==tight)return;
        Grid.SetRowSpan(TrialPreview,tight?2:1);
        Grid.SetColumn(TrialFooter,tight?2:0);
        Grid.SetColumnSpan(TrialFooter,tight?1:3);
        TrialSummary.Margin=new Thickness(0,0,tight?7:16,0);
        TrialStatus.TextWrapping=tight?TextWrapping.Wrap:TextWrapping.NoWrap;
        TrialStatus.MaxHeight=tight?56:double.PositiveInfinity;
        TrialHelp.Visibility=tight?Visibility.Collapsed:Visibility.Visible;
        ShortTrialHelp.Visibility=tight?Visibility.Visible:Visibility.Collapsed;
        RunTrials.VerticalAlignment=tight?VerticalAlignment.Center:VerticalAlignment.Stretch;
    }

    bool compact,shortClient;
    void FitSurface(object sender,SizeChangedEventArgs e){
        bool small=e.NewSize.Width<890 || e.NewSize.Height<600;
        bool tight=e.NewSize.Height<440;
        FitComparison(tight);
        TrialsFrame.Padding=tight?new Thickness(12,6,12,6):
            small?new Thickness(12,9,12,9):new Thickness(20,16,20,16);
        bool shortWindow=e.NewSize.Height<420;
        if(shortWindow!=shortClient){
            shortClient=shortWindow;
            // A nominal 800 x 420 window can lose another row to its title
            // bar. Keep both commands, put the hint on the options button.
            Hint.Visibility=QueueLine.Visibility=shortWindow?Visibility.Collapsed:Visibility.Visible;
            Grid.SetRow(QueueTools,shortWindow?0:2);
            QueueTools.Margin=new Thickness(shortWindow?99:0,0,0,0);
            QueueTitle.Text=shortWindow?"队列":"处理队列";
            QueueTools.VerticalAlignment=shortWindow?VerticalAlignment.Center:VerticalAlignment.Stretch;
            OptionsLine.HorizontalAlignment=shortWindow?HorizontalAlignment.Left:HorizontalAlignment.Stretch;
            WelcomeArt.Height=shortWindow?38:66;
        }
        if(small==compact)return;
        compact=small;
        // Keep the original controls in the same focus tree. In particular,
        // neither photo canvas is scaled or moved into a scroll viewer.
        MainArea.Margin=small?new Thickness(10,5,10,7):new Thickness(27,19,27,20);
        AppHeader.Margin=new Thickness(3,0,3,small?4:10);
        AppHeadRow.Height=new GridLength(small?44:58);
        AppFootRow.Height=new GridLength(small?68:112);
        HomeGap.Width=new GridLength(small?9:18);
        PreviewFrame.Padding=new Thickness(small?7:12);
        ImageLabelRow.Height=new GridLength(small?49:55);
        WelcomeArt.Height=shortWindow?38:small?66:144;
        WelcomeArt.Margin=new Thickness(0,0,0,small?4:13);
        Footer.Margin=new Thickness(0,small?6:16,0,0);
        Footer.Padding=small?new Thickness(13,4,13,4):new Thickness(22,12,22,12);
        Bar.Margin=small?new Thickness(0,5,0,4):new Thickness(0,9,0,7);

        QueueFrame.Padding=small?new Thickness(13,8,13,8):new Thickness(21,18,21,18);
        TargetHeading.Visibility=small?Visibility.Collapsed:Visibility.Visible;
        TargetLabel.Margin=small?new Thickness(5,0,0,0):new Thickness(0,0,0,10);
        TargetLabel.Padding=small?new Thickness(8,6,8,6):new Thickness(14,6,14,6);
        Grid.SetRow(Modes,small?0:1);
        Grid.SetColumnSpan(Modes,small?1:2);
        OptionsLine.Margin=small?new Thickness(1,3,0,3):new Thickness(1,10,0,6);
        QueueLine.Margin=small?new Thickness(0,1,0,3):new Thickness(0,3,0,5);
        Queue.Margin=small?new Thickness(0,2,0,3):new Thickness(0,5,0,8);
        SaveScope.Margin=new Thickness(-2,0,-2,small?3:7);
        Estimate.Margin=new Thickness(2,0,0,small?4:8);
        Start.Height=small?36:46;
        Estimate.MaxHeight=small?32:double.PositiveInfinity;
        Estimate.TextTrimming=small?TextTrimming.CharacterEllipsis:TextTrimming.None;

        // All long lists and parameter details have their own scroll viewers.
        // Give up card padding before taking space from those viewports.
        SettingsFrame.Margin=small?new Thickness(6):new Thickness(24,14,24,14);
        SettingsFrame.Padding=small?new Thickness(12,9,12,9):new Thickness(22,17,22,17);
        BookView.MinHeight=small?0:494;
        PickerFrame.Padding=small?new Thickness(15,11,15,11):new Thickness(24,20,24,20);
        RetryFrame.Padding=small?new Thickness(15,10,15,10):new Thickness(24,19,24,19);
        RetryModes.Margin=small?new Thickness(-3,5,-3,5):new Thickness(-3,11,-3,10);
        RetrySelection.Margin=new Thickness(1,small?4:10,1,0);
        RetryTable.Margin=new Thickness(0,small?5:11,0,small?5:11);
        RetryTable.Padding=small?new Thickness(10,5,8,4):new Thickness(10,9,8,8);

        TrialsFrame.Margin=new Thickness(small?6:18);
        TrialHeader.Margin=new Thickness(2,1,2,small?6:14);
        TrialFooter.Margin=new Thickness(2,small?6:14,2,0);
        CompareSides.Margin=new Thickness(0,small?6:12,0,0);
        TrialTabs.Width=small?288:344;
    }
}
