using System.Text.Json;

namespace HaxInventory.Core;

public static class NetworkProfile
{
    const string Marker="|HaxInventory1|";
    public static string Strip(string? text){
        int i=text?.LastIndexOf(Marker,StringComparison.Ordinal)??-1;
        return i<0?text??"":text![..i];
    }
    public static bool Enabled(string? text){
        int i=text?.LastIndexOf(Marker,StringComparison.Ordinal)??-1;
        return i<0 || !text!.AsSpan(i+Marker.Length).StartsWith("!");
    }
    public static string Encode(InventorySettings settings,bool enabled=true){
        var bytes=JsonSerializer.SerializeToUtf8Bytes(settings);
        if(bytes.Length>32768)throw new InvalidDataException("Profile exceeds 32 KB. Remove unused rules.");
        return Marker+(enabled?"":"!")+Convert.ToBase64String(bytes);
    }
    public static InventorySettings? Decode(string? text){
        int i=text?.LastIndexOf(Marker,StringComparison.Ordinal)??-1;
        if(i<0 || text!.Length-i>44000)return null;
        try{
            var data=Convert.FromBase64String(text[(i+Marker.Length+(Enabled(text)?0:1))..]);
            if(data.Length>32768)return null;
            return InventorySettings.Parse(System.Text.Encoding.UTF8.GetString(data));
        }
        catch(Exception e) when(e is FormatException or InvalidDataException){return null;}
    }

    public static string[] Shortages(InventorySettings settings,IReadOnlyList<Store> stores) =>
        Levels(settings,stores).Where(s=>s.Amount<s.Target).Select(s=>$"{s.Name}  {s.Counts}").ToArray();

    public static StockLevel[] Levels(InventorySettings settings,IReadOnlyList<Store> stores)
    {
        var stock=InventoryReport.Count(stores);
        return settings.Targets.Where(g=>g.Value>0).Select(g=>{
            var hits=stock.Where(s=>s.ItemId.Equals(g.Key,StringComparison.OrdinalIgnoreCase) ||
                s.Name.Equals(g.Key,StringComparison.OrdinalIgnoreCase)).ToArray();
            var amount=hits.Length==1?hits[0].Quantity:0;
            var name=hits.Length==1?hits[0].Name:g.Key;
            return new StockLevel(name,amount,g.Value);
        }).OrderBy(s=>s.Ratio).ThenBy(s=>s.Name,StringComparer.Ordinal).ToArray();
    }
}
