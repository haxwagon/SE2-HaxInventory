using System.Runtime.CompilerServices;
using HaxInventory.Core;
using Keen.Game2.Simulation;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.Utils;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.GameSystems.GameTimes;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Core.Game.Utils;
using Keen.VRage.Multiplayer.SecureIds;
using SE2Core;

namespace HaxInventory.Game;

// Each live server block owns its scan, production confirmation, timers and
// profile. Secure IDs select a block. They never grant authority to a new one.
internal sealed class Manager(CubeBlockComponent anchor)
{
    static readonly ConditionalWeakTable<Channel,Dictionary<CubeBlockComponent,Manager>> Registry=new();
    static long sequence;
    readonly ProductionAdapter production=new();
    InventorySettings settings=ProfileSave.Read(anchor.Entity)??new();
    CubeBlockComponent[] screens=[anchor];
    ItemChoice[]? catalog;
    string lastScan="--:--:--";
    static string LocalTime()=>DateTime.Now.ToString("HH:mm:ss",System.Globalization.CultureInfo.InvariantCulture);
    IReadOnlyList<Store> stock=[],stores=[];
    CargoScan? selected;
    CargoScan.Bridge? push;
    readonly Queue<string> history=new();
    long next,nextCraft,nextLcd,nextReport,movedAt,runId;
    long revision=Interlocked.Increment(ref sequence),control=Interlocked.Increment(ref sequence);
    bool fault,standby;
    string title="Inventory manager",detail="Connecting to conveyors…";
    string? offline;
    static readonly Status Unresolved=new("Manager unavailable","Select a completed manager on your own grid.",
        false,false,false,false,0,new(),[]);

    internal static void Tick(Channel link)
    {
        var server=link.Server;
        if(server.TryGet<ILoadingPhase>()?.SyncLoading==true ||
            server.Get<IGameTime>().DeltaTime!=UpdateTime.TIME_PER_FRAME)return;
        long now=Environment.TickCount64;
        var managers=Registry.GetOrCreateValue(link);
        // Newly placed blocks and previously unconfigured saves participate without opening a terminal.
        for(int i=0;i<16 && ProfileSave.Take(server.Scene) is {} e;i++){
            if(server.Scene.IsEntityAlive(e.DEntity) && e.TryGet<CubeBlockComponent>() is {} b &&
               CargoScan.IsManager(b.Definition.Guid) && !managers.ContainsKey(b))managers.Add(b,new Manager(b));
        }
        long Started(CubeBlockComponent b)=>managers.TryGetValue(b,out var m) && m.runId!=0?m.runId:long.MaxValue;
        var group=Volatile.Read(ref link.Active);
        if(group!=null && now-Interlocked.Read(ref group.Seen)>500)group=null;
        Dictionary<Manager,List<(Selection Panel, Request? Action)>>? views=null;
        if(group!=null){
            views=new();
            foreach(var panel in group.Members){
                Manager? shown=null;
                var request=Interlocked.Exchange(ref panel.Pending,null);
                var ids=server.SessionComponents.Components.OfType<SinglePlayerSecureEntityIdsSessionComponent>().SingleOrDefault();
                var block=ids?.TryGetEntity(panel.Id,null)?.TryGet<CubeBlockComponent>();
                if(block!=null && CargoScan.IsManager(block.Definition.Guid) && CargoScan.Valid(server,block)){
                    try{
                        if(!managers.TryGetValue(block,out var own))managers.Add(block,own=new Manager(block));
                        if(request?.Order==Order.Enable && now-request.Time<=2000 &&
                           Volatile.Read(ref link.Active)==group && CargoScan.Authorized(server,block.Grid)){
                            ProfileSave.Enable(block.Entity,request.Value=="on");
                            own.Reset();
                            own.next=0;
                            panel.RefreshAt=0;
                            request=null;
                        }
                        if(panel.Leader==null || panel.Source!=block || request!=null || now>=panel.RefreshAt ||
                           !CargoScan.Valid(server,panel.Leader)){
                            panel.Source=block;
                            panel.Leader=CargoScan.Leader(server,block,Started);
                            panel.RefreshAt=now+500;
                        }
                        var leader=panel.Leader;
                        if(!managers.TryGetValue(leader,out shown))managers.Add(leader,shown=new Manager(leader));
                    }catch(Exception ex){panel.Message=Unresolved;Log.Write("Network lookup · "+ex.Message);}
                    if(shown!=null){
                        if(!views.TryGetValue(shown,out var list))views[shown]=list=new();
                        list.Add((panel,request));
                    }
                }else panel.Message=Unresolved;
            }
        }
        foreach(var (block,manager) in managers){
            // Blocks on one network share a leader. Send the network command only once.
            var members=views?.GetValueOrDefault(manager);
            bool visible=members!=null;
            var (panel,order)=members?.FirstOrDefault(m=>m.Action!=null)??default;
            if(visible)panel??=members![0].Panel;
            if(order!=null && (order.Revision!=manager.control || now-order.Time>2000 ||
                Volatile.Read(ref link.Active)!=group))order=null;
            if(order==null && now<manager.next){
                if(members!=null)foreach(var m in members)manager.Show(m.Panel);
                continue;
            }
            manager.next=now+2000;
            try{
                if(!CargoScan.Valid(server,block) || !CargoScan.IsManager(block.Definition.Guid)){
                    managers.Remove(block);
                    if(members!=null)foreach(var m in members)m.Panel.Message=Unresolved;
                    continue;
                }
                var elected=CargoScan.Leader(server,block,Started);
                if(elected!=block){
                    // Retain followers so a split or power change brings them back automatically.
                    manager.Reset();
                    if(members!=null)foreach(var m in members)m.Panel.RefreshAt=0;
                    continue;
                }
                manager.Update(link,visible?panel:null,order,now,Started);
            }catch(Exception ex){
                manager.Reset();
                manager.screens=[block];
                manager.Notice("Inventory · retrying",ex.Message);
                manager.fault=true;
                Log.Write("Inventory retry · "+ex.Message);
            }
            try{manager.Broadcast(link,now);}catch(Exception ex){Log.Write("Inventory display · "+ex.Message);}
            if(members!=null)foreach(var m in members)manager.Show(m.Panel);
        }
    }

