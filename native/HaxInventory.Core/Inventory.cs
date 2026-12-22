namespace HaxInventory.Core;

// IDs identify physical inventories within one scan. Never replay a move on a later snapshot.
public sealed record StackItem(string ItemId, string Name, string Category, decimal Quantity,
    decimal UnitMass, decimal UnitVolume = 0, bool Integral = true);
public sealed record Store(string Id, string Name, decimal FreeMass, decimal FreeVolume,
    IReadOnlyList<StackItem> Items, bool CanSend = true, bool CanReceive = true,
    decimal Capacity = 0, bool IsManager = false, string? DisplayName = null, LogisticsPort? Port = null,
    string BlockTags = "", int Slot = 0, string? PolicyIssue = null);
public sealed record Move(string From, string To, string ItemId, decimal Quantity, string Reason);
public sealed record Stock(string ItemId, string Name, string Category, decimal Quantity);

public static class InventoryReport
{
    public static IReadOnlyList<Stock> Count(IEnumerable<Store> stores) =>
        stores.Where(s => !Policy.Parse(s.Name).Hidden).SelectMany(s => s.Items)
            .GroupBy(x => x.ItemId, StringComparer.Ordinal)
            .Select(g => new Stock(g.Key, g.First().Name, g.First().Category, g.Sum(i => i.Quantity)))
            .OrderBy(x => x.Category, StringComparer.Ordinal).ThenBy(x => x.Name, StringComparer.Ordinal).ToArray();
}
