using Keen.VRage.Core.Game.Systems;
using System.Runtime.CompilerServices;
using HaxInventory.Core;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Utils;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.ObjectBuilders;
using Keen.VRage.Library.Extensions;
using SE2Core;
using Keen.VRage.DCS.Scenes;
using System.Collections.Concurrent;

namespace HaxInventory.Game;

internal static class ProfileSave
{
    static readonly Guid Small=new("6b997974-79f8-8e45-9ed1-d42d15b5612c"),Board=new("79763d6e-1112-4200-93fe-cf01194e2bde");
    sealed record Saved(InventorySettings Settings,string Payload,bool Enabled);
    static readonly ConditionalWeakTable<Entity,Saved> profiles=new();
    static readonly ConditionalWeakTable<Scene,ConcurrentQueue<Entity>> pending=new();
    internal static Entity? Take(Scene scene)=>pending.TryGetValue(scene,out var q) && q.TryDequeue(out var e)?e:null;
    static bool Matches(EntityObjectBuilder ob)=>ob.Definition.Guid==Small || ob.Definition.Guid==Board;
    static bool Complete(EntityObjectBuilder ob){
        foreach(var part in ob.ObjectBuilders.AsSpan())if(part is CubeBlockObjectBuilder block)return block.BuildProgress>=1;
        return false;
    }
    internal static void Define(Feature feature){
        feature.Postfix(typeof(GameEntitySerializer),"SerializeComponents",typeof(ProfileSave),nameof(Save));
        feature.Postfix(typeof(GameEntitySerializer),"BuildWithEntity",typeof(ProfileSave),nameof(Load));
        feature.Postfix(typeof(CubeBlockComponent),"OnAddedToScene",typeof(ProfileSave),nameof(Added),args:Type.EmptyTypes);
    }
    static void Added(CubeBlockComponent __instance)
    {
        try { AddedCore(__instance); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(ProfileSave), nameof(Added), failure); }
    }

    static void AddedCore(CubeBlockComponent __instance){
        if(CargoScan.IsManager(__instance.Definition.Guid))
            pending.GetOrCreateValue(__instance.Entity.Scene).Enqueue(__instance.Entity);
    }
    internal static bool Enabled(Entity entity)=>!profiles.TryGetValue(entity,out var saved)||saved.Enabled;
    internal static void Enable(Entity entity,bool value){
        var settings=Read(entity)??new();
        profiles.AddOrUpdate(entity,new(settings,NetworkProfile.Encode(settings,value),value));
    }
    internal static InventorySettings? Read(Entity entity)=>profiles.TryGetValue(entity,out var saved)?saved.Settings:null;
    internal static void Publish(Entity entity,InventorySettings settings){
        if(ReferenceEquals(Read(entity),settings))return;
        bool enabled=Enabled(entity);
        profiles.AddOrUpdate(entity,new(settings,NetworkProfile.Encode(settings,enabled),enabled));
    }
    static void Save(Entity entity,EntityObjectBuilder eob)
    {
        try { SaveCore(entity, eob); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(ProfileSave), nameof(Save), failure); }
    }

    static void SaveCore(Entity entity,EntityObjectBuilder eob){
        if(!profiles.TryGetValue(entity,out var copy)||!Matches(eob))return;
        eob.DebugName=NetworkProfile.Strip(eob.DebugName)+(Complete(eob)?copy.Payload:"");
    }
    static void Load(EntityObjectBuilder builder,Entity __result)
    {
        try { LoadCore(builder, __result); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(ProfileSave), nameof(Load), failure); }
    }

    static void LoadCore(EntityObjectBuilder builder,Entity __result){
        if(Matches(builder)){
            if(Complete(builder)&&NetworkProfile.Decode(builder.DebugName) is {} saved){
                bool enabled=NetworkProfile.Enabled(builder.DebugName);
                profiles.AddOrUpdate(__result,new(saved,NetworkProfile.Encode(saved,enabled),enabled));
            }
            pending.GetOrCreateValue(__result.Scene).Enqueue(__result);
        }
    }
}
