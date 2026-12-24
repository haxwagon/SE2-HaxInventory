using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Scenes;
using Keen.VRage.Multiplayer.SecureIds;
using HaxInventory.Core;
using SE2Core;

namespace HaxInventory.Game;

internal enum Order { Enable, Production, Craft, Panel, Assign, Edit, Push, Tags, Target, AutoCraft, Import }
internal sealed record Request(Order Order,long Time,long Revision,string Key="",string Value="",InventorySettings? Profile=null);
internal sealed record Status(string Title,string Detail,bool Running,bool Ready,bool Scanned,
    bool CanCraft,long Revision,InventorySettings Settings,IReadOnlyList<Store> Stores,bool Enabled=true,
    IReadOnlyDictionary<string,string>? Suggestions=null,string? DockStatus=null,string[]? History=null,string[]? Docks=null,string[]? Products=null,IReadOnlyList<Store>? Stock=null,ItemChoice[]? Catalog=null,string LastScan="--:--:--");

// Only immutable commands and snapshots cross the UI/server boundary.
internal sealed class Selection(EntityId id)
{
    internal Selection[] Members=[];
    internal readonly EntityId Id=id;
    internal Request? Pending;
    internal volatile Status? Message;
    internal long Seen;
    internal int Importing;
    internal Keen.Game2.Simulation.WorldObjects.CubeBlocks.CubeBlockComponent? Leader,Source;
    internal long RefreshAt,ShownRevision;
}

internal sealed class Channel(Session client,Session server)
{
    internal readonly Session Client=client,Server=server;
    internal Selection? Active;
    internal readonly System.Runtime.CompilerServices.ConditionalWeakTable<Keen.VRage.DCS.Components.Entity,LightState> Lights=new();
    internal volatile bool Closed;
}

[FeatureDeclarations]
internal static class Hooks
{
    static Feature inventory=null!;
    internal static volatile Channel? Current;
    public static void Declare()=>inventory=Feature.Define("HaxInventory cargo",f=>{
        ProfileSave.Define(f);
        f.Postfix(typeof(Scene),"Tick",typeof(Hooks),nameof(Simulation),args:[typeof(bool)]);});

    public static void Tick()
    {
        BlockContent.Check();
        var old=Current;
        var client=Sessions.Client;
        var server=Sessions.Server;
        bool active=client!=null && server!=null && BlockSection.Available && inventory?.On==true;
        if(old!=null && (!active || old.Client!=client || old.Server!=server))
        {
            old.Closed=true;
            Current=null;
        }
        if(active && Current==null)Current=new Channel(client!,server!);
    }

    static void Simulation(Scene __instance)
    {
        try { SimulationCore(__instance); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(Hooks), nameof(Simulation), failure); }
    }

    static void SimulationCore(Scene __instance)
    {
        var link=Current;
        if(link!=null && !link.Closed && link.Server.Scene==__instance &&
            __instance.IsCurrentThreadDCS() && !link.Server.IsUnloading && BlockSection.Available)
            Manager.Tick(link);
    }
}
