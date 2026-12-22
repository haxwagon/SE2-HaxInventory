using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using System.Diagnostics;
using Keen.Game2.Simulation;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.GameSystems.Identities;
using Keen.VRage.Multiplayer;
using Keen.Game2.Simulation.GameSystems.Permissions;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.Conveyors;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.Game2.Simulation.Utils;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.Resources;
using Keen.VRage.Library.Utils;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Core.Game.Utils;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Multiplayer.SecureIds;
using HaxInventory.Core;
using SE2Core;

namespace HaxInventory.Game;

// Created and consumed on one server simulation tick. Never serialize entity
// handles or use a display label as proof that this is still the same block.
internal sealed partial class CargoScan
{
    // Functional block definitions for stock cargo 150/250/750 and the manager.
    internal static readonly Guid ManagerId=new("f5ea35ad-4589-8d42-ae0d-86c1cb74a197");
    internal static readonly Guid BoardId=new("b0ca812c-1909-4100-93d9-c58100c94921");
    internal static bool IsManager(Guid id)=>id==ManagerId || id==BoardId;
    static readonly HashSet<Guid> Cargo = [
        new("8ced36e2-2819-4ad7-a01d-5cbb65308368"),
        new("9bc551c6-54eb-4064-84b6-62ed87018dec"),
        new("080a80fc-435e-46d7-89c0-8c4b38113f28"),
        ManagerId,BoardId
    ];
    readonly Session server;
    readonly ItemChoice[] catalog;
    internal readonly InventorySettings Settings;
    readonly Stopwatch clock=new();
    internal readonly CubeGridComponent Grid;
    internal readonly CubeBlockComponent Anchor;
    readonly Dictionary<string,ItemDefinition> definitions = new();
    readonly Dictionary<string,(InventoryComponent Inventory,Store Store)> bins = new();
    readonly Dictionary<(string,string),HashSet<InventoryComponent>> routes = new();
    readonly HashSet<InventoryComponent> seen = new();
    public bool Reaches(InventoryComponent inventory) => seen.Contains(inventory);
    internal readonly IReadOnlyList<Store> Stores,Stock;
    internal readonly IReadOnlyList<Move> Moves;
    internal readonly IReadOnlyDictionary<string,string> Suggestions;
    int itemCount;

    static bool Alive(Session session,Component? component) => component?.Entity is { } entity &&
        ReferenceEquals(entity.Scene,session.Scene) && session.Scene.IsEntityAlive(entity.DEntity);
    internal static bool Valid(Session session,CubeBlockComponent? block) => block!=null &&
        Alive(session,block) && !block.IsDestroyed && Alive(session,block.Grid) && !block.Grid.GridClosing;
    internal static string Id(CubeBlockComponent block)
    {
        var p=block.AABB.Min;
        return $"{block.Grid.DisplayName.EvaluateText()}/{p.X},{p.Y},{p.Z}";
    }

    static string LocalId(CubeBlockComponent block)
    {
        var p=block.AABB.Min;
        return $"Local/{p.X},{p.Y},{p.Z}";
    }

    // The SDK asset inherits a functional cargo block with no separate power
    // sink. Check the grid's live electricity network, including batteries.
    internal const string Disconnected="Manager conveyor offline.";
    internal static string? Unavailable(Session server,CubeBlockComponent block)
    {
        if(!Valid(server,block) || !IsManager(block.Definition.Guid))return "Manager removed or unloaded.";
        if(block.BuildProgress<1 || block is not FunctionalBlockComponent {Functional:true} ||
            !block.Entity.Components.OfType<BlockPermissionsComponent>().Any())return "Complete or repair this manager.";
        if(!Authorized(server,block.Grid))return "A locally owned single-player grid is required.";
        if(!ProfileSave.Enabled(block.Entity))return "This manager is off.";
        var distributor=block.Grid.Entity.TryGet<ResourceDistributorComponent>();
        if(!block.Grid.GridIsTurnedOn || distributor?.TryGetResourceStats(StringId.Get("ResourceElectricity")) is not {} stats ||
            stats.AvailableResources<=0 || block is PowerableBlockComponent {Enabled:false} or PowerableBlockComponent {Supplied:false})
            return "Manager has no power.";
        var inventory=block.Entity.Components.OfType<InventoryComponent>().FirstOrDefault();
        if(inventory?.ConveyorSystem is not {} network || !Alive(server,network) ||
            network.Entity!=block.Grid.Entity || !network.IsInventoryRegistered(inventory))
            return Disconnected;
        return null;
    }

