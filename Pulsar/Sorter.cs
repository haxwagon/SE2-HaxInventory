namespace HaxInventory.Core;

public static class Sorter
{
    private sealed class Bin(Store store)
    {
        public Store Store { get; } = store;
        public Policy Policy { get; } = Policy.Parse(store.Name);
        public decimal Mass = store.FreeMass;
        public decimal Volume = store.FreeVolume;
        public Dictionary<string, decimal> Stock { get; } = store.Items.GroupBy(i => i.ItemId)
            .ToDictionary(g => g.Key, g => g.Sum(i => i.Quantity));

        public decimal Amount(StackItem item) => Stock.GetValueOrDefault(item.ItemId);
        public Quota? Rule(StackItem item)=>Policy.For(item) ?? (Policy.Collect && Store.Port?.CanCollect==true && Store.Port.Accepts(item.ItemId)?new Quota(0,'A'):null);
        public decimal Available(StackItem item,bool finite=false)
        {
            if (!Store.CanSend || Policy.Locked || Store.Port?.Supplies(item.ItemId)==false) return 0;
            var have = Amount(item);
            if (!Policy.Special) return have;
            var q = Rule(item);
            if (finite && q?.Mode=='A') return have;
            return q is { Mode: '=' or 'L' } ? Math.Max(0, have - q.Amount) : 0;
        }
        public decimal Room(StackItem item)
        {
            if (!Store.CanReceive || Policy.Locked || Store.Port?.Accepts(item.ItemId)==false ||
                Store.Port?.SingleStack==true && Stock.Any(p=>p.Value>0 && p.Key!=item.ItemId)) return 0;
            static decimal Fits(decimal free, decimal unit) =>
                unit == 0 || free == decimal.MaxValue || (unit < 1 && free >= decimal.MaxValue * unit)
                    ? decimal.MaxValue : free / unit;
            return Math.Min(Fits(Mass, item.UnitMass), Fits(Volume, item.UnitVolume));
        }
        public void Change(StackItem item, decimal delta)
        {
            Stock[item.ItemId] = Amount(item) + delta;
            if (Mass != decimal.MaxValue) Mass -= delta * item.UnitMass;
            if (Volume != decimal.MaxValue) Volume -= delta * item.UnitVolume;
        }
    }

    public static IReadOnlyList<Move> Plan(IReadOnlyList<Store> stores,
        Func<string, string, string, bool> canRoute, int maxMoves = 64)
    {
        ArgumentNullException.ThrowIfNull(canRoute);
        var result = new List<Move>();
        if (maxMoves <= 0 || stores.Count < 2) return result;
        if (stores.Any(s => string.IsNullOrWhiteSpace(s.Id) || s.FreeMass < 0 || s.FreeVolume < 0) ||
            stores.Select(s => s.Id).Distinct().Count() != stores.Count)
            throw new ArgumentException("Expected unique inventory IDs and nonnegative capacity.");
        var bins = stores.Select(s => new Bin(s)).OrderBy(b => b.Policy.Rank)
            .ThenBy(b => b.Store.Id, StringComparer.Ordinal).ToArray();
        var items = new List<StackItem>();
        foreach (var group in stores.SelectMany(s => s.Items).GroupBy(i => i.ItemId).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var item = group.First();
            if (string.IsNullOrWhiteSpace(item.ItemId) || item.UnitMass < 0 || item.UnitVolume < 0 ||
                group.Any(i => i.Quantity < 0 || (i.Integral && i.Quantity != decimal.Truncate(i.Quantity)) ||
                    i.Integral != item.Integral || i.UnitMass != item.UnitMass || i.UnitVolume != item.UnitVolume ||
                    i.Category != item.Category || i.Name != item.Name))
                throw new ArgumentException("Conflicting or invalid stack data for " + group.Key);
            items.Add(item);
        }

        bool Transfer(Bin from, Bin to, StackItem item, decimal wanted, string reason,bool finite=false)
        {
            if (from == to || result.Count >= maxMoves) return false;
            decimal units = Math.Min(wanted, Math.Min(from.Available(item,finite), to.Room(item)));
            units = item.Integral ? decimal.Truncate(units) : decimal.Round(units, 6, MidpointRounding.ToZero);
            if (units <= 0 || !canRoute(from.Store.Id, to.Store.Id, item.ItemId)) return false;
            from.Change(item, -units);
            to.Change(item, units);
            result.Add(new Move(from.Store.Id, to.Store.Id, item.ItemId, units, reason));
            return true;
        }

        // Fill finite loadouts before catch-all rules. Never steal a reserved loadout.
        foreach (var all in new[] { false, true })
        foreach (var dest in bins.Where(b => b.Policy.Special && !b.Policy.Locked && b.Store.CanReceive))
        foreach (var item in items)
        {
            var quota = dest.Rule(item);
            if (quota is null || quota.Mode == 'L' || (quota.Mode == 'A') != all) continue;
            foreach (var source in System.Linq.Enumerable.Reverse(bins).OrderBy(b => b.Policy.Accepts(item.Category)))
            {
                var missing = all ? decimal.MaxValue : quota.Amount - dest.Amount(item);
                if (missing <= 0 || dest.Room(item) <= 0) break;
                Transfer(source, dest, item, missing, "Loadout",!all);
                if (result.Count >= maxMoves) return result;
            }
        }
        // Fill higher priorities first, then share each item among matching local bins.
        foreach (var item in items)
        {
            var destinations = bins.Where(b => b.Policy.Accepts(item.Category) && b.Store.CanReceive && !b.Policy.Locked).ToArray();
            foreach (var source in System.Linq.Enumerable.Reverse(bins))
            {
                if (source.Available(item) <= 0) continue;
                foreach (var dest in destinations)
                {
                    if (source.Policy.Accepts(item.Category) && dest.Policy.Rank >= source.Policy.Rank) break;
                    Transfer(source, dest, item, decimal.MaxValue, "Sort " + item.Category);
                    if (result.Count >= maxMoves) return result;
                    if (source.Available(item) <= 0) break;
                }
            }
            foreach (var peers in destinations.Where(b => b.Store.CanSend &&
                (!b.Policy.Fallback || b.Policy.Balance) && !b.Store.Id.StartsWith("Dock/",StringComparison.Ordinal)).GroupBy(b => b.Policy.Rank))
            {
                var group = peers.ToArray();
                if (group.Length < 2) continue;
                var mean = group.Sum(b => b.Amount(item)) / group.Length;
                var minimum = item.Integral ? decimal.Floor(mean) : mean;
                var maximum = item.Integral ? decimal.Ceiling(mean) : mean;
                foreach (var dest in group.OrderBy(b => b.Amount(item)))
                foreach (var source in group.OrderByDescending(b => b.Amount(item)))
                {
                    var need = minimum - dest.Amount(item);
                    var extra = source.Amount(item) - maximum;
                    if (need <= 0 && extra <= 0) continue;
                    var quantity = Math.Min(maximum - dest.Amount(item), source.Amount(item) - minimum);
                    if (need > 0 && extra > 0) quantity = Math.Min(need, extra);
                    Transfer(source, dest, item, quantity, "Balance");
                    if (result.Count >= maxMoves) return result;
                }
            }
        }
        return result;
    }
}
