using System.Reflection;
using HaxInventory.Core;
using Keen.Game2.Client.WorldObjects.CubeGrids;
using Keen.VRage.Library.Extensions;
using Keen.Game2.Client.GameSystems.CameraSystems;
using Keen.Game2.Client.GameSystems.GPS;
using Keen.Game2.Client.WorldObjects.CubeBlocks.Render;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Systems;

using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Multiplayer.Replications.InProcess;
using SE2Core;


namespace HaxInventory.Game;

[FeatureDeclarations]
internal static class Indicator
{
    static FieldInfo? view;
    static readonly HashSet<Entity> panels=new();
    static readonly Dictionary<Entity,PanelRenderer> visible=new();
    static Channel? owner;
    static readonly object Gate=new();
    static bool failed;

    public static void Declare()=>Feature.Define("Inventory face display",f=>{
        var t=typeof(GPSMarkerRenderSessionComponent);
        view=f.NeedField(t,"_cameraComponent");
        f.Postfix(typeof(BlockRenderComponent),"Init",typeof(Indicator),nameof(Add),args:Type.EmptyTypes);
        f.Prefix(typeof(BlockRenderComponent),"Destroy",typeof(Indicator),nameof(Remove),args:Type.EmptyTypes);
        f.Prefix(typeof(GridRenderComponent),"OnBeforeRemovedFromScene",typeof(Indicator),nameof(RemoveGrid),args:Type.EmptyTypes);
        f.Postfix(t,"DrawHUDMarkers",typeof(Indicator),nameof(Render));
        f.Prefix(typeof(Session),nameof(Session.RemoveEntityFromScene),typeof(Indicator),nameof(Unload),args:[typeof(Entity)]);
    });
    static void Add(BlockRenderComponent __instance)
    {
        try { AddCore(__instance); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(Indicator), nameof(Add), failure); }
    }

    static void AddCore(BlockRenderComponent __instance){
        if(__instance.Entity.TryGet<CubeBlockComponent>() is {} b && CargoScan.IsManager(b.Definition.Guid))
            lock(Gate)panels.Add(__instance.Entity);
    }
    static void Remove(BlockRenderComponent __instance)
    {
        try { RemoveCore(__instance); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(Indicator), nameof(Remove), failure); }
    }

    static void RemoveCore(BlockRenderComponent __instance){
        lock(Gate){
            panels.Remove(__instance.Entity);
            if(visible.Remove(__instance.Entity,out var panel))panel.Dispose();
        }
    }
    static void RemoveGrid(GridRenderComponent __instance)
    {
        try { RemoveGridCore(__instance); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(Indicator), nameof(RemoveGrid), failure); }
    }

    static void RemoveGridCore(GridRenderComponent __instance){
        lock(Gate)foreach(var (entity,panel) in visible){
            if(panel.Root.Id.Equals(__instance.RenderRootEntity.Id)){panel.Dispose();visible.Remove(entity);}
        }
    }
    static void Unload(Session __instance)
    {
        try { UnloadCore(__instance); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(Indicator), nameof(Unload), failure); }
    }

    static void UnloadCore(Session __instance){
        if(!__instance.IsUnloading)return;
        lock(Gate)if(owner?.Client==__instance){
            Clear();
            panels.RemoveWhere(e=>e.Scene==__instance.Scene);
        }
    }
    static void Clear(){
        foreach(var panel in visible.Values)panel.Dispose();
        visible.Clear();
        owner=null;
    }

    internal static void Publish(Channel link,CubeBlockComponent block,LightState state){
        try{
            var pairs=link.Server.SessionComponents.Components.OfType<IInProcessReplicationPairingProvider>().FirstOrDefault();
            if(pairs?.GetPairedObject(block.Entity) is {} peer)link.Lights.AddOrUpdate(peer,state);
        }catch(NoMatchingLocalPairingException){ /* Retry on the next heartbeat. */ }
    }
    static void Render(GPSMarkerRenderSessionComponent __instance)
    {
        try { RenderCore(__instance); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(Indicator), nameof(Render), failure); }
    }

    static void RenderCore(GPSMarkerRenderSessionComponent __instance)
    {
        lock(Gate){
            var link=Hooks.Current;
            if(link==null || link.Closed || link.Client.IsUnloading || link.Client.SessionComponents!=__instance.Entity ||
               view?.GetValue(__instance) is not CameraComponent eye)return;
            if(owner!=link){Clear();owner=link;failed=false;}
            if(failed)return;
            try{
                var camera=eye.Data.GetWorldTransform();
                long now=Environment.TickCount64;
                foreach(var panel in visible.Values)panel.Used=false;
                int count=0;
                foreach(var e in panels){
                    if(e.Scene!=link.Client.Scene || !link.Client.Scene.IsEntityAlive(e.DEntity) ||
                       e.TryGet<CubeBlockComponent>() is not {} b || !CargoScan.Valid(link.Client,b) || b.BuildProgress<1)continue;
                    bool board=b.Definition.Guid==CargoScan.BoardId;
                    var pose=b.Data.GetWorldTransform();
                    if((camera.Position-pose.Position).Length()>(board?22:6) || WorldTransform.TransformInv(camera.Position,pose).Z>-.1 ||
                       b.Grid.Entity.TryGet<GridRenderComponent>() is not {} grid || !grid.RenderRootEntity.IsValid)continue;
                    if(!visible.TryGetValue(e,out var panel) || !panel.Root.Id.Equals(grid.RenderRootEntity.Id)){
                        panel?.Dispose();
                        visible[e]=panel=new PanelRenderer(grid.RenderRootEntity,board);
                    }
                    panel.Used=true;
                    link.Lights.TryGetValue(e,out var state);
                    panel.Update(b.Data.Get<RelativeTransform>(),now,state!=null && now-state.Seen<6000?state:null);
                    if(++count==8)break;
                }
                foreach(var (e,panel) in visible)if(!panel.Used){panel.Dispose();visible.Remove(e);}
            }catch(Exception ex){
                failed=true;
                Log.Write("Inventory display stopped for this session: "+ex);
                foreach(var panel in visible.Values)panel.Dispose();
                visible.Clear();
            }
        }
    }
}
