using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Automation;

namespace Moments;

public partial class MainWindow
{
    readonly HashSet<string> batchSelection=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,Button> visibleCards=new(StringComparer.OrdinalIgnoreCase);
    LibraryEntry[] visibleLibrary=[];
    string? selectionAnchor;
    bool batchSending;

    void ClearLibrarySelection(object sender,RoutedEventArgs e){
        if(libraryBusy)return;
        selectionAnchor=null;
        batchSelection.Clear();
        UpdateBatchControls();
    }

    void BindLibraryCard(LibraryEntry entry,Button card){
        string path=entry.File.FullName;
        visibleCards[path]=card;
        card.PreviewMouseLeftButtonDown+=(_,e)=>{
            var modifiers=Keyboard.Modifiers;
            if((modifiers&(ModifierKeys.Control|ModifierKeys.Shift))==0)return;
            e.Handled=true;
            card.Focus();
            SelectRecording(path,modifiers);
        };
        card.Click+=(_,e)=>{if(e.Source==card)SelectRecording(path,Keyboard.Modifiers);};
        card.MouseDoubleClick+=(_,e)=>{
            if(e.ChangedButton!=MouseButton.Left || Keyboard.Modifiers!=ModifierKeys.None)return;
            // Keep chapter and auto-cut buttons responsible for their own gestures.
            var element=e.OriginalSource as DependencyObject;
            while(element is Visual && element is not Button)element=VisualTreeHelper.GetParent(element);
            if(element!=card)return;
            e.Handled=true;OpenLibraryClip(path);
        };
        card.PreviewKeyDown+=(_,e)=>{
            if(e.OriginalSource!=card)return;
            if(e.Key==Key.Enter){e.Handled=true;OpenLibraryClip(path);}
            else if(e.Key==Key.Escape){e.Handled=true;ClearLibrarySelection(card,e);}
            else if(e.Key==Key.A && Keyboard.Modifiers==ModifierKeys.Control){
                e.Handled=true;
                if(!libraryBusy){batchSelection.UnionWith(visibleCards.Keys);UpdateBatchControls();}
            }
        };

    }

    internal void SelectRecording(string path,ModifierKeys modifiers){
        if(libraryBusy || !visibleCards.ContainsKey(path))return;
        bool toggle=modifiers.HasFlag(ModifierKeys.Control);
        if(modifiers.HasFlag(ModifierKeys.Shift)){
            int first=Array.FindIndex(visibleLibrary,e=>string.Equals(e.File.FullName,selectionAnchor,StringComparison.OrdinalIgnoreCase));
            int last=Array.FindIndex(visibleLibrary,e=>string.Equals(e.File.FullName,path,StringComparison.OrdinalIgnoreCase));
            if(first<0){first=last;selectionAnchor=path;}
            if(!toggle)batchSelection.Clear();
            for(int i=Math.Min(first,last);i<=Math.Max(first,last);i++)batchSelection.Add(visibleLibrary[i].File.FullName);
        }else{
            selectionAnchor=path;
            if(!toggle)batchSelection.Clear();
            if(!batchSelection.Add(path))batchSelection.Remove(path);
        }
        UpdateBatchControls();
    }

    void SelectVisibleRecordings(object sender,RoutedEventArgs e){
        if(libraryBusy)return;
        var paths=visibleCards.Keys;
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
        if(BatchSummary==null)return;
        var normal=(Brush)FindResource("Panel");
        var selectedSurface=(Brush)FindResource("SelectedSurface");
        var border=(Brush)FindResource("Line");
        var accent=(Brush)FindResource("Mint");
        foreach(var (path,card) in visibleCards){
            bool selected=batchSelection.Contains(path);
            card.Background=selected?selectedSurface:normal;
            card.BorderBrush=selected?accent:border;
            AutomationProperties.SetItemStatus(card,selected?"Selected":"");
        }
        BatchPanel.Visibility=batchSelection.Count==0?Visibility.Collapsed:Visibility.Visible;
        int count=libraryEntries.Where(entry=>batchSelection.Contains(entry.File.FullName)).Sum(entry=>BatchTimes(entry).Length);
        bool valid=BatchTiming(out _,out _);
        BatchOptions.IsEnabled=!libraryBusy;
        BatchVisible.IsEnabled=visibleCards.Count>0;
        BatchVisible.Content=visibleCards.Count>0 && visibleCards.Keys.All(batchSelection.Contains)?"Deselect visible":"Select visible";
        BatchSend.IsEnabled=!libraryBusy && count>0 && valid;
        if(deleteWork!=null)BatchSummary.Text="Deleting selected recordings…";
        else if(batchSending)BatchSummary.Text="Adding episodes to the timeline…";
        else if(!valid)BatchSummary.Text=$"Use 0–{MatchHighlights.AutoCutMargin} seconds on each side and a positive total.";
        else if(batchSelection.Count==0)BatchSummary.Text="Select recordings below.";
        else BatchSummary.Text=$"{batchSelection.Count} selected   ·   {count} {(BatchEvent.SelectedIndex==1?"deaths":"kills")}   ·   Oldest recording first";
    }

    async void SendBatchClick(object sender,RoutedEventArgs e){
        if(libraryBusy || quitting || installingUpdate || updateHandedOff || !BatchTiming(out double before,out double after))return;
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