    internal static bool Authorized(Session server,CubeGridComponent grid)
    {
        if(!server.SessionComponents.Components.OfType<SinglePlayerSecureEntityIdsSessionComponent>().Any())
            return false;
        var ids=server.SessionComponents.Components.OfType<IdentitiesSessionComponent>().SingleOrDefault();
        var local=server.TryGet<IInProcessClientProvider>();
        if(ids==null || local==null || ids.TryGetClientFromIdentity(ids.LocalIdentity)!=local.LocalClientId ||
            ids.GetClientIds().Any(id=>id!=local.LocalClientId))return false;
        var actor=ids.LocalIdentity;
        var permissions=server.SessionComponents.Components.OfType<PermissionsSessionComponent>().FirstOrDefault();
        return actor.IsValid() && permissions?.IsOwner(grid.Entity,actor)==true;
    }

    internal CargoScan(Session session,CubeBlockComponent anchor,InventorySettings settings,Func<CubeBlockComponent,long> started,ItemChoice[] catalog)
    {
        server=session;
        this.catalog=catalog;
        Anchor=anchor;
        if(Unavailable(server,anchor) is {} problem)throw new InvalidDataException(problem);
        Grid=anchor.Grid;
        Settings=settings;
        var sources=anchor.Entity.Components.OfType<InventoryComponent>().Take(2).ToArray();
        if(sources.Length!=1 || !Eligible(sources[0],out _))
            throw new InvalidDataException("Cargo offline or conveyor registration incomplete.");
        var start=sources[0];
        seen.Add(start);
        clock.Start();
        // A dock can expose inventories on another grid. Bound traversal independently
        // so foreign inventories never consume a local slot or claim this manager's network.
        int visits=0;
        foreach(bool forward in new[]{true,false})
        {
            foreach(var entry in ConveyorSystemComponent.IterateReachableInventories(start,null,forward,false))
            {
                CheckBudget();
                if(++visits>4096)throw new InvalidDataException("Conveyor traversal exceeded 4096 visits.");
                if(!ReferenceEquals(entry.ConveyorSystem,start.ConveyorSystem))continue;
                seen.Add(entry);
                if(seen.Count>256)throw new InvalidDataException("Conveyor scan exceeded 256 inventories.");
            }
        }
        DiscoverDocks(start,started);
        foreach(var inventory in seen)
        {
            CheckBudget();
            if(!Eligible(inventory,out var block))continue;
            var store=Snapshot(inventory,block,managed:!Cargo.Contains(block.Definition.Guid));
            if(guests.ContainsKey(inventory))
                store=store with {Id="Dock/"+store.Id,CanSend=false};
            if(!bins.TryAdd(store.Id,(inventory,store)))throw new InvalidDataException("Duplicate storage location.");
            if(bins.Count>256)throw new InvalidDataException("Inventory scan exceeded 256 inventories.");
        }
        Stores=bins.Values.Where(b=>!guests.ContainsKey(b.Inventory)).Select(b=>b.Store).OrderBy(b=>b.Id,StringComparer.Ordinal).ToArray();
        var converterStock=new List<Store>();
        foreach(var inv in seen){
            CheckBudget();
            if(Tracked(inv) || !Alive(server,inv) || inv.Entity.TryGet<ItemConverterComponent>() is not {} converter ||
                inv!=converter.InputInventory && inv!=converter.OutputInventory ||
                inv.Entity.TryGet<FunctionalBlockComponent>() is not {} machine || machine.Grid!=Grid || !Valid(server,machine))continue;
            converterStock.Add(Snapshot(inv,machine) with {Name="",CanReceive=false,CanSend=false});
        }
        Stock=converterStock.Count==0?Stores:[..Stores,..converterStock];
        ServiceInputs();
        var regular=Sorter.Plan(Stores,CanRoute,1);
        var servicing=regular.Count==0?ServiceMove():null;
        Moves=regular.Count>0?regular:servicing==null?[]:[servicing];
        Suggestions=!settings.AutoAssign?StorageGuide.Suggestions(Stores,settings,CanRoute):new Dictionary<string,string>();
        CheckBudget();
        clock.Stop();

    }

