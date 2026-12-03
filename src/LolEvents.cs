using System.Text.Json;
using System.Text.Json.Serialization;
namespace Moments;

[Flags]
[JsonConverter(typeof(JsonStringEnumConverter<LolEventKind>))]
internal enum LolEventKind
{
    None=0,Kill=1,Death=2,Assist=4,DoubleKill=8,TripleKill=16,QuadraKill=32,Pentakill=64,
    Dragon=128,Baron=256,Herald=512,DragonSteal=1024,BaronSteal=2048,HeraldSteal=4096
}
internal sealed class LolAutoSaveOptions
{
    public bool Enabled {get;set;}=true;
    public bool KeepAutoCutFootage {get;set;}=true;
    public double CutBefore {get;set;}=.5;
    public double CutAfter {get;set;}=.5;
    public LolEventKind Events {get;set;}=LolEventKind.Kill|LolEventKind.DoubleKill|LolEventKind.TripleKill|LolEventKind.QuadraKill|LolEventKind.Pentakill|LolEventKind.DragonSteal|LolEventKind.BaronSteal|LolEventKind.HeraldSteal;
    public static readonly (LolEventKind Kind,string Label)[] Choices=[
        (LolEventKind.Kill,"My kills"),(LolEventKind.Death,"My deaths"),(LolEventKind.Assist,"My assists"),
        (LolEventKind.DoubleKill,"Double kill"),(LolEventKind.TripleKill,"Triple kill"),(LolEventKind.QuadraKill,"Quadra kill"),(LolEventKind.Pentakill,"Pentakill"),
        (LolEventKind.Dragon,"Dragon takedown"),(LolEventKind.Baron,"Baron takedown"),(LolEventKind.Herald,"Herald takedown"),
        (LolEventKind.DragonSteal,"My dragon steals"),(LolEventKind.BaronSteal,"My Baron steals"),(LolEventKind.HeraldSteal,"My Herald steals")];
    public static string Label(LolEventKind kind)=>Choices.FirstOrDefault(c=>c.Kind==kind).Label??"LoL event";
}
internal sealed record LolEvent(string Id,double GameTime,LolEventKind Kind,string Label,string? VictimChampion=null);
internal sealed record LolScore(int Kills,int Deaths,int Assists);
internal sealed record LolMatchInfo(string? Champion=null,string? ChampionId=null,LolScore? Score=null,double? DurationSeconds=null,bool? Won=null)
{
    public LolMatchInfo WithLatest(LolMatchInfo update)=>new(update.Champion??Champion,update.ChampionId??ChampionId,
        update.Score??Score,update.DurationSeconds??DurationSeconds,update.Won??Won);
}
internal sealed record LolSnapshot(double GameTime,string Player,LolEvent[] Events,bool GameOver=false,LolMatchInfo? Match=null);
internal static class LolEvents
{
    static string Text(JsonElement e,string key)=>e.ValueKind==JsonValueKind.Object && e.TryGetProperty(key,out var v) && v.ValueKind==JsonValueKind.String ? v.GetString()??"" : "";
    static IEnumerable<string> Names(JsonElement e)=>new[]{Text(e,"riotId"),Text(e,"summonerName"),Text(e,"riotIdGameName")}.Where(s=>s.Length>0);
    static bool Number(JsonElement e,string key,out double value){value=0;return e.ValueKind==JsonValueKind.Object && e.TryGetProperty(key,out var v) && v.ValueKind==JsonValueKind.Number && v.TryGetDouble(out value) && double.IsFinite(value);}
    static int? Count(JsonElement scores,string key)=>
        scores.ValueKind==JsonValueKind.Object && scores.TryGetProperty(key,out var value) && value.ValueKind==JsonValueKind.Number &&
        value.TryGetInt32(out int count) && count>=0 ? count : null;