    void Show(Selection panel){
        bool enabled=ProfileSave.Enabled(panel.Source!.Entity);
        if(panel.ShownRevision==revision && panel.Message is {} prior && prior.Revision==control &&
           prior.Enabled==enabled && prior.CanCraft==production.HasOffer)return;
        panel.ShownRevision=revision;
        panel.Message=new(title,detail,selected!=null && !standby,true,selected!=null,production.HasOffer,control,
            settings,stores,enabled,selected?.Suggestions,push==null?selected?.DockStatus:"Pushing surplus to "+push.Key,history.Reverse().ToArray(),selected?.DockNames,
            selected?.Products,stock,catalog,lastScan);
    }

    void Broadcast(Channel link,long now)
    {
        var data=new LightState(fault || offline!=null && ProfileSave.Enabled(anchor.Entity),selected!=null && !standby,movedAt,StorageGuide.Fill(stores),detail,
            NetworkProfile.Levels(settings,stock),settings.Tasks.ToArray(),now,lastScan);
        foreach(var member in screens){
            if(CargoScan.Valid(link.Server,member) && member.Grid==anchor.Grid)
                Indicator.Publish(link,member,data);
        }
    }

    void Notice(string name,string text)
    {
        fault=false;
        title=name;
        detail=text;
        revision=Interlocked.Increment(ref sequence);
    }

    string Record(string message)
    {
        Log.Write("Verified transfer · "+message);
        movedAt=Environment.TickCount64;
        history.Enqueue(LocalTime()+"  "+message);
        if(history.Count>5)history.Dequeue();
        return message;
    }

    void Reset()
    {
        selected=null;push=null;
        stores=stock=[];
        screens=[anchor];
        runId=0;
        standby=false;
        production.Reset();
        control=Interlocked.Increment(ref sequence);
    }