    void CheckBudget()
    {
        if(clock.ElapsedMilliseconds>50)
            throw new InvalidDataException("Conveyor scan exceeded its time budget. Retrying automatically.");
    }

    bool Eligible(InventoryComponent inventory,out CubeBlockComponent block)
    {
        block=null!;
        if(!Alive(server,inventory) || inventory.ConveyorSystem is not { } network ||
            !Alive(server,network) || network.Entity!=(guests.TryGetValue(inventory,out var other)?other.Grid:Grid).Entity || !network.IsInventoryRegistered(inventory))return false;
        var b=inventory.Entity.TryGet<CubeBlockComponent>();
        if(b==null || !Valid(server,b) || b.Grid.Entity!=network.Entity ||
            (b.Grid!=Grid && !Cargo.Contains(b.Definition.Guid)) ||
            !b.Entity.Components.OfType<FunctionalBlockComponent>().Any(f=>f.Functional) ||
            !b.Entity.Components.OfType<BlockPermissionsComponent>().Any())return false;
        block=b;
        return true;
    }

    static string Category(ItemDefinition def,string name) => def.Type switch {
        ItemTypes.Consumable => "Consumable",
        ItemTypes.Ore => "Ore",
        ItemTypes.Material => "Ingot",
        ItemTypes.Component => "Component",
        _ when name.Contains("bottle",StringComparison.OrdinalIgnoreCase) => "Bottle",
        _ when new[]{"ammo","magazine","cartridge","round","missile"}.Any(
            t=>name.Contains(t,StringComparison.OrdinalIgnoreCase)) => "Ammo",
        _ when new[]{"welder","grinder","drill","rifle","pistol","tool"}.Any(
            t=>name.Contains(t,StringComparison.OrdinalIgnoreCase)) => "Tool",
        _ => "Other"
    };

    Store Snapshot(InventoryComponent inventory,CubeBlockComponent block,bool managed=false)
    {
        var items=new Dictionary<string,StackItem>();
        foreach(var stack in inventory.Items)
        {
            if(++itemCount>1024)throw new InvalidDataException("More than 1,024 stacks in this network.");
            var def=stack.Definition;
            var key=def.Guid.ToString("D");
            definitions[key]=def;
            var name=def.DisplayName.EvaluateText();
            decimal quantity=(decimal)stack.Amount;
            if(items.TryGetValue(key,out var item))items[key]=item with { Quantity=item.Quantity+quantity };
            else items.Add(key,new(key,name,Category(def,name),quantity,(decimal)def.MassPerUnit,0,!def.IsDivisible));
        }
        var mass=inventory.Mass;
        var label=block.Entity.Components.OfType<FunctionalBlockComponent>().First().DisplayName.EvaluateText();
        string entityName=label;
        if(managed && inventory.Definition.InventoryName is {} title){
            var display=title.EvaluateText(x=>x=="Entity"?label:null);
            if(!string.IsNullOrWhiteSpace(display))label=display.Contains(label,StringComparison.Ordinal)?display:label+" · "+display;
        }
        var store=new Store(Id(block),label,Math.Max(0,(decimal)mass.Max-(decimal)mass.Current),decimal.MaxValue,
            items.Values.ToArray(),true,HasSlot(inventory) || items.Keys.Any(id=>definitions[id].IsStackable),
            (decimal)mass.Max,IsManager(block.Definition.Guid),label);
        var profile=Settings;
        if(block.Grid!=Grid)profile=guests[inventory].Profile;
        var local=LocalId(block);
        if(managed)return Managed(inventory,block,local,store,entityName);
        var ruleKey=!profile.Containers.ContainsKey(local) && profile.Containers.ContainsKey(store.Id)?store.Id:local;
        return profile.Apply(store with {Id=ruleKey}) with {Id=block.Grid==Grid?local:store.Id};
    }

    static bool HasSlot(InventoryComponent inventory) =>
        inventory.Definition.MaxStacks is not int limit || inventory.Items.Length<limit;

    static StackSlot Slot(InventoryComponent inv,int i){
        var item=inv.Items[i];
        return new(item.Definition.Guid,item.MetaData,item.Definition.IsStackable);
    }
    static (int Source,int Target)? Slots(InventoryComponent a,InventoryComponent b,ItemDefinition def)=>
        StackSlots.Find(def.Guid,a.Items.Length,i=>Slot(a,i),b.Items.Length,i=>Slot(b,i),HasSlot(b));

