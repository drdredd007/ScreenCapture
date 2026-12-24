using System.Collections.Generic;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace Moments;
internal static class FeatureUiChecks
{
    static void Require(bool ok,string message){if(!ok)throw new Exception(message);}
    static T Find<T>(Window w,string name) where T:class=>(T)w.FindName(name);
    static void Click(Window w,string name)=>Find<Button>(w,name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    static async Task Layout(Window w){await w.Dispatcher.InvokeAsync(()=>w.UpdateLayout(),DispatcherPriority.ApplicationIdle);await Task.Delay(100);}
    static async Task Ready(Window w){
        for(int i=0;i<100;i++){if(Find<Button>(w,"CheckUpdateButton").IsEnabled)return;await Task.Delay(50);}
        throw new Exception("Update UI did not finish the request");
    }
    static IEnumerable<Button> Cards(Window w)=>Find<StackPanel>(w,"ClipList").Children.OfType<Panel>().SelectMany(p=>p.Children.OfType<Button>());
    static IEnumerable<Image> Images(DependencyObject root){
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
            var child=VisualTreeHelper.GetChild(root,i);if(child is Image image)yield return image;
            foreach(var nested in Images(child))yield return nested;
        }
    }
    static async Task Thumbnails(Window window){
        for(int i=0;i<300;i++){
            var images=Images(Find<StackPanel>(window,"ClipList")).Where(i=>Equals(i.Tag,"ClipThumbnail")).ToArray();
            if(images.Length==8 && images.All(image=>image.Source!=null))return;
            await Task.Delay(100);
        }
        throw new Exception("Library thumbnails did not finish loading");
    }
    static void Shot(Window w,string file){
        w.UpdateLayout();var bmp=new RenderTargetBitmap((int)Math.Ceiling(w.ActualWidth),(int)Math.Ceiling(w.ActualHeight),96,96,PixelFormats.Pbgra32);
        bmp.Render(w);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));using var output=File.Create(file);png.Save(output);
    }
    static async Task CheckBatchCut(MainWindow window,string source,string legacy,string reports){
        var search=Find<TextBox>(window,"Search");
        var champion=Find<ComboBox>(window,"ChampionFilter");
        var kind=Find<ComboBox>(window,"BatchEvent");
        var summary=Find<TextBlock>(window,"BatchSummary");
        var send=Find<Button>(window,"BatchSend");
        await Layout(window);
        Require(!send.IsEnabled && Cards(window).Count()==1,"library should start with no selections");
        var card=Cards(window).Single();
        card.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(send.IsEnabled && !Application.Current.Windows.OfType<Editor>().Any(),"single click opened a preview");
        card.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=Control.MouseDoubleClickEvent});
        var opened=Application.Current.Windows.OfType<Editor>().Single();opened.Close();
        for(int i=0;i<300 && opened.IsVisible;i++)await Task.Delay(50);
        champion.SelectedIndex=0;search.Text="";await Layout(window);
        var cards=Cards(window).ToArray();
        string FileOf(Button c)=>Path.Combine(Home.Videos,(string)c.ToolTip);
        int[] Selected()=>cards.Select((c,i)=>(c,i)).Where(x=>AutomationProperties.GetItemStatus(x.c)=="Selected").Select(x=>x.i).ToArray();
        cards[5].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        window.SelectRecording(FileOf(cards[2]),ModifierKeys.Control);
        Require(Selected().SequenceEqual(new[]{2,5}),"Ctrl did not add noncontiguous recordings");
        window.SelectRecording(FileOf(cards[2]),ModifierKeys.Control);
        Require(Selected().SequenceEqual(new[]{5}),"Ctrl did not toggle a selected recording off");
        window.SelectRecording(FileOf(cards[0]),ModifierKeys.Shift);
        Require(Selected().SequenceEqual(new[]{0,1,2}),"reverse Shift range excluded an endpoint");
        window.SelectRecording(FileOf(cards[6]),ModifierKeys.Control);
        window.SelectRecording(FileOf(cards[7]),ModifierKeys.Control|ModifierKeys.Shift);
        Require(Selected().SequenceEqual(new[]{0,1,2,6,7}),"Ctrl+Shift lost the existing selection or crossed the wrong date group");
        cards.Single(c=>FileOf(c)==source).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        search.Text="sample 02";Click(window,"TilesViewButton");await Layout(window);
        Require(Cards(window).Count()==1,"tile filter did not restrict visible recording");
        Click(window,"BatchVisible");await Layout(window);
        Require(summary.Text.Contains("2 selected") && summary.Text.Contains("3 kills"),"hidden selection, old unidentified kill or deduplication");
        search.Text="";Find<TextBox>(window,"BatchBefore").Text="0";
        Find<TextBox>(window,"BatchAfter").Text="0";
        Require(!send.IsEnabled,"empty batch duration");
        Find<TextBox>(window,"BatchBefore").Text="0,4";Find<TextBox>(window,"BatchAfter").Text="0.6";
        window.Width=1090;window.Height=750;await Layout(window);
        var scroll=Find<ScrollViewer>(window,"LibraryScroll");
        var sendPosition=send.TranslatePoint(new Point(),window);
        scroll.ScrollToEnd();await Layout(window);
        Require(scroll.VerticalOffset>0 && sendPosition==send.TranslatePoint(new Point(),window),"library batch actions scrolled away");
        scroll.ScrollToHome();await Layout(window);
        Shot(window,Path.Combine(reports,"library-batch-auto-cut.png"));
        int exports=Directory.GetFiles(Home.Exports,"*.mp4").Length;
        Click(window,"BatchSend");
        for(int i=0;i<400 && !send.IsEnabled;i++)await Task.Delay(50);
        var timeline=Application.Current.Windows.OfType<AssemblyWindow>().Single();
        var clips=Sequence.Load(timeline.ProjectFile).Clips.Where(c=>c.Lane>0).ToArray();
        Require(clips.Length==3 && clips.Select(c=>c.File).SequenceEqual(new[]{source,source,legacy}) &&
            clips.Select(c=>c.In).SequenceEqual(new[]{78,118,58}) && clips.Select(c=>c.Start).SequenceEqual(new[]{0,5,10}) &&
            clips.All(c=>c.Length==5),"wrong sources, order or lengths in bulk kill insertion");
        kind.SelectedIndex=1;await Layout(window);
        Require(summary.Text.Contains("2 deaths"),"records without deaths contributed episodes");
        Click(window,"BatchSend");
        for(int i=0;i<400 && !send.IsEnabled;i++)await Task.Delay(50);
        var all=Sequence.Load(timeline.ProjectFile).Clips.Where(c=>c.Lane>0).ToArray();
        Require(all.Length==5 && all.Take(3).SequenceEqual(clips) && all.Skip(3).All(c=>c.File==source) &&
            all.Skip(3).Select(c=>c.In).SequenceEqual(new[]{198,258}),"bulk own deaths changed existing edits or used wrong events");
        Click(timeline,"UndoButton");Require(Sequence.Load(timeline.ProjectFile).Clips.SequenceEqual(clips),"one undo should remove one whole library batch");
        Click(timeline,"UndoButton");Require(Sequence.Load(timeline.ProjectFile).End==0 && Directory.GetFiles(Home.Exports,"*.mp4").Length==exports,"batch left timeline clips or intermediate MP4");
        timeline.Close();for(int i=0;i<400 && timeline.IsVisible;i++)await Task.Delay(50);
        Click(window,"BatchClear");Click(window,"ListViewButton");
    }

    static async Task CheckDelete(MainWindow window,string source){
        // Use only the two disposable copies created by this UI fixture.
        string a=Directory.GetFiles(Home.Videos,"sample 07*.mp4").Single(), b=Directory.GetFiles(Home.Videos,"sample 08*.mp4").Single();
        foreach(string file in new[]{a,b})new ClipEvents("League of Legends",[new("Death",1,1)]).Save(file);
        await Media.Thumbnail(new FileInfo(a));await Media.Thumbnail(new FileInfo(b));
        string thumbA=Media.ThumbnailPath(new FileInfo(a)),thumbB=Media.ThumbnailPath(new FileInfo(b));
        Click(window,"CaptureNav");Click(window,"LibraryNav");await Layout(window);
        window.SelectRecording(a,ModifierKeys.None);window.SelectRecording(b,ModifierKeys.Control);
        var search=Find<TextBox>(window,"Search");search.Text="sample 07";await Layout(window);

        async Task Confirm(bool yes,bool viaKey,int count,int hidden){
            bool matches=false;
            var answer=window.Dispatcher.InvokeAsync(()=>{
                var dialog=Application.Current.Windows.OfType<DeleteRecordingsDialog>().Single();
                try{
                    matches=Find<ListBox>(dialog,"FileList").Items.Count==count && Find<Button>(dialog,"CancelDelete").IsDefault &&
                        (hidden==0 || Find<TextBlock>(dialog,"Details").Text.Contains($"{hidden} hidden"));
                    if(yes)Click(dialog,"ConfirmDelete");
                }finally{if(dialog.IsVisible)dialog.Close();}
            },DispatcherPriority.Background);
            if(viaKey){
                var card=Cards(window).Single();card.Focus();
                card.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(window)!,Environment.TickCount,Key.Delete){RoutedEvent=Keyboard.PreviewKeyDownEvent});
            }else Click(window,"DeleteRecordings");
            await answer.Task;Require(matches,"wrong selection, hidden count or default in delete confirmation");
            for(int i=0;i<200 && !Find<WrapPanel>(window,"BatchOptions").IsEnabled;i++)await Task.Delay(30);
        }

        await Confirm(false,true,2,1);
        Require(File.Exists(a) && File.Exists(b) && File.Exists(thumbA) && File.Exists(a+".events.json"),"canceling deletion changed files");
        using(var locked=new FileStream(b,FileMode.Open,FileAccess.Read,FileShare.Read)){
            await Confirm(true,false,2,1);
            Require(!File.Exists(a) && !File.Exists(thumbA) && !File.Exists(a+".events.json"),"confirmed recording, cache or markers survived");
            Require(File.Exists(b) && File.Exists(thumbB) && File.Exists(b+".events.json"),"failed deletion removed the locked recording or its data");
        }
        search.Text="sample 08";await Layout(window);
        Require(Cards(window).Count()==1 && AutomationProperties.GetItemStatus(Cards(window).Single())=="Selected","failed recording was not kept selected for retry");
        await Confirm(true,false,1,0);
        Require(!File.Exists(b) && !File.Exists(thumbB) && !File.Exists(b+".events.json") && !Cards(window).Any() &&
            File.Exists(source) && File.Exists(source+".events.json"),"retry failed or unselected recording modified");
    }

    static async Task CheckLargeLibrary(MainWindow window,string source,Action<string> note){
        Click(window,"CaptureNav");
        string folder=Directory.CreateDirectory(Path.Combine(Home.Videos,"large-catalog-fixture")).FullName;
        string sample=Path.Combine(folder,"bulk-000.mp4");
        await Proc.Run("ffmpeg",["-v","error","-y","-i",source,"-t","0.2","-c","copy",sample]);
        var files=Enumerable.Range(0,274).Select(i=>Path.Combine(folder,$"bulk-{i:000}.mp4")).ToArray();
        var date=DateTime.Today.AddDays(-2).AddHours(12);
        for(int i=0;i<files.Length;i++){
            if(i!=0)File.Copy(sample,files[i],true);
            File.SetCreationTime(files[i],date.AddSeconds(i));
            new ClipEvents("League of Legends",[new("Death",.1,100)]).Save(files[i]);
        }
        Find<TextBox>(window,"Search").Text="bulk-";
        var elapsed=System.Diagnostics.Stopwatch.StartNew();Click(window,"LibraryNav");
        async Task Until(Func<bool> ready){
            for(int i=0;i<300;i++){if(ready())return;await Task.Delay(50);}
            throw new Exception("Large library timed out: "+Find<TextBlock>(window,"LibraryCount").Text);
        }
        await Until(()=>Cards(window).Any(c=>Equals(c.ToolTip,"bulk-273.mp4")));
        var firstPaint=elapsed.Elapsed;
        await Until(()=>Images(Find<StackPanel>(window,"ClipList")).Any(i=>Equals(i.Tag,"ClipThumbnail") && i.Source!=null));
        Require(Cards(window).Count()<60 && !File.Exists(Media.ThumbnailPath(new FileInfo(files[137]))),"offscreen catalog eagerly created controls or decoded thumbnails");
        window.SelectRecording(files[^1],ModifierKeys.None);
        Find<ScrollViewer>(window,"LibraryScroll").ScrollToEnd();
        await Until(()=>Cards(window).Any(c=>Equals(c.ToolTip,"bulk-000.mp4")));
        window.SelectRecording(files[0],ModifierKeys.Shift);
        Require(Find<TextBlock>(window,"BatchSummary").Text.Contains("274 selected"),"range selection omitted unrealized cards");
        note($"Cold filtered library: 274 recordings, first cards in {firstPaint.TotalMilliseconds:F0} ms, direct jump and Shift selection across all 274 passed.");
        Click(window,"BatchClear");Click(window,"CaptureNav");
        Find<TextBox>(window,"Search").Text="does-not-exist";Click(window,"LibraryNav");
    }

    public static async Task Run(Action<string> note,string reportDirectory){
        new Settings{Auto=false,LibraryTiles=false}.Save();
        string source=Path.Combine(Home.Videos,"LoL · Match highlights.mp4");
        await Proc.Run("ffmpeg",["-v","error","-y","-f","lavfi","-i","testsrc2=size=320x180:rate=5","-t","80","-c:v","libx264","-preset","ultrafast",source]);
        for(int i=2;i<=8;i++)File.Copy(source,Path.Combine(Home.Videos,$"sample {i:00} — a longer recording name for layout.mp4"));
        File.SetCreationTime(source,DateTime.Now.AddDays(-1));
        ClipEvents.Write(source,0,80,[new("1","My kills",720,16,16,"Ashe"),new("2","My kills",728,24,24,"Ashe"),new("death1","My deaths",740,40,40),new("death2","My deaths",752,52,52),new("3","Double kill",728,24,24),new("4","Triple kill",1121,68,68)]);
        var metadata=ClipEvents.Read(source)!;
        (metadata with{Match=new("Jinx","Jinx",new(14,3,8),1961,true)}).Save(source);
        string incomplete=Path.Combine(Home.Videos,"sample 02 — a longer recording name for layout.mp4");
        new ClipEvents("League of Legends",[new("Kill",12,120),new("My kills",12,120),new("Double kill",12,120)],new("Ashe","Ashe",new(0,0,1))).Save(incomplete);
        var releases=new FakeReleases{Tag="v9.0.0",Delay=150};
        var installer=new FakeInstaller();bool restart=false;
        var window=new MainWindow(new UpdateService(new HttpClient(releases)),installer,()=>restart=true);window.Show();await Layout(window);
        Click(window,"LibraryNav");await Layout(window);
        Require(Cards(window).Count()==8,"List view lost recordings");
        Require(Cards(window).Any(c=>Text(c).Contains("Kill ×2")&&Text(c).Contains("Double kill")&&Text(c).Contains("Triple kill")),"list event labels missing");
        // Let real thumbnail generation finish before rendering the preview.
        await Thumbnails(window);await Layout(window);Shot(window,Path.Combine(reportDirectory,"library-list.png"));
        Click(window,"TilesViewButton");await Layout(window);
        Require(Cards(window).Count()==8 && Settings.Load().LibraryTiles,"tile switch/persistence");
        Require(Cards(window).Any(c=>Text(c).Contains("Kill ×2")&&Text(c).Contains("Triple kill")),"tile event labels missing");
        Require(Find<StackPanel>(window,"ClipList").Children.OfType<WrapPanel>().Count()==2,"tile date grouping");
        await Thumbnails(window);Shot(window,Path.Combine(reportDirectory,"library-tiles.png"));
        window.Width=850;window.Height=590;await Layout(window);
        foreach(var wrap in Find<StackPanel>(window,"ClipList").Children.OfType<WrapPanel>())foreach(var card in wrap.Children.OfType<Button>())
            Require(card.ActualWidth<=wrap.ActualWidth && card.ActualHeight>100,"tile exceeds viewport or preview missing");
        Shot(window,Path.Combine(reportDirectory,"library-tiles-compact.png"));
        var championFilter=Find<ComboBox>(window,"ChampionFilter");
        Require(championFilter.Items.Cast<object>().Select(x=>x.ToString()).SequenceEqual(new[]{"All champions","Ashe","Jinx"}),"wrong champion filter options");
        championFilter.SelectedIndex=1;await Layout(window);
        Require(Cards(window).Count()==1 && Text(Cards(window).Single()).Contains("last seen"),"partial match presented as final or wrong champion");
        championFilter.SelectedIndex=2;await Layout(window);
        Require(Cards(window).Count()==1 && Text(Cards(window).Single()).Contains("Victory") && Text(Cards(window).Single()).Contains("14 / 3 / 8 KDA") &&
            Text(Cards(window).Single()).Contains("32:41 match") && Images(Cards(window).Single()).Any(i=>Equals(i.Tag,"ChampionPortrait") && i.Source is CroppedBitmap),
            "champion card, match clock or offline portrait missing");
        Find<TextBox>(window,"Search").Text="sample";await Layout(window);Require(!Cards(window).Any(),"text search bypassed champion filter");
        Find<TextBox>(window,"Search").Text="jiNX";await Layout(window);Require(Cards(window).Count()==1,"champion search case handling");
        championFilter.SelectedIndex=0;
        Find<TextBox>(window,"Search").Text="";await Layout(window);Require(Cards(window).Count()==8,"legacy recordings missing after reset");
        championFilter.SelectedIndex=2;
        Find<TextBox>(window,"Search").Text="Match highlights";await Layout(window);Require(Cards(window).Count()==1,"tile search differs from list search");await Layout(window);Shot(window,Path.Combine(reportDirectory,"library-event-badges-tiles.png"));
        Click(window,"ListViewButton");await Layout(window);Require(Cards(window).Count()==1 && !Settings.Load().LibraryTiles,"list switch lost filter or persistence");Shot(window,Path.Combine(reportDirectory,"library-event-badges-list.png"));
        Require(championFilter.SelectedItem?.ToString()=="Jinx","view switch reset champion filter");
        Click(window,"CaptureNav");Click(window,"LibraryNav");await Layout(window);
        Require(championFilter.SelectedItem?.ToString()=="Jinx" && Cards(window).Count()==1,"library refresh reset champion filter");
        var triple=DescendantButtons(Cards(window).Single()).Single(b=>Text(b).Contains("Triple kill"));
        triple.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var preview=Application.Current.Windows.OfType<Editor>().Single();
        for(int i=0;i<150 && !Find<Button>(preview,"SelectionToTimelineButton").IsEnabled;i++)await Task.Delay(50);
        Require(Math.Abs(Find<Slider>(preview,"Timeline").Value-68)<.01,"library event opened at wrong time");
        var secondMark=DescendantButtons(Cards(window).Single()).Single(b=>Text(b).Contains("Double kill"));
        secondMark.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(Application.Current.Windows.OfType<Editor>().Single()==preview && Math.Abs(Find<Slider>(preview,"Timeline").Value-24)<.01,"second jump reopened the same clip");
        var kills=DescendantButtons(Cards(window).Single()).Single(b=>Text(b).Contains("Kill ×2"));
        kills.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var choices=kills.ContextMenu.Items.OfType<MenuItem>().ToArray();
        Require(choices.Length==2 && choices[0].Header.ToString()!.Contains("00:16") && choices[1].Header.ToString()!.Contains("00:24"),"repeated events did not expose distinct times");
        choices[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));kills.ContextMenu.IsOpen=false;
        Require(Math.Abs(Find<Slider>(preview,"Timeline").Value-16)<.01,"repeated event opened at wrong time");
        Require(DescendantButtons(Cards(window).Single()).Any(b=>Text(b).Contains("Auto-cut")),"missing auto-cut library entry");
        var targets=Find<ComboBox>(preview,"AutoCutTarget");
        Require(targets.Items.Cast<object>().Select(t=>t.ToString()).SequenceEqual(new[]{"Kills · Ashe (2)","My deaths (2)"}),"wrong death targets");
        Require(Find<TextBlock>(preview,"AutoCutSummary").Text.Contains("2 clips · 2 s"),"default death window is not one second");
        targets.SelectedIndex=1;Find<ComboBox>(preview,"AutoCutCount").SelectedIndex=1;
        var before=Find<TextBox>(preview,"AutoCutBefore");before.Text="6";
        Require(!Find<Button>(preview,"AutoCutExport").IsEnabled && !Find<Button>(preview,"AutoCutToTimeline").IsEnabled,"invalid duration enabled an auto-cut action");
        before.Text="0,4";Find<TextBox>(preview,"AutoCutAfter").Text="0.6";
        Require(Find<TextBlock>(preview,"AutoCutSummary").Text.Contains("1 clip · 1 s"),"duration preview or episode limit");
        Find<StackPanel>(preview,"AutoCutSection").BringIntoView();await Layout(preview);
        Shot(preview,Path.Combine(reportDirectory,"death-montage.png"));
        Click(preview,"AutoCutExport");
        for(int i=0;i<300 && !Find<Button>(preview,"AutoCutExport").IsEnabled;i++)await Task.Delay(100);
        string output=Directory.GetFiles(Home.Exports,"*My deaths*death montage*.mp4").Single();
        Require(Math.Abs((await Media.Probe(output)).Duration-1)<.12 && Settings.Load().LolAutoSave.CutBefore==.4,"real own-death MP4, count or persisted timing");
        File.Delete(output);
        preview.Close();for(int i=0;i<100 && preview.IsVisible;i++)await Task.Delay(50);
        await CheckBatchCut(window,source,incomplete,reportDirectory);
        await CheckDelete(window,source);
        await CheckLargeLibrary(window,source,note);
        Find<TextBox>(window,"Search").Text="does-not-exist";await Layout(window);Require(Cards(window).Count()==0,"empty search");
        window.Width=1090;window.Height=750;Click(window,"SettingsNav");await Layout(window);
        var options=Find<WrapPanel>(window,"LolEventOptions").Children.OfType<CheckBox>().ToArray();
        Require(options.Length==13,"missing LoL event choices");
        var death=options.Single(b=>(LolEventKind)b.Tag==LolEventKind.Death);death.IsChecked=true;death.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        Require((Settings.Load().LolAutoSave.Events&LolEventKind.Death)!=0,"event choice not persisted");
        var enabled=Find<CheckBox>(window,"LolAutoSaveBox");enabled.IsChecked=false;enabled.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));await Layout(window);
        Require(!Settings.Load().LolAutoSave.Enabled && !Find<WrapPanel>(window,"LolEventOptions").IsEnabled,"auto-save disable/state binding");
        enabled.IsChecked=true;enabled.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));await Layout(window);
        Shot(window,Path.Combine(reportDirectory,"lol-autosave-settings.png"));
        Require(Find<TextBlock>(window,"InstalledVersion").Text.Contains(UpdateService.Current.ToString()),"installed version label");
        Require(!Find<Button>(window,"DownloadUpdateButton").IsEnabled,"download enabled before checking");
        Click(window,"CheckUpdateButton");
        Require(!Find<Button>(window,"CheckUpdateButton").IsEnabled && Find<Button>(window,"CancelUpdateButton").Visibility==Visibility.Visible,"loading/cancel state");
        await Ready(window);Require(Find<Button>(window,"DownloadUpdateButton").IsEnabled,"new update did not enable download");
        using(var reservation=new GateReservation(window)){
            Click(window,"DownloadUpdateButton");Require(installer.Prepared==0,"update ignored busy capture gate");
        }
        var captureField=typeof(MainWindow).GetField("capture",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
        var dummy=new Capture(new Target(0,"test",new System.Drawing.Rectangle(0,0,100,100),false),Profile.All[0],false,false,true,5,"test");
        captureField.SetValue(window,dummy);Click(window,"DownloadUpdateButton");Require(installer.Prepared==0,"update interrupted replay capture");captureField.SetValue(window,null);Home.Clear(dummy.Folder);
        var editor=new Window{Owner=window};editor.Show();Click(window,"DownloadUpdateButton");Require(installer.Prepared==0,"update closed an open editor");editor.Close();
        Click(window,"DownloadUpdateButton");await Ready(window);
        Require(Find<Button>(window,"OpenUpdateButton").Visibility==Visibility.Visible && File.ReadAllBytes(Path.Combine(Home.Root,"Updates",releases.Name)).SequenceEqual(releases.Bytes),"verified ZIP/open folder state");
        Require(installer.Prepared==1 && !restart && Find<TextBlock>(window,"UpdateStatus").Text.Contains("installer test failure"),"installer failure closed Moments or hid error");
        Click(window,"CheckUpdateButton");await Ready(window);
        window.Width=850;window.Height=590;Find<Border>(window,"UpdatesCard").BringIntoView();await Layout(window);
        Shot(window,Path.Combine(reportDirectory,"updates-settings.png"));
        releases.Tag="v"+UpdateService.Current;Click(window,"CheckUpdateButton");await Ready(window);
        Require(!Find<Button>(window,"DownloadUpdateButton").IsEnabled && Find<TextBlock>(window,"UpdateStatus").Text.Contains("latest version"),"up-to-date state");
        releases.Status=HttpStatusCode.Forbidden;Click(window,"CheckUpdateButton");await Ready(window);
        Require(!Find<Button>(window,"DownloadUpdateButton").IsEnabled && Find<TextBlock>(window,"UpdateStatus").Text.Contains("limiting"),"network failure state");
        releases.Status=HttpStatusCode.OK;releases.Delay=5000;Click(window,"CheckUpdateButton");Click(window,"CancelUpdateButton");await Ready(window);
        Require(Find<TextBlock>(window,"UpdateStatus").Text.Contains("canceled"),"update cancellation state");
        releases.Delay=10;releases.Tag="v9.0.0";Click(window,"CheckUpdateButton");await Ready(window);
        installer.Fail=false;Click(window,"DownloadUpdateButton");
        for(int i=0;i<100 && !restart;i++)await Task.Delay(50);
        Require(restart && installer.Prepared==2 && installer.Launched==2,"one-click update did not prepare, hand off and request restart");
        Require(!Find<Button>(window,"DownloadUpdateButton").IsEnabled,"double install allowed after handoff");
        note("Updates UI: one-click download/prepare/restart, recording/replay/busy/editor guards, installation failure/retry, progress/cancel, current-version and network errors passed.");
        note("List/tiles: event type badges/counts, identical recordings, date groups, filter, empty state, minimum window size and persisted view. All 13 event settings, persistence and enable/disable binding passed.");
        // The surrounding test Application shuts down all windows after PASS.
    }
    static IEnumerable<Button> DescendantButtons(DependencyObject root){
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
            var child=VisualTreeHelper.GetChild(root,i);
            if(child is Button button)yield return button;
            foreach(var nested in DescendantButtons(child))yield return nested;
        }
    }
    static string Text(DependencyObject root){
        string result=root is TextBlock text?text.Text:"";
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)result+=" "+Text(VisualTreeHelper.GetChild(root,i));return result;
    }
    sealed class FakeInstaller:IUpdateInstaller{
        public int Prepared,Launched;public bool Fail=true;
        public Task<string> Prepare(string archive,Version version,System.Threading.CancellationToken token){Require(File.Exists(archive),"installer received missing ZIP");Prepared++;return Task.FromResult("test-plan");}
        public Task Launch(string plan,System.Threading.CancellationToken token){Launched++;return Fail?Task.FromException(new IOException("installer test failure")):Task.CompletedTask;}
    }
    sealed class GateReservation:IDisposable{
        readonly System.Threading.SemaphoreSlim gate;
        public GateReservation(MainWindow window){gate=(System.Threading.SemaphoreSlim)typeof(MainWindow).GetField("gate",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(window)!;Require(gate.Wait(0),"capture gate already busy");}
        public void Dispose()=>gate.Release();
    }
}
