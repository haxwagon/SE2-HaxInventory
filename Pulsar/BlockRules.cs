using System.Text.RegularExpressions;

namespace HaxInventory.Core;

// Equipment names are player text. Only explicit item directives may initiate
// transfers. Unscoped item directives are unsafe on a multi-inventory block.
public static class BlockRules
{
    static readonly Regex Tags=new(@"\[(?<body>[^\[\]]*)\]",RegexOptions.CultureInvariant);
    public static string Read(string name,int slot,int count)
    {
        if(name.Length>2048 || name.Contains("!manual",StringComparison.OrdinalIgnoreCase))return "[Locked]";
        var rules=new List<string>();
        foreach(Match match in Tags.Matches(name)){
            var token=match.Groups["body"].Value.Trim();
            bool scoped=token.StartsWith('#');
            if(scoped){
                int split=token.IndexOf(' ');
                if(split<2 || !int.TryParse(token.AsSpan(1,split-1),out int index) || index!=slot)continue;
                token=token[(split+1)..].Trim();
            }
            if(token.Equals("Locked",StringComparison.OrdinalIgnoreCase))return "[Locked]";
            if(!scoped && count>1)continue;
            if(token.Contains('=') || token.Equals("Collect",StringComparison.OrdinalIgnoreCase) ||
               token.Equals("Hidden",StringComparison.OrdinalIgnoreCase))rules.Add("["+token+"]");
        }
        var text=string.Join(" ",rules);
        return Policy.Parse(text).Invalid?"[Locked]":text;
    }
}
