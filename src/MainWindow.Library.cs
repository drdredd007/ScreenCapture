using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
namespace Moments;
public partial class MainWindow
{
    sealed record ChampionChoice(string Key,string Name){
        public override string ToString()=>Name;
    }
    sealed record LibraryEntry(FileInfo File,ClipEvents? Markers,ChampionPortraits.Entry? Portrait){
        public double[] KillTimes {get;}=DeathMontage.EventTimes(Markers,"Kill");
        public double[] DeathTimes {get;}=DeathMontage.EventTimes(Markers,"Death");
        public string? ChampionName=>Markers?.Match?.Champion??Portrait?.Name??Markers?.Match?.ChampionId;
        public string? ChampionKey=>Portrait?.Id??Markers?.Match?.ChampionId??ChampionName;
        public bool Contains(string query)=>File.Name.Contains(query,StringComparison.OrdinalIgnoreCase) ||
            ChampionName?.Contains(query,StringComparison.OrdinalIgnoreCase)==true || Portrait?.Name.Contains(query,StringComparison.OrdinalIgnoreCase)==true;
    }
    LibraryEntry[] libraryEntries=[];
    sealed class CardBlock(Panel panel,LibraryEntry[] entries){
        public Panel Panel {get;}=panel;
        public LibraryEntry[] Entries {get;}=entries;
        public CancellationTokenSource? Thumbnails;
    }
    readonly List<CardBlock> cardBlocks=[];
    readonly SemaphoreSlim thumbnailSlots=new(2);
    CancellationTokenSource? catalogScan;
    bool refreshingChampions,viewportQueued;
    int libraryColumns;
    int TileColumns()=>Math.Max(1,(int)(ClipList.ActualWidth/270));
    void RefreshLibraryViewButtons(){
        ListViewButton.Background=(Brush)FindResource(cfg.LibraryTiles?"Panel":"SelectedSurface");
        TilesViewButton.Background=(Brush)FindResource(cfg.LibraryTiles?"SelectedSurface":"Panel");
        ListViewButton.Foreground=(Brush)FindResource(cfg.LibraryTiles?"Dim":"Mint");
        TilesViewButton.Foreground=(Brush)FindResource(cfg.LibraryTiles?"Mint":"Dim");
    }
    void LibraryViewClick(object sender,RoutedEventArgs e){
        bool tiles=((Button)sender).Tag as string=="tiles";if(tiles==cfg.LibraryTiles)return;
        cfg.LibraryTiles=tiles;cfg.Save();RefreshLibraryViewButtons();RenderLibrary();
    }
    void LibraryResized(object sender,SizeChangedEventArgs e){
        if(!initialized || page!=1 || !cfg.LibraryTiles || !e.WidthChanged)return;
        if(libraryColumns!=TileColumns()){RenderLibrary();return;}
        double width=LibraryLayout.TileWidth(ClipList.ActualWidth);
        foreach(var block in cardBlocks.Where(b=>b.Panel.Children.Count==0))
            block.Panel.Height=BlockHeight(block.Entries.Length);
        foreach(var wrap in ClipList.Children.OfType<WrapPanel>())foreach(var button in wrap.Children.OfType<Button>()){
            button.Width=width;button.Height=double.NaN;button.MinHeight=(width-18)*9/16+108;
            if(button.Content is StackPanel stack && stack.Children[0] is Border preview)preview.Height=(width-18)*9/16;
        }
    }
    FrameworkElement MatchHeading(LibraryEntry entry){
        var info=entry.Markers!.Match!;
        var header=new DockPanel{LastChildFill=true};
        if(entry.Portrait is { } champion){
            var portrait=new Image{Source=ChampionPortraits.Portrait(champion),Tag="ChampionPortrait",Width=42,Height=42,
                VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,0,9,0)};
            DockPanel.SetDock(portrait,Dock.Left);header.Children.Add(portrait);
        }
        var details=new StackPanel();
        var title=new WrapPanel();
        title.Children.Add(new TextBlock{Text=entry.ChampionName??Home.ClipTitle(entry.File.Name),FontWeight=FontWeights.SemiBold,FontSize=17});
        if(info.Won is bool won){
            var label=new TextBlock{Text=won?"Victory":"Defeat",Foreground=won?(Brush)FindResource("Mint"):BrushOf("#F2A9A7"),
                FontWeight=FontWeights.SemiBold,FontSize=11};
            title.Children.Add(new Border{Background=(Brush)FindResource("Back"),CornerRadius=new CornerRadius(4),Padding=new Thickness(6,2,6,2),
                Margin=new Thickness(8,0,0,0),VerticalAlignment=VerticalAlignment.Center,Child=label});
        }
        details.Children.Add(title);
        var stats=new List<string>();
        if(info.Score is { } score)stats.Add($"{score.Kills} / {score.Deaths} / {score.Assists} KDA"+(info.DurationSeconds==null?" (last seen)":""));
        if(info.DurationSeconds is double seconds && seconds>=0 && seconds<=TimeSpan.FromDays(1).TotalSeconds)
            stats.Add(Home.Time(seconds)+" match");
        if(stats.Count>0)details.Children.Add(new TextBlock{Text=string.Join("   ·   ",stats),Style=(Style)FindResource("Sub")});
        header.Children.Add(details);return header;
    }
    Button LibraryCard(LibraryEntry entry,bool tiles,List<(Image,FileInfo)> thumbnails){
        var file=entry.File;
        var markers=entry.Markers;
        double width=LibraryLayout.TileWidth(ClipList.ActualWidth);
        var button=new Button{Background=(Brush)FindResource("Panel"),BorderBrush=(Brush)FindResource("Line"),HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Top,
            Margin=tiles?new Thickness(0,0,10,10):new Thickness(0,0,0,6),Padding=new Thickness(8),ToolTip=file.Name};
        var image=new Image{Tag="ClipThumbnail",Stretch=Stretch.Uniform};
        var preview=new Border{Background=BrushOf("#0C1116"),Child=image,CornerRadius=new CornerRadius(3),ClipToBounds=true};
        thumbnails.Add((image,file));
        var words=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        if(markers?.Match!=null)words.Children.Add(MatchHeading(entry));
        else words.Children.Add(new TextBlock{Text=Home.ClipTitle(file.Name),TextTrimming=TextTrimming.CharacterEllipsis,FontWeight=FontWeights.SemiBold,FontSize=15,
            TextWrapping=tiles?TextWrapping.Wrap:TextWrapping.NoWrap,MaxHeight=tiles?42:24});
        words.Children.Add(new TextBlock{Text=$"{file.CreationTime:HH:mm}   ·   {file.Extension[1..].ToUpperInvariant()}   ·   {file.Length/1048576d:0.#} MB",Style=(Style)FindResource("Sub"),FontSize=12});
        var tags=LibraryLayout.EventTags(markers);
        if(tags.Length>0){
            var badges=new WrapPanel{Tag="EventTags",Margin=new Thickness(0,5,0,0),ToolTip=markers!.Game+" · saved events"};
            foreach(var tag in tags){
                var moments=markers.Events.Where(e=>e!=null && !string.IsNullOrWhiteSpace(e.Label) &&
                    double.IsFinite(e.Seconds) && e.Seconds>=0 && LibraryLayout.EventLabel(e.Label).Equals(tag.Label,StringComparison.OrdinalIgnoreCase))
                    .OrderBy(e=>e.Seconds).ToArray();
                badges.Children.Add(EventButton(file.FullName,tag,moments));
            }
            if(markers.Events.Any(DeathMontage.IsDeath)){
                var cut=new Button{Content="Auto-cut",Padding=new Thickness(7,3,7,3),Margin=new Thickness(0,3,5,2),
                    FontSize=11,ToolTip="Make a montage of one enemy champion or your own deaths"};
                cut.Click+=(_,e)=>{e.Handled=true;OpenLibraryClip(file.FullName,autoCut:true);};
                badges.Children.Add(cut);
            }
            words.Children.Add(badges);
        }
        if(tiles){
            button.Width=width;button.MinHeight=(width-18)*9/16+108;preview.Height=(width-18)*9/16;
            var stack=new StackPanel();stack.Children.Add(preview);words.Margin=new Thickness(2,9,2,3);stack.Children.Add(words);
            button.Content=stack;
        }else{
            var grid=new Grid();grid.ColumnDefinitions.Add(new(){Width=new GridLength(105)});grid.ColumnDefinitions.Add(new());grid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            preview.Width=96;preview.Height=54;preview.HorizontalAlignment=HorizontalAlignment.Left;grid.Children.Add(preview);
            Grid.SetColumn(words,1);grid.Children.Add(words);
            var edit=new Button{Content="Edit  ›",Padding=new Thickness(6,3,6,3),Margin=new Thickness(6,0,0,0),VerticalAlignment=VerticalAlignment.Center};
            edit.Click+=(_,e)=>{e.Handled=true;OpenLibraryClip(file.FullName);};
            Grid.SetColumn(edit,2);grid.Children.Add(edit);button.Content=grid;
        }
        BindLibraryCard(entry,button);
        return button;
    }
    void OpenLibraryClip(string file,double? start=null,bool autoCut=false){
        if(quitting || installingUpdate || updateHandedOff)return;
        try{var editor=Editing.OpenClip(file,start);if(autoCut)editor.ShowAutoCut();}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){Message("Could not open recording. "+ex.Message);LoadLibrary();}
    }
    Button EventButton(string file,LibraryLayout.EventTag tag,ClipEvent[] moments){
        string tone=tag.Label switch{
            "Pentakill" or "Quadra kill" or "Triple kill"=>"MajorEvent",
            "Double kill" or "Dragon steal" or "Baron steal"=>"SpecialEvent",
            _=>"Mint"
        };
        var ink=(Brush)FindResource(tone);
        var caption=new StackPanel{Orientation=Orientation.Horizontal};
        caption.Children.Add(new TextBlock{Text=tag.Label+(moments.Length>1?$" ×{moments.Length}":""),Foreground=ink,FontWeight=FontWeights.SemiBold});
        caption.Children.Add(new TextBlock{Text=moments.Length==1?Home.Time(moments[0].Seconds):"▾",Margin=new Thickness(7,0,0,0),Foreground=(Brush)FindResource("Dim")});
        var jump=new Button{Content=caption,Background=(Brush)FindResource("Back"),BorderBrush=(Brush)FindResource("Line"),FontSize=11,
            Margin=new Thickness(0,3,5,2),Padding=new Thickness(7,3,7,3),ToolTip=moments.Length==1?"Open at this moment":"Choose a moment"};
        System.Windows.Automation.AutomationProperties.SetName(jump,tag.Label+" · "+(moments.Length==1?Home.Time(moments[0].Seconds):moments.Length+" events"));
        jump.Click+=(_,e)=>{
            e.Handled=true;
            if(moments.Length==1){OpenLibraryClip(file,moments[0].Seconds);return;}
            var menu=new ContextMenu{PlacementTarget=jump,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom,
                Background=(Brush)FindResource("Panel"),BorderBrush=(Brush)FindResource("Line"),Padding=new Thickness(4)};
            foreach(var moment in moments){
                var entry=new MenuItem{Style=(Style)FindResource("ChapterMenuItem"),Header=$"{Home.Time(moment.Seconds)}   {tag.Label}   ·   game {Home.Time(moment.GameTime)}"};
                entry.Click+=(_,_)=>OpenLibraryClip(file,moment.Seconds);menu.Items.Add(entry);
            }
            jump.ContextMenu=menu;menu.IsOpen=true;
        };
        return jump;
    }
    void StopLibraryWork(){
        catalogScan?.Cancel();catalogScan=null;
        foreach(var block in cardBlocks)block.Thumbnails?.Cancel();
        cardBlocks.Clear();visibleCards.Clear();ClipList.Children.Clear();
    }

    void LoadLibrary()=>_=LoadLibraryAsync();
    async Task LoadLibraryAsync(){
        catalogScan?.Cancel();
        using var scan=new CancellationTokenSource();catalogScan=scan;
        if(libraryEntries.Length==0)LibraryCount.Text="Loading recordings…";
        try{
            var entries=await Task.Run(()=>ReadCatalog(scan.Token),scan.Token);
            if(scan.IsCancellationRequested || page!=1 || quitting)return;
            libraryEntries=entries;RefreshCatalog();
        }catch(OperationCanceledException) when(scan.IsCancellationRequested){}
        catch(Exception ex){if(!scan.IsCancellationRequested){LibraryCount.Text="Could not load recordings.";Message(ex.Message);}}
        finally{if(catalogScan==scan)catalogScan=null;}
    }
    static LibraryEntry[] ReadCatalog(CancellationToken token){
        return new DirectoryInfo(Home.Videos).EnumerateFiles("*",SearchOption.AllDirectories)
            .Where(f=>f.Extension.ToLowerInvariant() is ".mp4" or ".mkv" or ".webm")
            .OrderByDescending(f=>f.CreationTimeUtc).Select(file=>{
                token.ThrowIfCancellationRequested();
                var markers=File.Exists(file.FullName+".events.json")?ClipEvents.Read(file.FullName):null;
                return new LibraryEntry(file,markers,ChampionPortraits.Find(markers?.Match));
            }).ToArray();
    }
    void RefreshCatalog(){
        batchSelection.IntersectWith(libraryEntries.Select(e=>e.File.FullName));
        var selected=(ChampionFilter.SelectedItem as ChampionChoice)?.Key;
        var choices=libraryEntries.Where(e=>!string.IsNullOrWhiteSpace(e.ChampionKey)).DistinctBy(e=>e.ChampionKey,StringComparer.OrdinalIgnoreCase)
            .Select(e=>new ChampionChoice(e.ChampionKey!,e.ChampionName!)).OrderBy(c=>c.Name,StringComparer.CurrentCultureIgnoreCase)
            .Prepend(new ChampionChoice("","All champions")).ToArray();
        refreshingChampions=true;
        try{
            ChampionFilter.ItemsSource=choices;
            ChampionFilter.SelectedItem=choices.FirstOrDefault(c=>string.Equals(c.Key,selected,StringComparison.OrdinalIgnoreCase))??choices[0];
        }finally{refreshingChampions=false;}
        RenderLibrary();
    }

    void ChampionChanged(object sender,SelectionChangedEventArgs e){
        if(initialized && page==1 && !refreshingChampions)RenderLibrary();
    }

    void RenderLibrary(){
        foreach(var block in cardBlocks)block.Thumbnails?.Cancel();
        cardBlocks.Clear();
        libraryColumns=TileColumns();
        ClipList.Children.Clear();
        visibleCards.Clear();
        string query=Search.Text.Trim();
        string? champion=(ChampionFilter.SelectedItem as ChampionChoice)?.Key;
        var files=libraryEntries.Where(e=>(string.IsNullOrEmpty(champion) || string.Equals(e.ChampionKey,champion,StringComparison.OrdinalIgnoreCase)) &&
            e.Contains(query)).ToArray();
        visibleLibrary=files;
        LibraryCount.Text=files.Length>0?$"Recordings: {files.Length}   ·   Ctrl / Shift to select":
            libraryEntries.Length==0?"No recordings yet. Your recordings and exports will appear here.":"No matches";
        foreach(var group in files.GroupBy(e=>e.File.CreationTime.Date)){
            ClipList.Children.Add(new TextBlock{Text=group.Key.ToString("MMM d, yyyy",System.Globalization.CultureInfo.GetCultureInfo("en-US")),Style=(Style)FindResource("Kicker"),Margin=new Thickness(0,16,0,7)});
            // Each placeholder occupies its scroll space even before its controls exist.
            int chunk=files.Length<=16?16:cfg.LibraryTiles?libraryColumns:4;
            foreach(var entries in group.Chunk(chunk)){
                Panel panel=cfg.LibraryTiles?new WrapPanel():new StackPanel();
                panel.Height=BlockHeight(entries.Length);
                ClipList.Children.Add(panel);cardBlocks.Add(new(panel,entries));
            }
        }
        UpdateBatchControls();QueueViewport();
    }
    double BlockHeight(int count){
        double tileHeight=(LibraryLayout.TileWidth(ClipList.ActualWidth)-18)*9/16+118;
        return cfg.LibraryTiles?Math.Ceiling((double)count/libraryColumns)*tileHeight:count*82;
    }
    void LibraryScrolled(object sender,ScrollChangedEventArgs e)=>QueueViewport();
    void QueueViewport(){
        if(viewportQueued || page!=1 || quitting)return;
        viewportQueued=true;
        Dispatcher.InvokeAsync(()=>{
            viewportQueued=false;
            if(page!=1 || quitting || LibraryScroll.ViewportHeight<=0)return;
            double height=LibraryScroll.ViewportHeight;
            var blocks=cardBlocks.Select(block=>(block,top:block.Panel.TranslatePoint(new Point(),LibraryScroll).Y)).ToArray();
            foreach(var (block,top) in blocks.OrderBy(item=>Math.Max(0,Math.Max(item.top-height,-item.top-item.block.Panel.ActualHeight)))){
                var panel=block.Panel;
                bool nearby=visibleLibrary.Length<=16 || (top<height*1.5 && top+panel.ActualHeight>=-height*.5);
                if(nearby && panel.Children.Count==0){
                    var thumbnails=new List<(Image,FileInfo)>();
                    panel.Height=double.NaN;
                    foreach(var entry in block.Entries){
                        var card=LibraryCard(entry,cfg.LibraryTiles,thumbnails);
                        panel.Children.Add(card);StyleSelection(entry.File.FullName,card);
                    }
                    _=LoadBlockThumbnails(block,thumbnails);
                }else if(!nearby && panel.Children.Count>0 && !panel.IsKeyboardFocusWithin){
                    block.Thumbnails?.Cancel();panel.Height=panel.ActualHeight;
                    panel.Children.Clear();
                    foreach(var entry in block.Entries)visibleCards.Remove(entry.File.FullName);
                }
            }
        },DispatcherPriority.Loaded);
    }
    async Task LoadBlockThumbnails(CardBlock block,List<(Image Image,FileInfo File)> thumbnails){
        using var cancel=new CancellationTokenSource();block.Thumbnails=cancel;
        try{
            foreach(var (image,file) in thumbnails){
                await thumbnailSlots.WaitAsync(cancel.Token);
                try{
                    var thumb=await Task.Run(()=>Media.Thumbnail(file,cancel.Token),cancel.Token);
                    if(!cancel.IsCancellationRequested)image.Source=thumb;
                }catch(Exception ex) when(ex is not OperationCanceledException){Home.Log("Thumbnail: "+ex.Message);}
                finally{thumbnailSlots.Release();}
            }
        }catch(OperationCanceledException) when(cancel.IsCancellationRequested){}
        finally{if(block.Thumbnails==cancel)block.Thumbnails=null;}
    }
}
