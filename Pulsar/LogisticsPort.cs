namespace HaxInventory.Core;

// Null means unrestricted by the definition. An empty set closes that direction.
// A provider can narrow native permissions, never open a forbidden route.
public sealed record LogisticsPort(
    [property:System.Text.Json.Serialization.JsonIgnore] IReadOnlySet<string>? Inputs,
    [property:System.Text.Json.Serialization.JsonIgnore] IReadOnlySet<string>? Outputs,
    bool Storage=false,bool SingleStack=false,bool OpenOutput=false)
{
    // A definition-specific record takes precedence over a single-bin offer.
    // Only accept bounded runtime values, never callbacks or plugin types.
    public static LogisticsPort? Read(Guid block,Guid inventory,bool single,out string? alias)
    {
        alias=null;
        var data=AppContext.GetData($"SE2.Logistics.v1/{block:N}/{inventory:N}");
        if(data==null && single)data=AppContext.GetData($"SE2.Logistics.v1/{block:N}/{Guid.Empty:N}");
        if(data is not ValueTuple<Guid[],Guid[],string,bool> offer ||
            offer.Item1 is not {Length:<=2048} || offer.Item2 is not {Length:<=2048} ||
            offer.Item3 is not {Length:<=48} slot || !slot.All(char.IsAsciiLetterOrDigit))return null;
        alias=slot;
        static HashSet<string> Keys(IEnumerable<Guid> ids)=>ids.Select(k=>k.ToString("D")).ToHashSet();
        return new(Keys(offer.Item1),Keys(offer.Item2),offer.Item4,OpenOutput:offer.Item1.Length==0);
    }

    public bool Inbound=>Inputs?.Count!=0;
    public bool Outbound=>Outputs?.Count!=0;
    public bool OutputOnly=>!Inbound && Outbound;
    public bool CanCollect=>Storage && Inputs is {Count:>0};
    public bool Accepts(string id)=>Inputs?.Contains(id)??true;
    public bool Supplies(string id)=>Outputs?.Contains(id)??true;
    public string Role=>!Inbound&&!Outbound?"Protected":OutputOnly?"Output":!Outbound?"Input":Storage?"Storage":"Machine";

    public Store Bind(Store bin)
    {
        var policy=Policy.Parse(bin.Name);
        bool allowed=bin.PolicyIssue==null && !policy.Locked && !policy.Categories.Any() && !policy.Balance &&
            (!policy.Collect || CanCollect);
        return bin with {
            Port=this,
            CanSend=allowed && bin.CanSend && Outbound && (OpenOutput && OutputOnly || policy.Special),
            CanReceive=allowed && bin.CanReceive && Inbound && policy.Special
        };
    }

    public string? Error(string rules,IReadOnlyList<ItemChoice> catalog)
    {
        var policy=Policy.Parse(rules);
        if(policy.Invalid || policy.Categories.Any() || policy.Balance || policy.Collect && !CanCollect)
            return "Choose an item rule for this inventory.";
        int feeds=0;
        var seen=new HashSet<string>();
        foreach(var (key,quota) in policy.Quotas){
            var choice=catalog.FirstOrDefault(c=>c.Id==key || c.Key.Equals(key,StringComparison.OrdinalIgnoreCase));
            if(choice==null)return "Remove the unavailable item or select it again.";
            if(!seen.Add(choice.Id))return "Keep one rule per item.";
            if(quota.Amount>1_000_000_000)return "Choose a smaller amount.";
            if(quota.Mode!='L'){
                if(!Accepts(choice.Id))return "This inventory cannot receive "+choice.Label+".";
                feeds++;
            }
            if(quota.Mode=='L' && !Supplies(choice.Id))return "This inventory cannot export "+choice.Label+".";
        }
        return SingleStack && feeds>1?"Only one item fits. Remove the old rule first.":null;
    }
}
