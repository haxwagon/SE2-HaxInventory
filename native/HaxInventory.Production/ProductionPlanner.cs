namespace HaxInventory.Production;

// Use one reachable stock pool per invocation. Recipe amounts refer to one complete
// conversion, with output efficiency already applied. IDs are ordinal, not labels.
public sealed record Recipe(string Id, IReadOnlyDictionary<string, decimal> Inputs,
    IReadOnlyDictionary<string, decimal> Outputs);
public sealed record Target(string Item, decimal Wanted, int Priority = 0, decimal MarginPercent = 0);
public sealed record Machine(string Id, IReadOnlySet<string> Recipes, int MaxQueueSize, bool Enabled = true);
public sealed record Queued(string Machine, string Recipe, int Runs, bool Active = false);
public sealed record Suggestion(string Machine, string Recipe, int Runs, string Item);
public sealed record Shortage(string Item, decimal Amount, string Reason);
public sealed record ProductionPlan(IReadOnlyList<Suggestion> Suggestions,
    IReadOnlyList<Shortage> Shortages, IReadOnlyDictionary<string, decimal> Projected);

public static class ProductionPlanner
{
    // Include the active batch and all pending batches. In SE2 the active batch
    // does not occupy a pending queue slot. Never replace or cancel existing work.
    public static ProductionPlan Plan(IReadOnlyDictionary<string, decimal> stock,
        IEnumerable<Target> targets, IEnumerable<Recipe> recipes, IEnumerable<Machine> machines,
        IEnumerable<Queued> queued, int maxRuns = int.MaxValue)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxRuns);
        var goals = targets.ToDictionary(x => x.Item, StringComparer.Ordinal);
        var catalog = recipes.ToDictionary(x => x.Id, StringComparer.Ordinal);
        var fleet = machines.ToDictionary(x => x.Id, StringComparer.Ordinal);
        if (stock.Any(x => x.Value < 0) || fleet.Values.Any(m => m.MaxQueueSize < 0) ||
            goals.Values.Any(g => g.Wanted < 0 || g.MarginPercent is < 0 or > 100) ||
            catalog.Values.Any(r => r.Outputs.Count == 0 || r.Outputs.Any(x => x.Value <= 0) ||
                r.Inputs.Any(x => x.Value <= 0)))
            throw new ArgumentException("Invalid inventory, machine, target or recipe.");

        // Projected includes future output. Available excludes it so one planning
        // pass cannot spend the same inputs twice or rely on work still in progress.
        var available = new Dictionary<string, decimal>(stock, StringComparer.Ordinal);
        var projected = new Dictionary<string, decimal>(available, StringComparer.Ordinal);
        var slots = fleet.Values.ToDictionary(m => m.Id, m => m.MaxQueueSize);
        var load = fleet.Values.ToDictionary(m => m.Id, _ => 0L);
        var suggestions = new List<Suggestion>();
        var reasons = new Dictionary<string, string>();

        void Reserve(Recipe recipe, int runs)
        {
            foreach (var (id, units) in recipe.Inputs)
            {
                available[id] = available.GetValueOrDefault(id) - units * runs;
                projected[id] = projected.GetValueOrDefault(id) - units * runs;
            }
            foreach (var (id, units) in recipe.Outputs)
                projected[id] = projected.GetValueOrDefault(id) + units * runs;
        }

        foreach (var batch in queued)
        {
            if (batch.Runs <= 0 || !fleet.ContainsKey(batch.Machine) ||
                !catalog.TryGetValue(batch.Recipe, out var recipe))
                throw new ArgumentException("Invalid queue entry.", nameof(queued));
            Reserve(recipe, batch.Runs);
            load[batch.Machine] += batch.Runs;
            if (!batch.Active) slots[batch.Machine]--;
        }

        decimal Level(string id) => projected.GetValueOrDefault(id);
        bool Needs(Target g) => Level(g.Item) < g.Wanted * (1m - g.MarginPercent / 100m);

        var byOutput = catalog.Values.OrderBy(r => r.Id, StringComparer.Ordinal)
            .SelectMany(r => r.Outputs.Keys.Select(id => (id, recipe: r))).ToLookup(x => x.id, x => x.recipe);
        foreach (var goal in goals.Values.Where(g => g.Wanted > 0 && Needs(g)).OrderByDescending(g => g.Priority)
            .ThenBy(g => Level(g.Item) / g.Wanted).ThenBy(g => g.Item, StringComparer.Ordinal))
        {
            if (!Needs(goal)) continue; // A previous recipe may have supplied a co-product.
            string item = goal.Item;
            string reason = "No recipe";
            foreach (var recipe in byOutput[item])
            {
                if (maxRuns == 0 || Level(item) >= goal.Wanted) break;
                decimal yield = recipe.Outputs[item] - recipe.Inputs.GetValueOrDefault(item);
                if (yield <= 0) continue;
                var eligible = fleet.Values.Where(m => m.Enabled && slots[m.Id] > 0 && m.Recipes.Contains(recipe.Id))
                    .OrderBy(m => load[m.Id]).ThenBy(m => m.Id, StringComparer.Ordinal).ToArray();
                if (eligible.Length == 0)
                {
                    if (reason == "No recipe") reason = "No available queue";
                    continue;
                }
                decimal runs = Math.Min(maxRuns, decimal.Ceiling((goal.Wanted - Level(item)) / yield));
                foreach (var (id, units) in recipe.Inputs)
                {
                    decimal free = Math.Max(0, available.GetValueOrDefault(id));
                    if (goals.TryGetValue(id, out var keep))
                        free = Math.Min(free, Math.Max(0, Level(id) - keep.Wanted));
                    runs = Math.Min(runs, decimal.Floor(free / units));
                }
                reason = "Insufficient inputs";
                // Split once per converter, independent of how many runs were requested.
                for (int i = 0; runs > 0 && i < eligible.Length; i++)
                {
                    string id = eligible[i].Id;
                    int count = (int)decimal.Ceiling(runs / (eligible.Length - i));
                    suggestions.Add(new(id, recipe.Id, count, item));
                    Reserve(recipe, count);
                    slots[id]--;
                    load[id] += count;
                    maxRuns -= count;
                    runs -= count;
                }
            }
            reasons[item] = maxRuns == 0 ? "Run limit" : reason;
        }
        var shortages = goals.Values.Where(g => g.Wanted > 0 && Needs(g)).OrderBy(g => g.Item, StringComparer.Ordinal)
            .Select(g => new Shortage(g.Item, g.Wanted - Level(g.Item),
                reasons.GetValueOrDefault(g.Item, "Insufficient inputs"))).ToArray();
        return new(suggestions, shortages, projected);
    }
}