    static LolMatchInfo? MatchInfo(JsonElement player,double? duration,bool? won){
        string champion=Text(player,"championName").Trim();
        const string prefix="game_character_displayname_";
        string raw=Text(player,"rawChampionName");
        string? id=raw.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) && raw.Length>prefix.Length ? raw[prefix.Length..] : null;
        player.TryGetProperty("scores",out var scores);
        LolScore? score=Count(scores,"kills") is int k && Count(scores,"deaths") is int d && Count(scores,"assists") is int a ? new(k,d,a) : null;
        return champion.Length==0 && id==null && score==null && duration==null ? null : new(champion.Length>0?champion:null,id,score,duration,won);
    }

    public static LolSnapshot Parse(string json)
    {
        using var doc=JsonDocument.Parse(json);var root=doc.RootElement;
        if(root.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("Invalid LoL response.");
        if(!root.TryGetProperty("gameData",out var game) || !Number(game,"gameTime",out double time) || time<0 ||
            !root.TryGetProperty("activePlayer",out var active) || !root.TryGetProperty("allPlayers",out var players) || players.ValueKind!=JsonValueKind.Array)
            throw new InvalidDataException("Waiting for an active LoL player.");
        var aliases=Names(active).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string player=Text(active,"riotId");if(player.Length==0)player=Text(active,"summonerName");
        if(player.Length==0)throw new InvalidDataException("LoL did not identify the active player.");
        var list=players.EnumerateArray().ToArray();
        // Prefer a full Riot ID; legacy name matching is accepted only when unique.
        var own=list.Where(p=>Names(p).Contains(player,StringComparer.OrdinalIgnoreCase)).ToArray();
        if(own.Length!=1)throw new InvalidDataException("Waiting for an unambiguous LoL player identity.");
        aliases.UnionWith(Names(own[0]));
        aliases.RemoveWhere(name=>list.Count(p=>Names(p).Contains(name,StringComparer.OrdinalIgnoreCase))>1);
        bool IsMe(string name)=>name.Length>0 && aliases.Contains(name);
        // Short names can collide across Riot tags. Only resolve a unique scoreboard row.
        var roster=list.SelectMany(p=>Names(p).Distinct(StringComparer.OrdinalIgnoreCase).Select(alias=>(alias,p)))
            .ToLookup(pair=>pair.alias,pair=>pair.p,StringComparer.OrdinalIgnoreCase);
        string? KilledChampion(string victim){
            var candidates=roster[victim].Take(2).ToArray();
            if(candidates.Length!=1 || IsMe(victim))return null;
            var target=candidates[0];
            string side=Text(own[0],"team");
            if(side.Length>0 && side.Equals(Text(target,"team"),StringComparison.OrdinalIgnoreCase))return null;
            string name=Text(target,"championName").Trim();
            return name.Length>0?name:null;
        }
        List<LolEvent> result=[];double? duration=null;bool? won=null;
        if(root.TryGetProperty("events",out var events) && events.ValueKind==JsonValueKind.Object && events.TryGetProperty("Events",out var array) && array.ValueKind==JsonValueKind.Array)
        foreach(var e in array.EnumerateArray()){
            if(!Number(e,"EventTime",out double at) || at<0 || at>time+2 || !e.TryGetProperty("EventID",out var id))continue;
            var name=Text(e,"EventName");
            if(name=="GameEnd"){
                duration=at;
                won=Text(e,"Result").ToLowerInvariant() switch{"win"=>true,"lose"=>false,_=>null};
            }
            bool killer=IsMe(Text(e,"KillerName"));
            string victim=Text(e,"VictimName");
            bool assist=e.TryGetProperty("Assisters",out var helpers) && helpers.ValueKind==JsonValueKind.Array && helpers.EnumerateArray().Any(p=>p.ValueKind==JsonValueKind.String && IsMe(p.GetString()??""));
            bool stolen=e.TryGetProperty("Stolen",out var theft) && (theft.ValueKind==JsonValueKind.True || theft.ValueKind==JsonValueKind.String && bool.TryParse(theft.GetString(),out bool yes) && yes);
            LolEventKind kind=name switch{
                "ChampionKill" when killer=>LolEventKind.Kill,
                "ChampionKill" when IsMe(victim)=>LolEventKind.Death,
                "ChampionKill" when assist=>LolEventKind.Assist,
                "Multikill" when killer && Number(e,"KillStreak",out double streak)=>streak switch{2=>LolEventKind.DoubleKill,3=>LolEventKind.TripleKill,4=>LolEventKind.QuadraKill,5=>LolEventKind.Pentakill,_=>LolEventKind.None},
                "DragonKill" when killer||assist=>stolen && killer?LolEventKind.DragonSteal:LolEventKind.Dragon,
                "BaronKill" when killer||assist=>stolen && killer?LolEventKind.BaronSteal:LolEventKind.Baron,
                "HeraldKill" when killer||assist=>stolen && killer?LolEventKind.HeraldSteal:LolEventKind.Herald,
                _=>LolEventKind.None};
            // Keep unselected/enemy events in the stream so changing filters cannot replay history.
            result.Add(new(id.GetRawText()+":"+name+":"+at.ToString("R",System.Globalization.CultureInfo.InvariantCulture),at,kind,LolAutoSaveOptions.Label(kind),
                kind==LolEventKind.Kill?KilledChampion(victim):null));
        }
        return new(time,player,result.ToArray(),duration.HasValue,MatchInfo(own[0],duration,won));
    }
}
internal sealed class LolEventTracker
{
    readonly HashSet<string> seen=[];
    string? player;double lastTime;int generation;
    public bool NewMatch {get;private set;}
    public void Reset(){seen.Clear();player=null;lastTime=0;}
    static bool Selected(LolEventKind kind,LolEventKind selected)=>
        (selected&kind)!=0 || (kind switch{
            LolEventKind.DragonSteal=>(selected&LolEventKind.Dragon)!=0,
            LolEventKind.BaronSteal=>(selected&LolEventKind.Baron)!=0,
            LolEventKind.HeraldSteal=>(selected&LolEventKind.Herald)!=0,_=>false});
    public LolEvent[] Update(LolSnapshot snapshot,LolEventKind selected)
    {
        NewMatch=player!=null && (snapshot.GameTime<lastTime-2 || !string.Equals(player,snapshot.Player,StringComparison.OrdinalIgnoreCase));
        bool baseline=player==null || NewMatch;
        if(baseline){seen.Clear();generation++;}
        player=snapshot.Player;lastTime=snapshot.GameTime;
        var added=snapshot.Events.Where(e=>seen.Add(e.Id)).ToArray();
        return baseline?[]:added.Where(e=>Selected(e.Kind,selected)).OrderBy(e=>e.GameTime).Select(e=>e with{Id=generation+":"+e.Id}).ToArray();
    }
}
