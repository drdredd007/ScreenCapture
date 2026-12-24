using System.Windows;
using System.Windows.Controls;

namespace Moments;

public partial class Editor
{
    bool revealAutoCut;
    internal void ShowAutoCut(){
        revealAutoCut=true;
        if(AutoCutSection.Visibility==Visibility.Visible){
            revealAutoCut=false;
            Dispatcher.InvokeAsync(()=>{if(!closing){AutoCutSection.BringIntoView();AutoCutTarget.Focus();}});
        }
    }

    void LoadAutoCut(){
        if(info==null)return;
        var targets=DeathMontage.Targets(gameEvents,info.Duration);
        if(targets.Length==0)return;
        var options=workspace.Preferences.LolAutoSave;
        AutoCutBefore.Text=Home.N(options.CutBefore);
        AutoCutAfter.Text=Home.N(options.CutAfter);
        AutoCutTarget.ItemsSource=targets;AutoCutTarget.SelectedIndex=0;
        AutoCutSection.Visibility=Visibility.Visible;
        if(revealAutoCut)ShowAutoCut();
    }

    void AutoCutTargetChanged(object sender,SelectionChangedEventArgs e){
        if(AutoCutTarget.SelectedItem is not DeathMontage target)return;
        int previous=AutoCutCount.SelectedIndex;
        AutoCutCount.ItemsSource=Enumerable.Range(0,target.Times.Length)
            .Select(n=>n==0?$"All ({target.Times.Length})":$"First {n}").ToArray();
        AutoCutCount.SelectedIndex=previous>0 && previous<target.Times.Length?previous:0;
        RefreshAutoCut();
    }

    void AutoCutLengthChanged(object sender,RoutedEventArgs e)=>RefreshAutoCut();

    Interval[] AutoCutPlan(out double before,out double after,out string summary){
        before=after=0;summary="";
        if(info==null || AutoCutTarget.SelectedItem is not DeathMontage target || AutoCutCount.SelectedIndex<0)return [];
        if(!DeathMontage.TrySeconds(AutoCutBefore.Text,out before) || !DeathMontage.TrySeconds(AutoCutAfter.Text,out after)){
            summary="Enter 0 to "+MatchHighlights.AutoCutMargin+" seconds on each side.";return [];
        }
        int limit=AutoCutCount.SelectedIndex==0?target.Times.Length:AutoCutCount.SelectedIndex;
        var ranges=target.Ranges(before,after,limit,info);
        summary=ranges.Length==0?"Include at least one video frame.":$"{ranges.Length} clip{(ranges.Length==1?"":"s")} · {ranges.Sum(r=>r.End-r.Start):0.##} s total";
        return ranges;
    }

    void RefreshAutoCut(){
        if(AutoCutToTimeline==null)return;
        var ranges=AutoCutPlan(out _,out _,out string summary);
        AutoCutSummary.Text=summary;
        AutoCutToTimeline.IsEnabled=AutoCutExport.IsEnabled=ready && !closing && !sending && exporting==null && ranges.Length>0;
    }

    async void AutoCutActionClick(object sender,RoutedEventArgs e){
        if(!ready || closing || sending || exporting!=null || AutoCutTarget.SelectedItem is not DeathMontage target)return;
        var ranges=AutoCutPlan(out double before,out double after,out _);
        if(ranges.Length==0)return;
        var prefs=workspace.Preferences;
        prefs.LolAutoSave.CutBefore=before;prefs.LolAutoSave.CutAfter=after;
        try{prefs.Save();}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){Home.Log("Auto-cut preferences: "+ex.Message);}
        if(sender==AutoCutToTimeline){
            string message=ranges.Length==1?"1 clip added to the timeline.":$"{ranges.Length} clips added to the timeline.";
            await AppendToTimeline(ranges,message);
        }else{
            await RunExport(target.Name+" · death montage","mp4",ranges);
        }
    }
}