    internal string? Consolidate()
    {
        foreach(var bin in Stores){
            var inv=bins[bin.Id].Inventory;
            // A machine may associate each stack with a separate job.
            if(bin.Port!=null)continue;
            if(!Endpoint(inv) || StackSlots.Duplicate(bin.Name,inv.Items.Length,i=>Slot(inv,i)) is not {} pair)continue;
            var source=inv.Items[pair.Source];
            var def=source.Definition;
            // SE2 checks free mass even for internal moves. The later slot is removed
            // first, leaving the earlier destination index unchanged.
            if(source.Amount*def.MassPerUnit>inv.Mass.Max-inv.Mass.Current || !def.CanFitInventoryFilter(inv))continue;
            if(Unavailable(server,Anchor) is {} issue)throw new InvalidDataException(issue);
            int count=inv.Items.Length;
            var total=inv.CountItem(def);
            var moved=inv.TransferByIdx(inv,pair.Source,pair.Target,source.Amount,allowPartial:false);
            if(moved==0 && inv.Items.Length==count && inv.CountItem(def)==total)continue;
            if(moved!=source.Amount || inv.Items.Length!=count-1 || inv.CountItem(def)!=total){
                ProfileSave.Enable(Anchor.Entity,false);
                throw new InvalidDataException("Stack verification failed. Manager switched off. Check "+StorageGuide.Label(bin));
            }
            return $"Stacked {def.DisplayName.EvaluateText()} in {StorageGuide.Label(bin)}";
        }
        return null;
    }

    bool CanRoute(string from,string to,string item)
    {
        if(!bins.TryGetValue(from,out var a) || !bins.TryGetValue(to,out var b) || a.Inventory==b.Inventory ||
            !a.Store.CanSend || !b.Store.CanReceive || !definitions.TryGetValue(item,out var def) ||
            !def.CanFitInventoryFilter(b.Inventory) || Slots(a.Inventory,b.Inventory,def)==null)return false;
        CheckBudget();
        if(a.Store.Port?.Supplies(item)==false || b.Store.Port?.Accepts(item)==false ||
           !Permitted(a.Inventory,def,true) || !Permitted(b.Inventory,def,false))return false;
        if(guests.ContainsKey(a.Inventory) || guests.ContainsKey(b.Inventory)){
            if(a.Store.Port!=null || b.Store.Port!=null)return false;
            var key=(from,to,item);
            if(!guestRoutes.TryGetValue(key,out bool ok)){
                if(guestRoutes.Count>=128)throw new InvalidDataException("Dock route budget exceeded.");
                guestRoutes[key]=ok=Across(a.Inventory,b.Inventory,def);
            }
            return ok;
        }
        if(!routes.TryGetValue((from,item),out var targets))
        {
            CheckBudget();
            if(routes.Count>=128)throw new InvalidDataException("Conveyor route budget exceeded.");
            targets=new();
            int visits=0;
            foreach(var endpoint in ConveyorSystemComponent.IterateReachableInventories(a.Inventory,def,true,false))
            {
                CheckBudget();
                if(++visits>4096)throw new InvalidDataException("Route traversal exceeded 4096 visits.");
                if(!ReferenceEquals(endpoint.ConveyorSystem,a.Inventory.ConveyorSystem))continue;
                targets.Add(endpoint);
                if(targets.Count>256)throw new InvalidDataException("Conveyor route exceeded 256 inventories.");
            }
            routes.Add((from,item),targets);
        }
        return targets.Contains(b.Inventory);
    }

    // Only mutually reachable managers on this owned grid share controls.
    internal static CubeBlockComponent Leader(Session server,CubeBlockComponent block,Func<CubeBlockComponent,long> started)
    {
        if(Unavailable(server,block)!=null)return block;
        var start=block.Entity.Components.OfType<InventoryComponent>().Single();
        var forward=Reach(start,null,true);
        return Reach(start,null,false)
            .Where(inv=>ReferenceEquals(inv.ConveyorSystem,start.ConveyorSystem) && forward.Contains(inv))
            .Select(inv=>inv.Entity.TryGet<CubeBlockComponent>()).OfType<CubeBlockComponent>()
            .Where(b=>b.Grid==block.Grid && IsManager(b.Definition.Guid) && Unavailable(server,b)==null)
            .Append(block).Distinct().OrderBy(started).ThenBy(b=>ReadPriority(b)).ThenBy(Id,StringComparer.Ordinal).First();
    }
    static int ReadPriority(CubeBlockComponent b)=>ProfileSave.Read(b.Entity)==null?1:0;

