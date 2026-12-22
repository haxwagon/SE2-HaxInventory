using Keen.VRage.Library.Definitions;
using HaxInventory.Core;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Conveyors;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.Conveyors;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.Library.Utils;

namespace HaxInventory.Game;

internal sealed partial class CargoScan
{
    internal sealed record Bridge(MechanicalConveyorComponent Local,MechanicalConveyorComponent Peer,CubeGridComponent Grid,
        string Key,CubeBlockComponent Receiver,InventorySettings Profile);
    readonly Dictionary<string,Bridge> outlets=new();
    internal Bridge? Outlet(string key)=>outlets.GetValueOrDefault(key);
    internal string DockStatus {get;private set;}="No connected receiver.";
    readonly Dictionary<InventoryComponent,Bridge> guests=new();
    readonly Dictionary<(string,string,string),bool> guestRoutes=new();
    readonly HashSet<InventoryComponent> machines=new();
    Bridge? exportPath;
    // Only the sender can schedule a cross-grid move. Receiver storage never joins local sorting.
    internal Move? Export(Bridge? manual){
        clock.Start();
        try{
            foreach(var path in outlets.Values.OrderBy(p=>p.Key,StringComparer.Ordinal)){
                if(manual!=null && path!=manual || !DockExchange.Allowed(Settings,path.Profile,manual!=null))continue;
                exportPath=path;
                var remote=bins.Values.Where(b=>guests.GetValueOrDefault(b.Inventory)==path).Select(b=>b.Store).ToArray();
                var move=DockExchange.Next(Stores,Settings,remote,path.Profile,manual!=null,CanRoute);
                if(move!=null)return move;
                exportPath=null;
            }
            return null;
        }finally{clock.Stop();}
    }

    internal static ItemChoice[] Catalog()=>ItemChoice.Build(Singleton<DefinitionManager>.Instance
        .GetDefinitionsOfTypeAndDescendants<ItemDefinition>().Select(d=>{
            var name=d.DisplayName.EvaluateText();
            return new ItemChoice(name,Category(d,name??""),d.Guid.ToString("D"));
        }));
    internal string[] Products {get;private set;}=[];
    internal string[] DockNames {get;private set;}=[];
    static int Node(MechanicalConveyorComponent c){
        var sys=c.Conveyor.ConveyorSystem;
        var id=c.Definition.SubgraphNodeId;
        return sys.HasNodeWithSubgraphId(c.Entity.DEntity,id)?sys.GetNodeBySubgraphId(c.Entity.DEntity,id):-1;
    }

