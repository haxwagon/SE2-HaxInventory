using System.Globalization;
namespace HaxInventory.Core;

// The inspector and planner share the same parser. Container names remain untouched.
public static class StorageGuide
{
    public static readonly string[] Roles=["Ores","Ingots","Components","Tools","Ammo","Bottles","Consumables","Other","Any"];
    public static string Label(Store bin)
    {
        string name=bin.DisplayName??bin.Name;
        var location=bin.Port==null?bin.Id.Split('/')[^1]:bin.Id.Split('/').ElementAtOrDefault(1);
        return $"{(string.IsNullOrWhiteSpace(name)?"Cargo":name)} ({location})";
    }

    public static string Describe(string text,Func<string,string>? label=null)
    {
        var rule=Policy.Parse(text);
        if(rule.Invalid)return "Invalid rule · protected until corrected";
        var labels=new List<string>();
        if(rule.Locked)labels.Add("Locked");
        if(rule.Hidden)labels.Add("Excluded from stock totals");
        if(rule.Special){
            labels.Add(rule.Collect?"Collect compatible items":"Loadout");
            foreach(var (item,q) in rule.Quotas)
                labels.Add((label?.Invoke(item)??item)+" · "+(q.Mode switch{
                    'M'=>$"keep at least {q.Amount:G29}",'L' when q.Amount==0=>"export",'L'=>$"limit to {q.Amount:G29}",
                    'A'=>"collect all",_=>$"keep {q.Amount:G29}"}));
        }
        else {
            foreach(var role in Roles)
                if(Policy.Parse("["+role+"]").Categories.Any(c=>rule.Categories.Contains(c)))
                    labels.Add(role=="Any"?"Overflow":role);
            if(rule.Balance && rule.Fallback)labels.Add("Balance");
        }
        if(rule.Priority!=1000)labels.Add("Priority "+rule.Priority);
        return labels.Count==0?"Unassigned · can supply items":string.Join(" · ",labels);
    }

    public static (string Mode,string Quantity)? ReadLoadout(string text,string id,string? oldKey=null)
    {
        var entries=Policy.Parse(text).Quotas;
        Quota? Find(string? key)=>entries.FirstOrDefault(p=>p.Key.Equals(key,StringComparison.OrdinalIgnoreCase)).Value;
        if((Find(id)??Find(oldKey)) is not {} q)return null;
        string mode=q.Mode switch{'A'=>"All",'M'=>"Minimum",'L' when q.Amount==0=>"Export",'L'=>"Limit",_=>"Keep"};
        return (mode,q.Amount.ToString("G29",CultureInfo.InvariantCulture));
    }

    public static string Loadout(string tags,string label,string quantity,string mode)
    {
        if(mode=="Export"){mode="Limit";quantity="0";}
        var key=label.Trim();
        if(key.Length is 0 or >256 || key.IndexOfAny(['[',']','=','\r','\n'])>=0)
            throw new InvalidDataException("Select an item.");
        if(mode is not ("Keep" or "Minimum" or "Limit" or "All" or "Remove"))
            throw new InvalidDataException("Choose a loadout rule.");
        var rule=Policy.Parse(tags);
        if(rule.Invalid || rule.Categories.Any() || rule.Balance)
            throw new InvalidDataException("Clear the category first or select a separate loadout bin.");
        var result=new List<string>();
        if(rule.Collect)result.Add("[Collect]");
        if(rule.Locked)result.Add("[Locked]");
        if(rule.Hidden)result.Add("[Hidden]");
        if(rule.Priority!=1000)result.Add($"[P{rule.Priority}]");
        foreach(var (item,q) in rule.Quotas){
            if(item.Equals(key,StringComparison.OrdinalIgnoreCase))continue;
            var value=q.Mode=='A'?"All":q.Amount.ToString("G29",CultureInfo.InvariantCulture)+(q.Mode=='='?"":q.Mode.ToString());
            result.Add($"[{item}={value}]");
        }
        if(mode!="Remove"){
            var value="All";
            if(mode!="All"){
                if(!decimal.TryParse(quantity.Trim(),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var amount)
                   || amount<0 || amount>1_000_000_000)
                    throw new InvalidDataException("Enter a quantity between 0 and 1,000,000,000.");
                value=amount.ToString("G29",CultureInfo.InvariantCulture)+(mode=="Minimum"?"M":mode=="Limit"?"L":"");
            }
            result.Add($"[{key}={value}]");
        }
        return string.Join(" ",result);
    }

