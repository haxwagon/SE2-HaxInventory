using System.Diagnostics;
using HaxInventory.Core;
using HaxInventory.Production;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.Game2.Simulation.Utils;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.Scenes;
using Keen.VRage.Library.Mathematics;
using SE2Core;

namespace HaxInventory.Game;

// Invoked only by Manager on the local server simulation thread. A preview never
// retains a live inventory, queue buffer or strong reference to a world object.
internal sealed class ProductionAdapter
{
    private sealed record Offer(WeakReference<ItemConverterComponent> Converter, Suggestion Job,
        decimal Wanted, decimal OnHand, decimal Incoming, long Expires);
    private Offer? pending;
    internal bool HasOffer=>pending!=null && pending.Expires>=Environment.TickCount64;
    internal void Reset() => pending = null;
    private const string PreviewKey = "Preview production";

    internal string Preview(Session server, CubeGridComponent grid, IReadOnlyList<Store> stores,
        IReadOnlyDictionary<string, decimal> targets, CargoScan scan)
    {
        Reset();
        return Analyze(server, grid, stores, targets, scan, null);
    }

    internal string Enqueue(Session server, CubeGridComponent grid, IReadOnlyList<Store> stores,
        IReadOnlyDictionary<string, decimal> targets, CargoScan scan)
    {
        var offer = pending;
        Reset();
        if (offer == null || offer.Expires < Environment.TickCount64) return $"Preview production first ({PreviewKey}).";
        return Analyze(server, grid, stores, targets, scan, offer);
    }

    // Manager calls this only while the user has enabled the timed sorting loop.
    // No cached proposal or stale manual confirmation can authorize an auto job.
    internal string AutoCraft(Session server, CargoScan scan, IReadOnlyDictionary<string, decimal> targets)
    {
        Reset();
        if (!scan.Settings.AutoCraft || !ReferenceEquals(targets, scan.Settings.Targets))
            return "Automatic crafting off or settings changed.";
        return Analyze(server, scan.Grid, scan.Stores, targets, scan, null, automatic: true);
    }

