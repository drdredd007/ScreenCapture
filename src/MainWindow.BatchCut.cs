using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Moments;

public partial class MainWindow
{
    readonly HashSet<string> batchSelection=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,(Button Card,CheckBox Check)> visibleBatchBoxes=new(StringComparer.OrdinalIgnoreCase);
    bool batchMode,batchSending;

    void ToggleBatchMode(object sender,RoutedEventArgs e){
        if(batchSending)return;
        batchMode=!batchMode;
        batchSelection.Clear();
        BatchPanel.Visibility=batchMode?Visibility.Visible:Visibility.Collapsed;
        BatchModeButton.Content=batchMode?"Exit selection":"Batch auto-cut";
        if(batchMode){
            BatchBefore.Text=Home.N(cfg.LolAutoSave.CutBefore);
            BatchAfter.Text=Home.N(cfg.LolAutoSave.CutAfter);
        }
        RenderLibrary();
    }

    void BindBatchCard(LibraryEntry entry,Button card,StackPanel words){
        int kills=entry.KillTimes.Length,deaths=entry.DeathTimes.Length;
        if(kills+deaths==0){
            card.IsEnabled=false;
            card.ToolTip="No kill or death markers in this recording.";
            return;
        }
        string path=entry.File.FullName;
        var check=new CheckBox{Content=$"Kills {kills}   ·   Deaths {deaths}",IsHitTestVisible=false,
            Focusable=false,Margin=new Thickness(0,6,0,0)};
        words.Children.Add(check);
        visibleBatchBoxes[path]=(card,check);
        card.Click+=(_,_)=>{
            if(batchSending)return;
            if(!batchSelection.Add(path))batchSelection.Remove(path);
            UpdateBatchControls();
        };
    }

    void SelectVisibleRecordings(object sender,RoutedEventArgs e){
        if(batchSending)return;
        var paths=visibleBatchBoxes.Keys;
        if(paths.All(batchSelection.Contains))batchSelection.ExceptWith(paths);
        else batchSelection.UnionWith(paths);
        UpdateBatchControls();
    }

    void BatchOptionsChanged(object sender,RoutedEventArgs e)=>UpdateBatchControls();

    bool BatchTiming(out double before,out double after){
        bool validBefore=DeathMontage.TrySeconds(BatchBefore.Text,out before);
        bool validAfter=DeathMontage.TrySeconds(BatchAfter.Text,out after);
        return validBefore && validAfter && before+after>0;
    }

    double[] BatchTimes(LibraryEntry entry)=>BatchEvent.SelectedIndex==1?entry.DeathTimes:entry.KillTimes;

    void UpdateBatchControls(){
        if(!batchMode || BatchSummary==null)return;
        foreach(var (path,controls) in visibleBatchBoxes){
            bool selected=batchSelection.Contains(path);
            controls.Check.IsChecked=selected;
            controls.Card.Background=(Brush)FindResource(selected?"SelectedSurface":"Panel");
        }
        int count=libraryEntries.Where(entry=>batchSelection.Contains(entry.File.FullName)).Sum(entry=>BatchTimes(entry).Length);
        bool valid=BatchTiming(out _,out _);
        BatchOptions.IsEnabled=BatchModeButton.IsEnabled=!batchSending;
        BatchVisible.IsEnabled=visibleBatchBoxes.Count>0;
        BatchVisible.Content=visibleBatchBoxes.Count>0 && visibleBatchBoxes.Keys.All(batchSelection.Contains)?"Deselect visible":"Select visible";
        BatchSend.IsEnabled=!batchSending && count>0 && valid;
        if(batchSending)BatchSummary.Text="Adding episodes to the timeline…";
        else if(!valid)BatchSummary.Text=$"Use 0–{MatchHighlights.AutoCutMargin} seconds on each side and a positive total.";
        else if(batchSelection.Count==0)BatchSummary.Text="Select recordings below.";
        else BatchSummary.Text=$"{batchSelection.Count} selected   ·   {count} {(BatchEvent.SelectedIndex==1?"deaths":"kills")}   ·   Oldest recording first";
    }

    async void SendBatchClick(object sender,RoutedEventArgs e){
        if(!batchMode || batchSending || quitting || installingUpdate || updateHandedOff || !BatchTiming(out double before,out double after))return;
        var sources=new List<TimelineSource>();
        foreach(var entry in libraryEntries.Where(e=>batchSelection.Contains(e.File.FullName))
            .OrderBy(e=>e.File.CreationTimeUtc).ThenBy(e=>e.File.FullName,StringComparer.OrdinalIgnoreCase)){
            var times=BatchTimes(entry);
            if(times.Length>0)sources.Add(new(entry.File.FullName,media=>DeathMontage.Ranges(times,before,after,times.Length,media)));
        }
        if(sources.Count==0)return;
        batchSending=true;UpdateBatchControls();
        try{
            int count=await Editing.OpenTimeline().AppendSources(sources.ToArray());
            Message(count==1?"1 clip added to the timeline.":$"{count} clips added to the timeline.");
        }catch(OperationCanceledException){if(!quitting)Message("Timeline insertion canceled.");}
        catch(Exception ex){if(!quitting)Message(ex.Message);Home.Log("Library auto-cut: "+ex.Message);}
        finally{batchSending=false;if(!quitting)UpdateBatchControls();}
    }
}
