using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
namespace Moments;
public partial class AssemblyWindow
{
    readonly record struct StemKey(int Stream,int Start,int Frames,int Fps);
    sealed class Prepared(ClipInfo info){
        public ClipInfo Info {get;}=info;
        public Dictionary<StemKey,(string File,double[] Peaks)> Audio {get;}=[];
        public Dictionary<StemKey,Task> Jobs {get;}=[];
    }
    // Long clips share one stem, short montage cuts decode just their source interval.
    StemKey Stem(TimelineClip clip)=>clip.Length<=12*edit.Fps && clip.Length<clip.SourceLength
        ?new(clip.Stream,clip.In,clip.Length,edit.Fps):new(clip.Stream,0,clip.SourceLength,edit.Fps);
    sealed class Channel
    {
        public readonly MediaPlayer Player=new(){ScrubbingEnabled=true};
        public required string Uri;
        public int Offset;
        public TimeSpan Desired;
        public bool Open,Playing;
    }
    readonly Dictionary<string,Prepared> prepared=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,Task> warmJobs=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,string> failed=new(StringComparer.OrdinalIgnoreCase);
    readonly SemaphoreSlim warmSlots=new(2);
    readonly Dictionary<int,Channel> channels=[];
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(16)};
    readonly Stopwatch clock=new();
    bool playing,waitingForPicture,waveformsDirty,redrawQueued;
    int firstFrame,nextWarmFrame,lastVideoOffset;

    void WarmNearby(int at){
        int through=at+edit.Fps*4;
        nextWarmFrame=at+Math.Max(1,edit.Fps/2);
        foreach(var clip in edit.Clips.Where(c=>c.End>at && c.Start<=through && !edit.Muted.Contains(c.Lane)).OrderBy(c=>c.Start)){
            if(!warmJobs.ContainsKey(clip.File))warmJobs[clip.File]=PrepareFile(clip.File);
            if(clip.Lane>0 || !prepared.TryGetValue(clip.File,out var source))continue;
            var key=Stem(clip);
            if(!source.Jobs.ContainsKey(key))source.Jobs[key]=PrepareStem(clip.File,source,key);
        }
    }

    async Task PrepareFile(string path){
        // Publish the job before a cached probe can complete synchronously.
        await Task.Yield();
        try{prepared[path]=new(await Probe(path));}
        catch(OperationCanceledException){return;}
        catch(Exception ex){failed[path]=ex.Message;}
        if(!closing){nextWarmFrame=0;UpdatePreview(false);}
    }

    async Task PrepareStem(string path,Prepared source,StemKey key){
        await Task.Yield();
        try{
            await warmSlots.WaitAsync(life.Token);
            try{
                var track=source.Info.Tracks.First(t=>t.Index==key.Stream);
                string dir=Directory.CreateDirectory(Path.Combine(folder,Guid.NewGuid().ToString("N"))).FullName;
                double duration=(double)key.Frames/key.Fps;
                bool whole=key.Start==0 && Math.Abs(duration-source.Info.Duration)<=.5/key.Fps;
                source.Audio[key]=await Media.PreviewAudio(path,track,dir,whole?source.Info.Duration:duration,life.Token,whole?null:(double)key.Start/key.Fps);
            }finally{warmSlots.Release();}
            if(!closing){waveformsDirty=true;QueueWaveforms();UpdatePreview(false);}
        }catch(OperationCanceledException){}catch(Exception ex){Home.Log("Montage audio preview: "+ex.Message);}
    }
    void QueueWaveforms(){
        if(!waveformsDirty || playing || redrawQueued || closing)return;
        redrawQueued=true;
        Dispatcher.InvokeAsync(()=>{
            redrawQueued=false;
            if(playing || closing || !waveformsDirty)return;
            waveformsDirty=false;DrawTimeline();
        },DispatcherPriority.Background);
    }
    void ResumeClock(){
        if(!playing || clock.IsRunning)return;
        waitingForPicture=false;firstFrame=frame;clock.Restart();
    }
    void Pause(){
        playing=false;waitingForPicture=false;clock.Reset();timer.Stop();Monitor.PauseFrames();
        if(Play!=null)Play.Content="▶";foreach(var ch in channels.Values){ch.Playing=false;ch.Player.Pause();}
        QueueWaveforms();
    }
    void PlayClick(object s,RoutedEventArgs e){
        if(playing){Pause();UpdatePreview(true);return;}if(edit.End==0)return;
        if(frame>=edit.End)frame=0;
        playing=true;Play.Content="Ⅱ";UpdatePreview(true);timer.Start();
    }
    void PlaybackTick(object? s,EventArgs e){
        if(!playing || !clock.IsRunning)return;frame=Math.Min(edit.End,firstFrame+(int)(clock.Elapsed.TotalSeconds*edit.Fps));
        if(frame>=edit.End)Pause();UpdatePreview(false);
        double x=frame*pixelsPerFrame;
        if(playing && (x>TrackScroll.HorizontalOffset+TrackScroll.ViewportWidth || x<TrackScroll.HorizontalOffset))TrackScroll.ScrollToHorizontalOffset(x);
    }
    void SetFrame(int value){
        Pause();frame=Math.Clamp(value,0,edit.End);UpdatePreview(true);
    }
    void BackFrame(object s,RoutedEventArgs e)=>SetFrame(frame-1);
    void ForwardFrame(object s,RoutedEventArgs e)=>SetFrame(frame+1);
    void UpdatePreview(bool force){
        if(!loaded||closing)return;
        FrameReadout.Text=edit.Timecode(frame)+"   /   "+edit.Timecode(edit.End);MovePlayhead();
        int at=Math.Min(frame,Math.Max(0,edit.End-1));
        if(force || at>=nextWarmFrame)WarmNearby(at);
        var active=edit.Clips.Where(c=>c.Start<=at&&c.End>at).ToArray();
        var video=active.Where(c=>c.Lane>0).MaxBy(c=>c.Lane);
        var used=new HashSet<int>();
        bool haveVideo=false;
        if(video!=null && prepared.TryGetValue(video.File,out var source)){
            haveVideo=true;int offset=video.In-video.Start;
            bool restarted=Monitor.Display(video.File,source.Info,(double)(at+offset)/edit.Fps,playing,force || offset!=lastVideoOffset);
            if(restarted && playing){clock.Reset();waitingForPicture=true;}
            lastVideoOffset=offset;
        }else{
            _=Monitor.ClearVideo();
            waitingForPicture=playing && video!=null && !failed.ContainsKey(video.File);
            if(waitingForPicture)clock.Reset();
        }
        if(playing && !waitingForPicture)ResumeClock();
        foreach(var clip in active.Where(c=>c.Lane<0 && !edit.Muted.Contains(c.Lane))){
            if(prepared.TryGetValue(clip.File,out var cache) && cache.Audio.TryGetValue(Stem(clip),out var stem)){
                used.Add(clip.Lane);Sync(clip.Lane,clip,stem.File,at,force);
            }
        }
        foreach(var key in channels.Keys.Where(k=>!used.Contains(k)).ToArray())CloseChannel(key);
        MonitorHint.Text=edit.End==0?"Add your first clip to the timeline":
            video!=null && !haveVideo?failed.GetValueOrDefault(video.File,"Preparing preview…"):waitingForPicture?"Preparing preview…":"";
    }
    void Sync(int key,TimelineClip clip,string file,int at,bool force)
    {
        bool playAudio=playing && !waitingForPicture;
        int offset=clip.In-clip.Start-Stem(clip).Start;
        var desired=TimeSpan.FromSeconds((double)(offset+at)/edit.Fps);
        if(!channels.TryGetValue(key,out var channel) || !string.Equals(channel.Uri,file,StringComparison.OrdinalIgnoreCase)){
            CloseChannel(key);channel=new Channel{Uri=file,Desired=desired,Offset=offset,Playing=playAudio};
            channels[key]=channel;
            channel.Player.MediaOpened+=(_,_)=>{
                if(!channels.TryGetValue(key,out var current)||current!=channel)return;
                channel.Open=true;channel.Player.Position=channel.Desired;
                if(channel.Playing)channel.Player.Play();else channel.Player.Pause();
            };
            channel.Player.MediaFailed+=(_,e)=>{Home.Log("Montage audio preview: "+e.ErrorException);if(!closing && channels.GetValueOrDefault(key)==channel){Pause();Say("Windows preview: "+e.ErrorException.Message);}};
            channel.Player.Open(new Uri(file));return;
        }
        bool transportChanged=playAudio!=channel.Playing;
        channel.Desired=desired;channel.Playing=playAudio;
        if(channel.Open && (force || channel.Offset!=offset || (playAudio && Math.Abs((channel.Player.Position-desired).TotalSeconds)>.2)))
            channel.Player.Position=desired;
        if(channel.Open && transportChanged){if(playAudio)channel.Player.Play();else channel.Player.Pause();}
        channel.Offset=offset;
    }
    void CloseChannel(int key){if(channels.Remove(key,out var c))c.Player.Close();}
    void ClosePlayers(){foreach(int key in channels.Keys.ToArray())CloseChannel(key);}
}