    static bool Edge(MechanicalConveyorComponent a,MechanicalConveyorComponent b){
        int n=Node(a),m=Node(b);
        if(n<0 || m<0)return false;
        var graph=a.Conveyor.ConveyorSystem.ConveyorGraph;
        var node=graph.GetNode(n);
        if(!node.IsEnabled || node.LinkDecoration is not int lid)return false;
        var link=graph.GetLink(lid);
        return link.OtherSystem==b.Conveyor.ConveyorSystem && link.OtherNodeId==m;
    }
    bool Connected(Bridge path){
        var a=path.Local;
        var b=path.Peer;
        if(!Alive(server,a)||!Alive(server,b)||!Alive(server,a.Conveyor)||!Alive(server,b.Conveyor)||
           !a.IsConnected||!b.IsConnected||!Authorized(server,path.Grid)||!Authorized(server,Grid)||
           a.Entity.TryGet<CubeBlockComponent>()?.Grid!=Grid || b.Entity.TryGet<CubeBlockComponent>()?.Grid!=path.Grid)return false;
        var ca=a.Entity.TryGet<ConnectorComponent>();
        var cb=b.Entity.TryGet<ConnectorComponent>();
        return ca?.IsConnected==true && cb?.IsConnected==true && ca.ConnectedEntity==b.Entity &&
            cb.ConnectedEntity==a.Entity && Edge(a,b) && Edge(b,a);
    }
    static HashSet<InventoryComponent> Reach(InventoryComponent start,ItemDefinition? filter,bool forward,Action? check=null){
        var set=new HashSet<InventoryComponent>();
        int n=0;
        foreach(var inv in ConveyorSystemComponent.IterateReachableInventories(start,filter,forward,false)){
            if((n&31)==0)check?.Invoke();
            if(++n>4096)throw new InvalidDataException("Too many connected inventories.");
            set.Add(inv);
        }
        return set;
    }
    bool AtPort(MechanicalConveyorComponent port,InventoryComponent inv,ItemDefinition? item,bool forward){
        int n=0;
        foreach(var other in ConveyorSystemComponent.IterateReachableInventories(Node(port),port.Conveyor.ConveyorSystem,item,forward,false)){
            if((n&31)==0)CheckBudget();
            if(++n>4096)return false;
            if(other==inv)return true;
        }
        return false;
    }
    bool Across(InventoryComponent source,InventoryComponent target,ItemDefinition item)
    {
        // Only the selected export may cross grids. Recheck the same live connection before dispatch.
        if(guests.ContainsKey(source) || !guests.TryGetValue(target,out var bridge) ||
           bridge!=exportPath || !Connected(bridge) || Unavailable(server,bridge.Receiver)!=null ||
           ProfileSave.Read(bridge.Receiver.Entity)!=bridge.Profile)return false;

        return AtPort(bridge.Local,source,item,false) &&
               AtPort(bridge.Peer,target,item,true) &&
               Reach(source,item,true,CheckBudget).Contains(target);
    }
    void DiscoverDocks(InventoryComponent start,Func<CubeBlockComponent,long> started)
    {
        var blocks=Grid.CubeBlockStorage.GetAllCubeBlocks();
        if(blocks.Length>16384)throw new InvalidDataException("Grid exceeds dock scan limit.");
        foreach(var b in blocks){
            if(b==null || b.Entity.TryGet<ConnectorComponent>() is not {IsConnected:true} c ||
               c.ConnectedEntity?.TryGet<CubeBlockComponent>() is not {} peer || peer.Grid==Grid ||
               !Valid(server,b)||!Valid(server,peer) ||
               b.Entity.TryGet<MechanicalConveyorComponent>() is not {} local ||
               peer.Entity.TryGet<MechanicalConveyorComponent>() is not {} other)continue;
            CheckBudget();
            if(!Edge(local,other) || !Edge(other,local) || !AtPort(local,start,null,false) ||
               !Authorized(server,peer.Grid))continue;
            DockStatus="Connected. Waiting for a powered receiving manager on the conveyor network.";
            var key=Id(b)+" → "+Id(peer);
            var network=other.Conveyor.ConveyorSystem;
            var endpoints=new HashSet<InventoryComponent>();
            int visits=0;
            foreach(var inv in ConveyorSystemComponent.IterateReachableInventories(Node(other),network,null,true,false)){
                CheckBudget();
                if(++visits>4096)throw new InvalidDataException("Dock traversal exceeded 4096 visits.");
                if(inv.ConveyorSystem==network && inv.Entity.TryGet<CubeBlockComponent>() is {} remote &&
                   remote.Grid==peer.Grid && Valid(server,remote))endpoints.Add(inv);
            }
            var receiver=endpoints.Select(i=>i.Entity.TryGet<CubeBlockComponent>()).OfType<CubeBlockComponent>()
                .Where(r=>IsManager(r.Definition.Guid) && Unavailable(server,r)==null)
                .OrderBy(started).ThenBy(Id,StringComparer.Ordinal).FirstOrDefault();
            if(receiver==null || started(receiver)==long.MaxValue ||
               ProfileSave.Read(receiver.Entity) is not {} profile ||
               receiver.Entity.TryGet<InventoryComponent>() is not {} root)continue;
            var path=new Bridge(local,other,peer.Grid,key,receiver,profile);
            if(!Connected(path) || !outlets.TryAdd(key,path))continue;
            var served=Reach(root,null,true,CheckBudget);
            served.UnionWith(Reach(root,null,false,CheckBudget));
            foreach(var inv in endpoints){
                if(!served.Contains(inv) || inv.Entity.TryGet<CubeBlockComponent>() is not {} remote ||
                   !Cargo.Contains(remote.Definition.Guid) || IsManager(remote.Definition.Guid) ||
                   !guests.TryAdd(inv,path))continue;
                seen.Add(inv);
                if(seen.Count>256)throw new InvalidDataException("Docked scan exceeded 256 inventories.");
            }
        }
        DockNames=outlets.Keys.Order(StringComparer.Ordinal).ToArray();
        if(outlets.Count>0)DockStatus=outlets.Values.Any(p=>Settings.AutoPush && Settings.AutoPull && p.Profile.AutoPush && p.Profile.AutoPull)
            ?"Both sides request automatic transfers. Choose one sender or push manually."
            :"Choose a dock to push surplus once. This leaves automatic settings unchanged.";
    }

