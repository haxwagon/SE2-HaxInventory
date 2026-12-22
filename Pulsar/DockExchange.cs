namespace HaxInventory.Core;

// The sender owns every transfer. A receiver never reaches into another network's local sorting plan.
public static class DockExchange
{
    public static bool Allowed(InventorySettings sender,InventorySettings receiver,bool manual) =>
        manual || (sender.AutoPush && receiver.AutoPull && !(sender.AutoPull && receiver.AutoPush));

    public static Move? Next(IReadOnlyList<Store> local,InventorySettings sender,
        IReadOnlyList<Store> remote,InventorySettings receiver,bool manual,Func<string,string,string,bool> route)
    {
        if(!Allowed(sender,receiver,manual))return null;
        var sources=local.Select(b=>(Bin:b,Rule:Policy.Parse(b.Name)))
            .Where(x=>x.Bin.Port==null && !x.Rule.Hidden && !x.Rule.Locked && x.Bin.CanSend && !x.Bin.Id.StartsWith("Dock/",StringComparison.Ordinal))
            .OrderByDescending(x=>x.Rule.Rank).ThenBy(x=>x.Bin.Id,StringComparer.Ordinal).ToArray();
        var destinations=remote.Select(b=>(Bin:b,Rule:Policy.Parse(b.Name)))
            .Where(x=>x.Bin.Port==null && x.Bin.CanReceive && !x.Bin.IsManager && !x.Rule.Hidden && !x.Rule.Locked && !x.Rule.Special)
            .OrderBy(x=>x.Rule.Rank).ThenBy(x=>x.Bin.Id,StringComparer.Ordinal).ToArray();
        // A target is a network floor. Stocks already in protected loadouts count towards that floor.
        var totals=sources.SelectMany(x=>x.Bin.Items).GroupBy(i=>i.ItemId).ToDictionary(g=>g.Key,g=>g.Sum(i=>i.Quantity));
        foreach(var (bin,rule) in sources)
        foreach(var item in bin.Items){
            var floor=sender.Targets.Where(p=>p.Key.Equals(item.Name,StringComparison.OrdinalIgnoreCase) ||
                p.Key.Equals(item.ItemId,StringComparison.OrdinalIgnoreCase)).Select(p=>p.Value).DefaultIfEmpty().Max();
            var available=Math.Min(item.Quantity,totals[item.ItemId]-floor);
            if(rule.Special){
                var quota=rule.For(item);
                if(quota==null || quota.Mode=='A')continue;
                available=Math.Min(available,item.Quantity-quota.Amount);
            }
            if(available<=0)continue;
            foreach(var (dest,policy) in destinations.OrderBy(x=>!x.Rule.Accepts(item.Category))){
                if(!policy.Accepts(item.Category) && (!receiver.AutoAssign || policy.Categories.Any() ||
                   dest.Items.Count!=0 || policy.Priority!=1000 || policy.Balance))continue;
                decimal amount=available;
                if(item.UnitMass>0 && dest.FreeMass<amount*item.UnitMass)amount=dest.FreeMass/item.UnitMass;
                if(item.UnitVolume>0 && dest.FreeVolume<amount*item.UnitVolume)amount=dest.FreeVolume/item.UnitVolume;
                amount=item.Integral?decimal.Floor(amount):decimal.Round(amount,6,MidpointRounding.ToZero);
                if(amount<=0 || !route(bin.Id,dest.Id,item.ItemId))continue;
                return new(bin.Id,dest.Id,item.ItemId,amount,"Push surplus");
            }
        }
        return null;
    }
}
