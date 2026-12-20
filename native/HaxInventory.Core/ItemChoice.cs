namespace HaxInventory.Core;

// Only catalog entries, never the search string, become item rules. Continue to read
// existing name-based targets and use stable IDs for ambiguous display names.
public sealed record ItemChoice(string Name,string Category,string Id)
{
    public string Key {get;init;}=Name;
    public string Label=>Key==Name?Name:$"{Name} ({Id[..Math.Min(Id.Length,6)]})";

    public static ItemChoice[] Build(IEnumerable<ItemChoice> definitions) =>
        definitions.Where(d=>!string.IsNullOrWhiteSpace(d.Name) && !string.IsNullOrWhiteSpace(d.Id))
            .DistinctBy(d=>d.Id,StringComparer.OrdinalIgnoreCase)
            .GroupBy(d=>d.Name,StringComparer.OrdinalIgnoreCase)
            .SelectMany(g=>g.Select(d=>g.Count()>1 || d.Name.IndexOfAny(['[',']','=','\r','\n'])>=0
                ?d with {Key=d.Id}:d))
            .OrderBy(d=>d.Name,StringComparer.OrdinalIgnoreCase).ThenBy(d=>d.Id,StringComparer.Ordinal).ToArray();

    public static ItemChoice[] Find(IEnumerable<ItemChoice> choices,string? query,string category){
        var words=(query??"").Split(' ',StringSplitOptions.RemoveEmptyEntries);
        return choices.Where(d=>(category=="All" || d.Category==category) && words.All(w=>
            d.Name.Contains(w,StringComparison.OrdinalIgnoreCase) ||
            d.Category.Contains(w,StringComparison.OrdinalIgnoreCase))).ToArray();
    }
}
