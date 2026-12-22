using HaxInventory.Core;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.PersistentRequests;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;

namespace HaxInventory.Game;

internal sealed partial class CargoScan
{
    readonly HashSet<InventoryComponent> tracked=new();
    internal bool Tracked(InventoryComponent inv)=>tracked.Contains(inv);

    static bool Permitted(InventoryComponent inv,ItemDefinition item,bool from)
    {
        foreach(var modifier in inv.Entity.Components.OfType<IItemRequestModifier>())
            if(!(from?modifier.CanPullFrom(inv,item):modifier.CanPushTo(inv,item)))return false;
        return true;
    }

    Store Managed(InventoryComponent inv,CubeBlockComponent block,string local,Store store,string entityName)
    {
        tracked.Add(inv);
        var def=inv.Definition;
        var id=block.Definition.Guid;
        var siblings=block.Entity.Components.OfType<InventoryComponent>().ToArray();
        int n=Array.IndexOf(siblings,inv);
        if(n<0)throw new InvalidDataException("Inventory changed during scan.");
        string suffix=$"/{id:N}/{def.Guid:N}/{n}";
        var label=store.DisplayName;
        if(siblings.Length>1 && (def.InventoryName==null || siblings.Count(i=>i.Definition.Guid==def.Guid)>1))
            label+=$" · Slot {n+1}";

        // The optional offer only narrows directions and item sets. A distinct
        // key per slot allows several independent inventories on one block.
        var offer=LogisticsPort.Read(id,def.Guid,siblings.Length==1,out var slot);
        if(slot!=null)suffix=slot.Length==0?"":"/"+slot;
        IReadOnlySet<string>? inputs=offer?.Inputs,outputs=offer?.Outputs;
        if(!def.SortedWhitelist.IsDefaultOrEmpty){
            var allowed=def.SortedWhitelist.Select(d=>d.Guid.ToString("D")).ToHashSet();
            inputs=inputs==null?allowed:inputs.Where(allowed.Contains).ToHashSet();
            outputs=outputs==null?allowed:outputs.Where(allowed.Contains).ToHashSet();
        }
        if(inv.Entity.TryGet<ItemConverterComponent>() is {} converter && converter.InputInventory!=converter.OutputInventory){
            if(converter.InputInventory==inv)outputs=new HashSet<string>();
            if(converter.OutputInventory==inv)inputs=new HashSet<string>();
        }
        if(inv.Entity.TryGet<ItemToResourceConverterComponent>()!=null)outputs=new HashSet<string>();
        if(def.PreventStockpilingFromRemovingItems)outputs=new HashSet<string>();
        if(def.PreventStockpilingFromAddingItems)inputs=new HashSet<string>();
        var port=new LogisticsPort(inputs,outputs,offer?.Storage==true,def.MaxStacks==1,offer?.OpenOutput==true);
        var key=local+suffix;
        var tags=BlockRules.Read(entityName,n+1,siblings.Length);
        var rules=tags=="[Locked]"?tags:Settings.Containers.GetValueOrDefault(key,tags);
        return port.Bind(store with { Id=key, DisplayName=label, Name=rules, BlockTags=tags,
            Slot=siblings.Length==1?0:n+1, PolicyIssue=rules.Length==0?null:port.Error(rules,catalog) });
    }
}
