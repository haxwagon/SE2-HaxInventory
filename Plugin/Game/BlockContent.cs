using Keen.Game2.Client.UI.InGame;
using Keen.Game2.Client.UI.Shared.SystemNotification;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Multiplayer.SecureIds;
using SE2Core;

namespace HaxInventory.Game;

internal static class BlockContent
{
    static Session? world;
    static bool finished;

    // Called on the engine thread after Sessions.Refresh(). A missing mod is advisory only.
    internal static void Check()
    {
        if (world != Sessions.Client)
        {
            world = Sessions.Client;
            finished = false;
        }
        if (finished || world == null) return;
        try { CheckWorld(world); }
        catch (Exception ex)
        {
            finished = true;
            Log.Write($"Block content check failed: {ex.Message}");
        }
    }

    static void CheckWorld(Session client)
    {
        if (client.IsUnloading || Sessions.Server is not { IsUnloading: false } server) return;

        // Count simulation frames so a slow load or a paused menu cannot consume the grace period.
        var parts = client.SessionComponents.Components;
        if (parts.OfType<FixedLoadingPhaseSessionComponent>().FirstOrDefault() is not { FramesFinished: >= 300 } ||
            parts.OfType<ILoadingPhase>().Any(phase => phase.SyncLoading) ||
            parts.OfType<SessionInGameUISessionComponent>().FirstOrDefault() is not { } ui ||
            !server.SessionComponents.Components.OfType<SinglePlayerSecureEntityIdsSessionComponent>().Any()) return;

        finished = true;
        Guid[] expected = [CargoScan.ManagerId, CargoScan.BoardId];
        var definitions = DefinitionManager.Instance;
        var missing = expected.Where(id => !definitions.TryGetDefinition(id, out var def) ||
            def is not CubeBlockDefinition).ToArray();
        if (missing.Length == 0)
        {
            Log.Write($"All {expected.Length} companion block definitions loaded.");
            return;
        }

        string state = missing.Length == expected.Length ? "missing" : "incomplete";
        string title = $"HaxInventory blocks {state}";
        const string help = "Subscribe to HaxInventory on Steam Workshop (3859904996), enable it in this world's mods and reload.";
        Log.Write($"{title}. {help} Missing definitions: {string.Join(", ", missing)}");
        ui.DisplayNotification(new NotificationViewModel(title, help, TimeSpan.FromSeconds(12)));
    }
}