    internal CubeBlockComponent[] Controllers(){
        var start=Anchor.Entity.Components.OfType<InventoryComponent>().Single();
        var both=Reach(start,null,true);
        both.IntersectWith(Reach(start,null,false));
        return bins.Values.Where(b=>b.Store.IsManager && both.Contains(b.Inventory))
            .Select(b=>b.Inventory.Entity.TryGet<CubeBlockComponent>()).OfType<CubeBlockComponent>()
            .Where(b=>Unavailable(server,b)==null).Append(Anchor).Distinct().ToArray();
    }

    internal InventorySettings Reconcile(InventorySettings candidate){
        if(!candidate.AutoAssign || !ReferenceEquals(candidate,Settings))return candidate;
        clock.Start();
        try{
            var result=StorageGuide.Reconcile(Settings,Stores,CanRoute);
            CheckBudget();
            return result;
        }finally{clock.Stop();}
    }

    internal bool Overlaps(CargoScan other)=>Grid==other.Grid && seen.Any(i=>!guests.ContainsKey(i) &&
        other.seen.Contains(i) && !other.guests.ContainsKey(i));

    internal bool SameScope(CargoScan before) => ReferenceEquals(Settings,before.Settings) &&
        ReferenceEquals(Anchor,before.Anchor) &&
        ReferenceEquals(Grid,before.Grid) && seen.SetEquals(before.seen) && machines.SetEquals(before.machines) &&
        DockNames.SequenceEqual(before.DockNames) && outlets.All(kv=>before.Outlet(kv.Key)==kv.Value) && guests.Count==before.guests.Count &&
        guests.All(kv=>before.guests.TryGetValue(kv.Key,out var path) && kv.Value==path) &&
        bins.Count==before.bins.Count && bins.All(kv=>
            before.bins.TryGetValue(kv.Key,out var other) && ReferenceEquals(other.Inventory,kv.Value.Inventory) &&
            other.Store.Name==kv.Value.Store.Name && other.Store.BlockTags==kv.Value.Store.BlockTags && other.Store.PolicyIssue==kv.Value.Store.PolicyIssue);

    internal string Describe(Move move)
    {
        var name=definitions[move.ItemId].DisplayName.EvaluateText();
        string Label(string id)=>StorageGuide.Label(bins[id].Store);
        return $"{move.Quantity:0.######} {name} · {Label(move.From)} → {Label(move.To)}";
    }

    internal string Transfer(Move move)
    {
        routes.Clear();guestRoutes.Clear();
        clock.Start();
        var a=bins[move.From].Inventory;
        var b=bins[move.To].Inventory;
        var def=definitions[move.ItemId];
        var quantity=(FixedPoint)move.Quantity;
        if(quantity<=0 || (decimal)quantity!=move.Quantity || !Authorized(server,Grid) ||
            !Endpoint(a) || !Endpoint(b) || !CanRoute(move.From,move.To,move.ItemId) || Slots(a,b,def) is not {} slots)
            throw new InvalidDataException("Route, capacity or permission changed. Rechecking.");
        int index=slots.Source;
        // Move a single physical stack so per-item metadata stays with it.
        quantity=FixedPoint.Min(quantity,a.Items[index].Amount);
        var start=a.CountItem(def);
        var end=b.CountItem(def);
        if(quantity<=0 || quantity*def.MassPerUnit>b.Mass.Max-b.Mass.Current)
            throw new InvalidDataException("Target no longer has space.");
        if(Unavailable(server,Anchor) is {} issue)throw new InvalidDataException(issue);
        var moved=a.TransferByIdx(b,index,slots.Target,quantity,allowPartial:false);
        if(start-a.CountItem(def)!=moved || b.CountItem(def)-end!=moved){
            ProfileSave.Enable(Anchor.Entity,false);
            throw new InvalidDataException("Unexpected inventory deltas. Manager switched off. Inspect both containers.");
        }
        if(moved!=quantity)throw new InvalidDataException("Native inventory declined the transfer.");
        return Describe(move with { Quantity=(decimal)moved });
    }
}
