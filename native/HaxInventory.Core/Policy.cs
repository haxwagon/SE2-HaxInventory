using System.Globalization;
using System.Text.RegularExpressions;

namespace HaxInventory.Core;

internal sealed record Quota(decimal Amount, char Mode);

internal sealed class Policy
{
    private static readonly Regex Words = new(@"[\p{L}0-9]+", RegexOptions.CultureInvariant);
    private static readonly Regex Tags = new(@"\[([^\[\]]*)\]", RegexOptions.CultureInvariant);
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private readonly HashSet<string> categories = new(Names);
    private readonly Dictionary<string, Quota> quotas = new(Names);

    internal int Priority { get; private set; } = 1000;
    internal bool Locked { get; private set; }
    internal bool Hidden { get; private set; }
    internal bool Balance { get; private set; }
    internal bool Collect { get; private set; }
    internal bool Special { get; private set; }
    internal IEnumerable<string> Categories => categories;
    internal IEnumerable<KeyValuePair<string,Quota>> Quotas => quotas;
    internal bool Fallback => categories.Contains("any");
    internal int Rank => Priority + (Fallback ? 10000 : 0);
    internal bool Invalid { get; private set; }
    internal bool Accepts(string category) => !Special && (categories.Contains(Normalize(category)) || categories.Contains("any"));
    internal Quota? For(StackItem item) => quotas.GetValueOrDefault(item.ItemId) ?? quotas.GetValueOrDefault(item.Name);

    private static string Normalize(string word) => word.ToLowerInvariant() switch
    {
        "ore" or "ores" => "ore",
        "ingot" or "ingots" or "material" or "materials" => "ingot",
        "component" or "components" => "component",
        "tool" or "tools" => "tool",
        "ammo" or "ammunition" => "ammo",
        "bottle" or "bottles" => "bottle",
        "food" or "consumable" or "consumables" => "food",
        "other" => "other",
        _ => ""
    };

    internal static Policy Parse(string name)
    {
        var p = new Policy();
        void Word(string token)
        {
            var key = token.ToLowerInvariant();
            switch (key)
            {
                case "locked": case "seat": case "protected": p.Locked = true; break;
                case "hidden": p.Hidden = true; break;
                case "balance": p.Balance = true; break;
                case "special": p.Special = true; break;
                default:
                    var category = Normalize(key);
                    if (category.Length > 0) p.categories.Add(category);
                    break;
            }
        }
        if (name.Contains("no sorting", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("control station", StringComparison.OrdinalIgnoreCase)) p.Locked = true;
        var plain = Tags.Replace(name, m =>
        {
            var tag = m.Groups[1].Value.Trim();
            int split = tag.IndexOf('=');
            if (split >= 0)
            {
                p.Special = true;
                var key = tag[..split].Trim();
                var value = tag[(split + 1)..].Trim().ToUpperInvariant();
                char mode = value == "ALL" ? 'A' : value.EndsWith('M') ? 'M' : value.EndsWith('L') ? 'L' : '=';
                decimal amount = 0;
                if (mode == 'M' || mode == 'L') value = value[..^1].Trim();
                if (key.Length == 0 ||
                    (mode != 'A' && !decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount)) ||
                    !p.quotas.TryAdd(key, new(amount, mode))) p.Invalid = true;
            }
            else if (tag.Equals("Collect",StringComparison.OrdinalIgnoreCase)) p.Collect = p.Special = true;
            else if (tag.Equals("Any", StringComparison.OrdinalIgnoreCase)) p.categories.Add("any");
            else if (tag.Length > 1 && tag[0] is 'P' or 'p' && char.IsDigit(tag[1]))
            {
                if (int.TryParse(tag.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n is > 0 and <= 9999)
                    p.Priority = n;
                else p.Invalid = true;
            }
            else foreach (Match word in Words.Matches(tag)) Word(word.Value);
            return " ";
        });
        if (plain.Contains('[') || plain.Contains(']')) p.Invalid = true;
        foreach (Match word in Words.Matches(plain)) Word(word.Value);
        p.Locked |= p.Invalid;
        return p;
    }
}
