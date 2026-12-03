using System.Globalization;
namespace Moments;

internal sealed record DeathMontage(string? Victim,double[] Times)
{
    public string Name=>Victim==null?"My deaths":"Kills · "+Victim;
    public override string ToString()=>Name+" ("+Times.Length+")";

    public static bool IsDeath(ClipEvent? marker){
        if(marker==null || !double.IsFinite(marker.Seconds) || marker.Seconds<0 || string.IsNullOrWhiteSpace(marker.Label))return false;
        return LibraryLayout.EventLabel(marker.Label) switch{
            "Death"=>true,"Kill"=>!string.IsNullOrWhiteSpace(marker.VictimChampion),_=>false};
    }

    public static DeathMontage[] Targets(IEnumerable<ClipEvent> markers,double duration){
        return markers.Where(m=>IsDeath(m) && m.Seconds<duration)
            .GroupBy(m=>LibraryLayout.EventLabel(m.Label)=="Death"?null:m.VictimChampion!.Trim(),StringComparer.OrdinalIgnoreCase)
            .Select(g=>new DeathMontage(g.Key,g.Select(item=>item.Seconds).Distinct().Order().ToArray()))
            .OrderBy(t=>t.Victim==null).ThenBy(t=>t.Victim,StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public static bool TrySeconds(string input,out double seconds)=>
        double.TryParse(input.Trim().Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out seconds) &&
        double.IsFinite(seconds) && seconds>=0 && seconds<=MatchHighlights.AutoCutMargin;

    public Interval[] Ranges(double before,double after,int limit,ClipInfo source){
        // Align both edges to source frames. Keep one interval per death, even for overlapping windows.
        if(!double.IsFinite(before) || !double.IsFinite(after) || before<0 || after<0 ||
            before>MatchHighlights.AutoCutMargin || after>MatchHighlights.AutoCutMargin || before+after<=0 || limit<=0)return [];
        double fps=double.IsFinite(source.Fps) && source.Fps>0?source.Fps:30;
        double Edge(double seconds)=>Math.Clamp(Math.Round(seconds*fps,MidpointRounding.AwayFromZero)/fps,0,source.Duration);
        return Times.Select(time=>new Interval(Edge(time-before),Edge(time+after)))
            .Where(range=>range.End>range.Start).Take(limit).ToArray();
    }
}