    // Reserve one genuinely empty, reachable bin per missing or full category.
    // An approval changes rules only. No inventory is mutated during planning.
    public static Dictionary<string,string> Suggestions(IReadOnlyList<Store> bins,InventorySettings settings,
        Func<string,string,string,bool> route)
    {
        var policies=bins.ToDictionary(b=>b.Id,b=>Policy.Parse(b.Name));
        var spare=bins.Where(b=>b.Port==null && !b.Id.StartsWith("Dock/",StringComparison.Ordinal) && !b.IsManager && b.CanReceive && b.Items.Count==0 && b.FreeMass>0 &&
            !settings.Containers.ContainsKey(b.Id) && !settings.Containers.ContainsKey(b.DisplayName??b.Name) &&
            policies[b.Id] is {Locked:false,Hidden:false,Special:false,Balance:false,Priority:1000} p &&
            !p.Categories.Any()).OrderByDescending(b=>b.FreeMass).ThenBy(b=>b.Id,StringComparer.Ordinal).ToList();
        var result=new Dictionary<string,string>();
        if(spare.Count==0)return result;
        var cargo=bins.Where(b=>b.CanSend && !policies[b.Id].Locked && !policies[b.Id].Special)
            .SelectMany(b=>b.Items.Where(i=>i.Quantity>0 && !policies[b.Id].Accepts(i.Category))
                .Select(i=>(Source:b,Item:i))).GroupBy(x=>x.Item.Category)
            .OrderByDescending(g=>g.Sum(x=>x.Item.Quantity*x.Item.UnitMass)).ThenBy(g=>g.Key,StringComparer.Ordinal);
        foreach(var group in cargo){
            if(spare.Count==0)break;
            foreach(var (source,item) in group){
                bool Fits(Store bin)=>bin.CanReceive && bin.FreeMass>0 &&
                    (!item.Integral || bin.FreeMass>=item.UnitMass) && route(source.Id,bin.Id,item.ItemId);
                if(bins.Any(b=>!policies[b.Id].Locked && !policies[b.Id].Fallback &&
                    policies[b.Id].Accepts(item.Category) && Fits(b)))continue;
                var dest=spare.FirstOrDefault(Fits);
                if(dest==null)continue;
                var role=Roles.FirstOrDefault(r=>r!="Any" && Policy.Parse("["+r+"]").Accepts(item.Category));
                if(role==null)continue;
                result.Add(dest.Id,"["+role+"]");
                spare.Remove(dest);
                break;
            }
        }
        return result;
    }

    // Keep explicit rules from a formerly separate network. Conflicting
    // instructions freeze that bin until reviewed. Never inherit service switches.
    public static InventorySettings Join(InventorySettings current,IReadOnlyList<Store> stores,
        IEnumerable<InventorySettings> peers)
    {
        var next=current;
        foreach(var profile in peers.Distinct()){
            if(profile==current)continue;
            foreach(var bin in stores){
                if(!bin.Id.StartsWith("Local/",StringComparison.Ordinal))continue;
                string name=bin.DisplayName??bin.Name;
                if(!profile.Containers.TryGetValue(bin.Id,out var rule) && (bin.Port!=null || !profile.Containers.TryGetValue(name,out rule)))continue;
                var mine=next.Containers.GetValueOrDefault(bin.Id)??(bin.Port==null?next.Containers.GetValueOrDefault(name):null);
                if(mine==rule || mine!=null && Policy.Parse(mine).Locked)continue;
                next=ManagerProfile.Tag(next,bin.Id,mine==null?rule:"[Locked]");
            }
        }
        return next;
    }

    // Recompute proposals from the current graph only. Rules for disconnected bins
    // survive until those bins return. Never replace a player's assignment.
    public static InventorySettings Reconcile(InventorySettings current,IReadOnlyList<Store> stores,
        Func<string,string,string,bool> route)
    {
        if(!current.AutoAssign)return current;
        var next=current;
        foreach(var (id,role) in Suggestions(stores,current,route)){
            if(next.Containers.Count>=128)break;
            next=ManagerProfile.Tag(next,id,role);
        }
        return next;
    }

    // Service inputs are sinks, so a sorted ore bin can supply them at any priority.
    public static Move? Supply(IEnumerable<Store> cargo, IEnumerable<Store> inputs, Func<string,string,string,bool> route)
    {
        var sources=cargo.Where(b=>b.Port==null && b.CanSend && !b.Id.StartsWith("Dock/",StringComparison.Ordinal) &&
                Policy.Parse(b.Name) is {Locked:false,Special:false})
            .Select(b=>b with {Name="",CanReceive=false}).ToArray();
        foreach(var dest in inputs.Where(b=>b.Capacity>0).OrderByDescending(b=>b.FreeMass/b.Capacity)){
            var room=dest.FreeMass-dest.Capacity*.90m;
            if(room<=0)continue;
            var move=Sorter.Plan([..sources,dest with {FreeMass=room,CanSend=false}],route,1).FirstOrDefault();
            if(move!=null)return move with {Reason="Supply machine"};
        }
        return null;
    }

    public static decimal Fill(IEnumerable<Store> stores)
    {
        decimal used=0,total=0;
        foreach(var bin in stores.Where(b=>b.Capacity>0 && !Policy.Parse(b.Name).Hidden)){
            total+=bin.Capacity;
            used+=bin.Capacity-bin.FreeMass;
        }
        return total==0?0:Math.Clamp(used/total,0,1);
    }
}