    // Service inputs receive stock only. Never drain a working reactor, gas
    // generator or production input to equalize another machine.
    void ServiceInputs()
    {
        var products=new HashSet<string>();
        int visits=0;
        foreach(var inv in seen){
            CheckBudget();
            if(Alive(server,inv) && !guests.ContainsKey(inv) && inv.Entity.TryGet<ItemConverterComponent>() is {} machine &&
               inv==machine.OutputInventory){
                foreach(var family in machine.Definition.RecipeDefinitions)
                foreach(var group in family.Value)
                foreach(var recipe in group.Recipes)
                foreach(var output in recipe.Outputs){
                    if(++visits>4096)throw new InvalidDataException("Too many connected recipes.");
                    products.Add(output.Item.DisplayName.EvaluateText());
                }
            }
        }
        Products=products.ToArray();
        if(!Settings.ServiceFuel && !Settings.FeedRefineries)return;
        foreach(var inv in seen){
            if(guests.ContainsKey(inv) || !Alive(server,inv) || inv.Entity.TryGet<CubeBlockComponent>() is not {} block ||
                block.Grid!=Grid || !Valid(server,block) || block is not FunctionalBlockComponent { Functional:true } ||
                !block.Entity.Components.OfType<BlockPermissionsComponent>().Any() || bins.ContainsKey(LocalId(block)))continue;
            string role;
            if(Settings.ServiceFuel && inv.Entity.TryGet<ItemToResourceConverterComponent>() is {} consumer &&
                inv.Entity.TryGet<InventoryComponent>(StringId.Get(ItemToResourceConverterComponent.INVENTORY_TAG_INPUT))==inv){
                var def=consumer.Definition.ItemConsumed;
                if(def==null || def.MassPerUnit<=0)continue;
                var amount=decimal.Floor((decimal)inv.Mass.Max*.10m/(decimal)def.MassPerUnit);
                if(amount<=0)continue;
                role=$"[{def.Guid:D}={amount}M]";
            }
            else if(Settings.FeedRefineries && inv.Entity.TryGet<ItemConverterComponent>() is {} converter &&
                converter.InputInventory==inv && converter.Definition.Guid.ToString("D") is
                "6d1752d7-5e4f-48e5-a80e-2a5f8b1c2161" or "f15e0139-a120-4f16-a313-fb892e2ec603"){
                role="[Ores]";
            }
            else continue;
            // An explicit user rule on the machine always supersedes bulk servicing.
            if(bins.Values.Any(x=>x.Inventory==inv && x.Store.Name.Length>0))continue;
            var bin=Snapshot(inv,block);
            if(bin.Name.Contains("!manual",StringComparison.OrdinalIgnoreCase))continue;
            machines.Add(inv);
            var service=bin with {Id="Service/"+bin.Id,Name=bin.Name+" [Hidden] "+role,CanSend=false};
            bins.Add(service.Id,(inv,service));
        }
    }
    Move? ServiceMove()=>machines.Count==0?null:StorageGuide.Supply(Stores,
        bins.Values.Where(b=>b.Store.Id.StartsWith("Service/",StringComparison.Ordinal)).Select(b=>b.Store),CanRoute);

    bool Endpoint(InventoryComponent inv)=>machines.Contains(inv)?
        Alive(server,inv) && inv.Entity.TryGet<CubeBlockComponent>() is {} b && b.Grid==Grid && Valid(server,b)
        && b is FunctionalBlockComponent {Functional:true} && inv.ConveyorSystem?.IsInventoryRegistered(inv)==true:
        Eligible(inv,out _);
}
