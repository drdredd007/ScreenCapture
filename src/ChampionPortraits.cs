using System.Windows;
using System.Windows.Media.Imaging;

namespace Moments;

internal static class ChampionPortraits
{
    internal sealed record Entry(string Id,string Name,int Index);
    // Data Dragon sprites are 48px squares, stored sixteen across in our offline atlas.
    const int Size=48,Columns=16;
    static readonly Lazy<BitmapSource> atlas=new(LoadAtlas);
    static readonly Dictionary<string,Entry> champions=ReadIndex();
    static readonly Dictionary<int,BitmapSource> portraits=[];

    static Stream Open(string resource)=>typeof(ChampionPortraits).Assembly.GetManifestResourceStream("Moments.Champions."+resource)!;

    static Dictionary<string,Entry> ReadIndex(){
        using var reader=new StreamReader(Open("Index"));
        var result=new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
        int index=0;
        while(reader.ReadLine() is string line){
            var parts=line.Split('|');
            var entry=new Entry(parts[0],parts[1],index++);
            result[entry.Id]=result[entry.Name]=entry;
        }
        return result;
    }

    static BitmapSource LoadAtlas(){
        using var stream=Open("Atlas");
        var source=BitmapDecoder.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames[0];
        source.Freeze();return source;
    }

    public static Entry? Find(LolMatchInfo? info){
        if(info?.ChampionId is string id && champions.TryGetValue(id,out var byId))return byId;
        return info?.Champion is string name && champions.TryGetValue(name,out var byName)?byName:null;
    }

    public static BitmapSource Portrait(Entry entry){
        if(portraits.TryGetValue(entry.Index,out var existing))return existing;
        var image=new CroppedBitmap(atlas.Value,new Int32Rect(entry.Index%Columns*Size,entry.Index/Columns*Size,Size,Size));
        image.Freeze();portraits[entry.Index]=image;return image;
    }
}