    private string Analyze(Session server, CubeGridComponent grid, IReadOnlyList<Store> stores,
        IReadOnlyDictionary<string, decimal> targets, CargoScan scan, Offer? confirm, bool automatic = false)
    {
        if (!ReferenceEquals(server, Sessions.Server) || server.IsUnloading ||
            !server.Scene.IsCurrentThreadDCS() || scan.Grid != grid || !CargoScan.Valid(server, scan.Anchor))
            return "Production grid unavailable.";
        if (targets.Count == 0) return "Add a production target in this panel first.";
        if (targets.Count > 64) return "Production supports up to 64 targets per preview.";
        var timer = Stopwatch.StartNew();
        var stock = InventoryReport.Count(stores).ToDictionary(x => x.ItemId, x => x.Quantity);
        var inputNames=new Dictionary<string,string>();
        var labels = new Dictionary<string, string>();
        var machines = new Dictionary<string, ItemConverterComponent>();
        var native = new Dictionary<string, ItemRecipeDefinition>();
        var recipes = new Dictionary<string, Recipe>();
        var fleet = new List<Machine>();
        var queue = new List<Queued>();
        int stacks = 0, visits = 0;

        void Count(InventoryComponent inventory)
        {
            if(scan.Tracked(inventory))return;
            foreach (var stack in inventory.Items)
            {
                if (++stacks > 1024) throw new InvalidDataException("Production exceeds 1024 stacks.");
                string id = stack.Definition.Guid.ToString("D");
                stock[id] = stock.GetValueOrDefault(id) + (decimal)stack.Amount;
            }
        }

        string Register(ItemRecipeDefinition definition, FixedPoint efficiency)
        {
            string key = $"{definition.Guid:D}/{efficiency.RawValue}";
            if (recipes.ContainsKey(key)) return key;
            var inputs = new Dictionary<string, decimal>();
            var outputs = new Dictionary<string, decimal>();
            foreach (var input in definition.Inputs)
            {
                string id = input.Item.Guid.ToString("D");
                inputNames[id]=input.Item.DisplayName.EvaluateText();
                inputs[id] = inputs.GetValueOrDefault(id) + (decimal)input.Amount;
            }
            foreach (var output in definition.Outputs)
            {
                string id = output.Item.Guid.ToString("D");
                labels.TryAdd(id, output.Item.DisplayName.EvaluateText());
                outputs[id] = outputs.GetValueOrDefault(id) + (decimal)(output.Amount * efficiency);
            }
            recipes.Add(key, new(key, inputs, outputs));
            native.Add(key, definition);
            return key;
        }

        // Same grid only. Refuse an incomplete snapshot instead of planning
        // against a partial count. Count busy converters but never edit their jobs.
        var blocks = grid.CubeBlockStorage.GetAllCubeBlocks();
        if (blocks.Length > 16384) return "Grid exceeds the production scan limit.";
        foreach (var block in blocks)
        {
            if (block == null || block.Entity.TryGet<ItemConverterComponent>() is not { } converter) continue;
            if (!CargoScan.Valid(server, block) || block.Grid != grid) return "Production grid changed. Rescan.";
            if (!scan.Reaches(converter.InputInventory) && !scan.Reaches(converter.OutputInventory)) continue;
            if (fleet.Count >= 32) return "More than 32 production blocks on this grid.";
            string machine = CargoScan.Id(block);
            machines.Add(machine, converter);
            Count(converter.InputInventory);
            if (converter.OutputInventory != converter.InputInventory) Count(converter.OutputInventory);
            var efficiency = converter.Definition.EfficiencyMultiplier;
            var data = block.Entity.Data;
            if (!data.TryGet<ItemConverterComponent.ConversionQueueData>(out var pendingQueue))
                return "Converter queue unavailable. Rescan.";
            bool active = data.TryGet<ItemConverterComponent.ConversionQueueItem>(out var current);
            if (active) queue.Add(new(machine, Register(current.Recipe.Value, efficiency), current.Times, true));
            if (pendingQueue.ConversionQueue.Count > 64) return "Production queue exceeds scan limit.";
            for (int i = 0; i < pendingQueue.ConversionQueue.Count; i++)
            {
                var entry = pendingQueue.ConversionQueue[i];
                queue.Add(new(machine, Register(entry.Recipe.Value, efficiency), entry.Times));
            }
            var allowed = new HashSet<string>();
            bool idle = !active && pendingQueue.ConversionQueue.Count == 0 && !converter.Crafting &&
                converter is not AutoItemConverterComponent &&
                block.Entity.Components.OfType<FunctionalBlockComponent>().Any(f => f.Functional &&
                    !f.DisplayName.EvaluateText().Contains("!manual", StringComparison.OrdinalIgnoreCase)) &&
                block.Entity.Components.OfType<BlockPermissionsComponent>().Any();
            foreach (var category in converter.Definition.RecipeDefinitions)
            foreach (var group in category.Value)
            foreach (var recipe in group.Recipes)
            {
                if (++visits > 4096) return "Production recipe scan exceeded its limit.";
                string id = Register(recipe, efficiency);
                if (idle && Ready(converter, recipe, recipes[id])) allowed.Add(id);
            }
            fleet.Add(new(machine, allowed, converter.Definition.MaxQueueSize, idle));
            if (timer.ElapsedMilliseconds > 8) return $"Production scan exceeded its time budget. Retry {PreviewKey}.";
        }
        if (fleet.Count == 0) return "No reachable production blocks on this grid.";
        var goals = new Dictionary<string, Target>();
        foreach (var (name, amount) in targets)
        {
            string? id = Guid.TryParse(name, out var guid) ? guid.ToString("D") : null;
            if (id == null)
            {
                var matches = labels.Where(p => p.Value.Equals(name, StringComparison.OrdinalIgnoreCase))
                    .Select(p => p.Key).Take(2).ToArray();
                if (matches.Length > 1) return $"Ambiguous item {name}. Use its GUID.";
                id = matches.FirstOrDefault();
            }
            if (id == null || !labels.ContainsKey(id)) continue; // A stock-only target cannot block other jobs.
            if (!goals.TryAdd(id, new(id, amount))) return $"Duplicate target for {name}.";
        }
        if(goals.Count==0)return "No matching outputs. Check target spelling and connected machines.";
        var plan = ProductionPlanner.Plan(stock, goals.Values, recipes.Values, fleet, queue, maxRuns: 1);
        if (plan.Suggestions.Count == 0)
        {
            if (plan.Shortages.FirstOrDefault() is { } gap)
            {
                var recipe=recipes.Values.FirstOrDefault(r=>r.Outputs.ContainsKey(gap.Item));
                if(recipe!=null){
                    foreach(var (part,units) in recipe.Inputs){
                        var missing=units-stock.GetValueOrDefault(part);
                        if(missing>0)return $"Need {missing:0.##} {inputNames[part]} for {labels[gap.Item]}.";
                    }
                }
                return $"{labels[gap.Item]} short {gap.Amount:0.##}. Check machine inputs, queue and output space.";
            }
            return $"Targets covered by stock and {queue.Count} active or pending batches.";
        }
        var job = plan.Suggestions.Single();
        var selected = machines[job.Machine];
        var recipeDef = native[job.Recipe];
        decimal have = stock.GetValueOrDefault(job.Item);
        decimal wanted = goals[job.Item].Wanted;
        decimal amountOut = recipes[job.Recipe].Outputs[job.Item];
        decimal incoming = plan.Projected[job.Item] - have - amountOut;
        string label = labels[job.Item];
        if (!automatic && confirm == null)
        {
            pending = new(new(selected), job, wanted, have, incoming, Environment.TickCount64 + 30000);
            return $"{label} {have:0.##}/{wanted:0.##}, queue net {incoming:0.##}. Queue batch adds {amountOut:0.##}.";
        }
        if (confirm != null && (confirm.Job != job || !confirm.Converter.TryGetTarget(out var original) ||
            original != selected || confirm.Wanted != wanted || confirm.OnHand != have || confirm.Incoming != incoming))
            return $"Production changed. Preview again ({PreviewKey}).";
        if (CargoScan.Unavailable(server,scan.Anchor)!=null ||
            !ReferenceEquals(server, Sessions.Server) || server.IsUnloading ||
            !CargoScan.Authorized(server, grid) || !CargoScan.Valid(server, selected.Entity.TryGet<CubeBlockComponent>()) ||
            !Ready(selected, recipeDef, recipes[job.Recipe]) || selected.Crafting ||
            selected.Entity.Data.TryGet<ItemConverterComponent.ConversionQueueItem>(out _) ||
            !selected.Entity.Data.TryGet<ItemConverterComponent.ConversionQueueData>(out var currentQueue) ||
            currentQueue.ConversionQueue.Count != 0)
            return "Production settings, owner or machine changed. No job queued.";
        return selected.TryEnqueueRecipe(recipeDef, 1) ? $"Queued one run for {amountOut:0.##} {label}."
            : "Converter declined the recipe. Nothing queued.";
    }

    // Require preloaded inputs. Cargo totals alone cannot establish a valid
    // conveyor route to a specific machine, especially across one-way sorters.
    private static bool Ready(ItemConverterComponent converter, ItemRecipeDefinition recipe, Recipe amounts)
    {
        foreach (var input in recipe.Inputs)
            if ((decimal)converter.InputInventory.CountItem(input.Item) < amounts.Inputs[input.Item.Guid.ToString("D")])
                return false;
        var output = converter.OutputInventory;
        var mass = output.Mass;
        decimal room = (decimal)mass.Max - (decimal)mass.Current;
        int slots = output.Definition.MaxStacks is int limit ? limit - output.Items.Length : int.MaxValue;
        foreach (var product in recipe.Outputs)
        {
            if (!product.Item.CanFitInventoryFilter(output)) return false;
            decimal count = (decimal)(product.Amount * converter.Definition.EfficiencyMultiplier);
            room -= (decimal)product.Item.MassPerUnit * count;
            if (!product.Item.IsStackable) slots -= (int)decimal.Ceiling(count);
            else if (!output.HasItem(product.Item)) slots--;
        }
        return room >= 0 && slots >= 0;
    }
}