    void Update(Channel link,Selection? panel,Request? request,long now,Func<CubeBlockComponent,long> started)
    {
        var server=link.Server;
        offline=CargoScan.Unavailable(server,anchor);
        if(offline!=null){
            Reset();
            Notice(ProfileSave.Enabled(anchor.Entity)?"Inventory offline":"Manager off",offline);
            return;
        }
        catalog??=CargoScan.Catalog();
        if(runId==0){
            runId=Interlocked.Increment(ref sequence);
            settings=ProfileSave.Read(anchor.Entity)??settings;
            nextCraft=now+10000;
        }
        var scan=new CargoScan(server,anchor,settings,started,catalog);
        if(panel!=null && now>=nextReport){
            nextReport=now+10000;
            _=Rules.QueueReport(Log.Folder,scan.Stores,scan.Moves,settings);
        }
        if(link.Closed || link.Server!=Sessions.Server || server.IsUnloading ||
            request!=null && (panel==null||Volatile.Read(ref link.Active)!=panel.Members[0]) || Environment.TickCount64-now>2000)
            throw new InvalidDataException("Inventory request interrupted. Refreshing automatically.");
        var controllers=scan.Controllers();
        lastScan=LocalTime();
        bool changed=selected==null || !scan.SameScope(selected) || !screens.ToHashSet().SetEquals(controllers);
        screens=controllers;
        selected=scan;stores=scan.Stores;stock=scan.Stock;
        if(changed){
            production.Reset();
            push=null;
            control=Interlocked.Increment(ref sequence);
        }
        standby=Registry.TryGetValue(link,out var managers) && managers.Values.Any(other=>
            other!=this && other.selected!=null && !other.standby && other.runId<runId && scan.Overlaps(other.selected));
        if(standby){
            Notice("Sorting on standby","Another manager controls this route. Retrying automatically.");
            return;
        }
        var previous=settings;
        var proposed=changed?StorageGuide.Join(settings,stores,screens.Where(b=>b!=anchor)
            .Select(b=>ProfileSave.Read(b.Entity)).OfType<InventorySettings>()):settings;
        bool interrupted=request!=null && changed;
        if(interrupted)request=null;
        if(request?.Order==Order.Assign){
            foreach(var (id,rule) in scan.Suggestions)proposed=ManagerProfile.Tag(proposed,id,rule);
        }else if(request?.Order is Order.Tags or Order.Target or Order.AutoCraft or Order.Import or Order.Edit){
            if(request.Order==Order.Tags && stores.FirstOrDefault(b=>b.Id==request.Key)?.Port?.Error(request.Value,catalog) is {} issue)
                throw new InvalidDataException(issue);
            proposed=request.Order switch{
                Order.Tags when !request.Key.StartsWith("Dock/",StringComparison.Ordinal) && stores.Any(s=>s.Id==request.Key)=>ManagerProfile.Tag(settings,request.Key,request.Value),
                Order.Edit=>ManagerProfile.Edit(settings,request.Key,request.Value),
                Order.Target=>ManagerProfile.Target(settings,request.Key,request.Value),
                Order.AutoCraft=>ManagerProfile.Crafting(settings,ManagerProfile.Switch(settings.AutoCraft,request.Value)),
                Order.Import=>ManagerProfile.Crafting(request.Profile??throw new InvalidDataException(request.Value),false),
                _=>throw new InvalidDataException("Select a connected container first.")
            };
        }
        if(request==null)proposed=scan.Reconcile(proposed);
        if(changed || proposed!=settings){
            _=NetworkProfile.Encode(proposed);
            foreach(var member in screens)
                if(member==anchor || ProfileSave.Read(member.Entity) is not {} saved || saved==previous || !changed)
                    ProfileSave.Publish(member.Entity,proposed);
            if(proposed!=settings){
                settings=proposed;
                production.Reset();
                control=Interlocked.Increment(ref sequence);
                scan=new CargoScan(server,anchor,settings,started,catalog);
                selected=scan;stores=scan.Stores;stock=scan.Stock;
            }
            // Never dispatch a move computed before a topology or policy change.
            Notice(changed?"Network updated":"Rules updated",interrupted?"Connection changed. Review and reapply your edit.":
                $"{stores.Count} connected. Sorting resumes automatically.");
            Log.Write($"Manager {CargoScan.Id(anchor)} · {title} · {stores.Count} stores, {screens.Length} managers, {scan.DockNames.Length} receivers");
            return;
        }
        switch(request?.Order){
            case Order.Push:
                push=scan.Outlet(request.Key);
                if(push==null){Notice("Push cancelled","The receiver is no longer available.");return;}
                break;
            case Order.Production:
                Notice("Production preview",production.Preview(server,scan.Grid,stores,settings.Targets,scan));
                return;
            case Order.Craft:
                Notice("Production",production.Enqueue(server,scan.Grid,stores,settings.Targets,scan));
                return;
            case Order.Panel:
                Notice("Stock panel",StockPanel.Publish(server,scan.Grid,stores));
                return;
            case null:break;
            default:Notice("Monitoring","No rules changed.");return;
        }
        string? result=null;
        if(settings.LiveLcd && now>=nextLcd){
            nextLcd=now+10000;
            result=StockPanel.Publish(server,scan.Grid,stores);
        }
        // A one-shot push belongs to a live pair of connectors and ends as soon as surplus is exhausted.
        var move=scan.Export(push);
        if(push!=null && move==null){
            push=null;
            result="Push finished. No more transferable surplus.";
        }
        move??=scan.Moves.FirstOrDefault();
        if(move!=null)result="Moved "+Record(scan.Transfer(move));
        else if(scan.Consolidate() is {} merged)result=Record(merged);
        else if(settings.AutoCraft && !production.HasOffer && now>=nextCraft){
            nextCraft=now+10000;
            result=production.AutoCraft(server,scan,settings.Targets);
        }
        if(production.HasOffer){revision=Interlocked.Increment(ref sequence);return;}
        Notice(settings.AutoCraft?"Sorting + crafting":"Automatic sorting",
            result??(stores.Count<2?"Connect cargo to a yellow conveyor port.":"Monitoring connected cargo every 2 seconds."));
    }
}
