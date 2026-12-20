using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using HaxInventory.Core;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.GameSystems.Permissions;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.Scenes;
using Keen.VRage.Library.Utils;
using Keen.VRage.Multiplayer.SecureIds;
using SE2Core;

namespace HaxInventory.Game;

internal static class StockPanel
{
    const string Tag = "[HaxStock]";

    // Vanilla/Content/Blocks/LCDPanels/*/*/*LcdMultiPanelDefinition.def.
    // Cockpits and production blocks also carry LcdMultiPanelComponent.
    static readonly HashSet<Guid> Standalone =
    [
        new("8b0ea873-1075-423c-a8cd-4c0b08d8e1fd"), new("d9dc5505-f7ac-4e94-b394-034f52afd1d9"), // corner
        new("387b5386-608d-454c-b03a-af7b7282a78f"), new("c8e83a5c-1599-4b00-a729-c746384913a4"),
        new("19a5b3ef-5d28-452b-8df9-68eb3855233a"), // flat
        new("ffd9444d-55ad-4872-b514-8fd39de4610c"), new("fa3cec6b-051f-4c8e-99c2-fcb242745d27"), // narrow
        new("8f338d48-eb1f-4fcf-8e9e-e23a7e574942"), new("eda61c36-e1c9-4be2-a9be-8fe497d9eff1"),
        new("efaaa2d5-edb0-4715-8cd7-7bdd0b1aa848") // wide
    ];

    // Never infer permission from a header on user text. A reload or manual edit
    // requires setting the entire text back to the opt-in tag.
    static readonly ConditionalWeakTable<LcdMultiPanelComponent, string> LastReport = new();

    // Called only for the explicit panel action, on the server simulation thread.
    public static string Publish(Session server, CubeGridComponent grid, IReadOnlyList<Store> stores)
    {
        if (!ReferenceEquals(server, Sessions.Server) || server.IsUnloading ||
            !server.Scene.IsCurrentThreadDCS() || grid.GridClosing ||
            !ReferenceEquals(grid.Entity.Scene, server.Scene) || !server.Scene.IsEntityAlive(grid.Entity.DEntity))
            return "LCD unavailable.";

        var components = server.SessionComponents.Components;
        var actor = components.OfType<IPlayerIdentityProvider>().SingleOrDefault()?.LocalIdentity;
        var permissions = components.OfType<PermissionsSessionComponent>().SingleOrDefault();
        if (!components.OfType<SinglePlayerSecureEntityIdsSessionComponent>().Any() ||
            actor is not { } owner || !owner.IsValid() || permissions == null ||
            grid.Entity.TryGet<OwnershipComponent>() == null || !permissions.IsOwner(grid.Entity, owner))
            return "Only the grid owner can publish stock.";

        LcdMultiPanelComponent? panel = null;
        bool duplicate = false;
        var blocks = grid.CubeBlockStorage.GetAllCubeBlocks();
        if (blocks.Length > 16384) return "Grid exceeds the LCD scan limit.";
        foreach (var candidate in blocks)
        {
            if (candidate == null) continue;
            foreach (var lcd in candidate.Entity.Components.OfType<LcdMultiPanelComponent>())
            {
                if (lcd.SurfaceCount != 1 || !Standalone.Contains(lcd.Definition.Guid) ||
                    lcd.GetSurfaceState(0).Text?.StartsWith(Tag, StringComparison.Ordinal) != true) continue;
                if (panel != null) duplicate = true;
                panel = lcd;
            }
        }

        if (duplicate) return "Keep only one [HaxStock] LCD on this grid.";
        if (panel == null) return "Set one LCD's text to [HaxStock].";
        var block = panel.Entity.TryGet<CubeBlockComponent>();
        if (block == null || block.Grid != grid || !server.Scene.IsEntityAlive(panel.Entity.DEntity) ||
            block.IsDestroyed || !(block.BuildProgress >= 1) ||
            panel.Entity.TryGet<BlockPermissionsComponent>() == null ||
            !permissions.CanUseBlockAction(panel.Entity, grid.Entity, owner, StringId.Get("Unrestricted")))
            return "LCD inaccessible or incomplete.";

        ref readonly var surface = ref panel.GetSurfaceState(0);
        if (surface.Content != LcdPanelContent.TextAndImage || surface.Images is not { Length: 0 })
            return "Choose Text and Image and remove all images.";
        if (surface.Text != Tag && (!LastReport.TryGetValue(panel, out var previous) || previous != surface.Text))
            return "LCD protected. Reset text to [HaxStock] to opt in.";

        var stock = InventoryReport.Count(stores);
        var report = Format(stock);
        if (surface.Text != report)
        {
            panel.SetSurfaceText(0, report);
            LastReport.AddOrUpdate(panel, report);
        }
        return $"LCD stock snapshot: {stock.Count} item types.";
    }

    static string Format(IReadOnlyList<Stock> stock)
    {
        const int limit = 10;
        var text = new StringBuilder(Tag).Append("  ").Append(stock.Count).Append(" types");
        foreach (var item in stock.Take(limit))
        {
            string name = item.Name.Replace('\r', ' ').Replace('\n', ' ');
            text.Append('\n').Append(item.Quantity.ToString("G29", CultureInfo.InvariantCulture))
                .Append("  ").Append(name.Length <= 24 ? name : name[..21] + "...");
        }
        if (stock.Count > limit) text.Append("\n+ ").Append(stock.Count - limit).Append(" more");
        return text.ToString();
    }
}
