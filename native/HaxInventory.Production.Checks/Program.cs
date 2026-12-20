using HaxInventory.Production;

int passed = 0;
void Check(bool ok, string description)
{
    if (!ok) throw new InvalidOperationException(description);
    Console.WriteLine($"PASS {description}");
    passed++;
}

static Dictionary<string, decimal> Units(string item, decimal amount) => new() { [item] = amount };
var plate = new Recipe("press", Units("iron", 2m), Units("plate", 3m));
var gear = new Recipe("cut", Units("iron", 1m), Units("gear", 1m));
var refine = new Recipe("smelt", Units("ore", 2.5m), new Dictionary<string,decimal>
    { ["iron"] = 1.5m, ["nickel"] = .5m });
Recipe[] recipes = [plate, gear, refine];
var assembler = new Machine("A", new HashSet<string> { "press", "cut" }, 2);
var refinery = new Machine("R", new HashSet<string> { "smelt" }, 2);
Machine[] machines = [assembler with { Id = "B" }, assembler, refinery];
var stock = new Dictionary<string,decimal> { ["iron"] = 10, ["ore"] = 10 };
ProductionPlan Plan(Target[] targets, Queued[]? queue = null, int limit = int.MaxValue) =>
    ProductionPlanner.Plan(stock, targets, recipes, machines, queue ?? [], limit);

var split = Plan([new("plate", 13)]);
Check(split.Suggestions.SequenceEqual([new Suggestion("A","press",3,"plate"), new("B","press",2,"plate")])
    && split.Projected["plate"] == 15 && split.Projected["iron"] == 0, "Round up yields and split deterministically");
Check(Plan([new("plate",13)], [new("A","press",3,true), new("B","press",2)]).Suggestions.Count == 0,
    "No duplicate orders over active and pending jobs");
Check(Plan([new("plate",9)], [new("A","cut",8)]).Suggestions.Single().Runs == 1,
    "Reserve existing job inputs");
var backlog = ProductionPlanner.Plan(Units("ore",10), [new("iron",2)], recipes,machines,
    [new("A","press",2,true)]);
Check(backlog.Suggestions.Single().Runs == 4 && backlog.Projected["iron"] == 2,
    "Cover unfunded queued inputs before replenishing stock");
Check(Plan([new("iron",0)],[new("A","press",6)]).Suggestions.Count == 0,
    "Zero targets never initiate production");
var ore = Plan([new("iron",16), new("nickel",2), new("gear",11)]);
Check(ore.Suggestions.Single() == new Suggestion("R","smelt",4,"nickel") &&
    ore.Projected["iron"] == 16 && ore.Projected["nickel"] == 2 && ore.Projected["ore"] == 0,
    "Multi-output fractional refinery recipe accounts for all co-products");
Check(ore.Shortages.Single().Item == "gear", "Protect stock targets from competing work");
var staged = ProductionPlanner.Plan(Units("ore",10), [new("plate",3),new("iron",3)],
    recipes,machines,[]);
Check(staged.Suggestions.Single().Recipe == "smelt", "No spending unproduced output");
var ordered = Plan([new("gear",10),new("plate",12,Priority:1)]);
Check(ordered.Suggestions[0].Item == "plate" && ordered.Shortages.Single().Amount == 8,
    "Explicit priority and no double allocation");
Check(Plan([new("gear",4),new("plate",12)], limit:1).Suggestions.Single().Runs == 1,
    "Bounded single run");
var one = new Target[] { new("plate",3) };
var first = Plan(one, limit:1).Suggestions.Single();
var repeat = new Queued(first.Machine, first.Recipe, first.Runs);
Check(Plan(one, [repeat], 1).Suggestions.Count == 0 &&
    Plan(one, [repeat with { Active=true }], 1).Suggestions.Count == 0 &&
    ProductionPlanner.Plan(Units("plate",3), one, recipes, machines, [], 1).Suggestions.Count == 0,
    "Periodic scans do not repeat a pending, active or completed target on a second assembler");
Check(Plan([new("nickel", .5m)], [new("R", "smelt",1,true)], 1).Suggestions.Count == 0,
    "Active refinery co-products cover fractional targets");
Check(Plan([new("iron",12,MarginPercent:20)]).Suggestions.Count == 0, "Margin suppresses small top-ups");
Check(Plan([new("iron",5)]).Suggestions.Count == 0, "Surplus never triggers destructive work");
Check(Plan([new("unknown",1), new("plate",1)]).Suggestions.Single().Item == "plate",
    "Missing recipe does not block other targets");
var full = ProductionPlanner.Plan(stock,[new("gear",2)],recipes,
    [assembler with {MaxQueueSize=1},assembler with {Id="B",Enabled=false}],[new("A","press",1)]);
Check(full.Suggestions.Count == 0 && full.Shortages.Single().Reason == "No available queue",
    "Skip full and excluded queues");
var active = ProductionPlanner.Plan(stock,[new("gear",2)],recipes,
    [assembler with {MaxQueueSize=1}],[new("A","press",1,true)]);
Check(active.Suggestions.Single().Runs == 2, "Active job occupies no pending slot");
Check(stock["iron"] == 10 && stock["ore"] == 10, "Input snapshot unchanged");
try
{
    Plan([new("gear",2)], [new("A","unknown",1)]);
    throw new InvalidOperationException("Accepted unknown queue recipe");
}
catch (ArgumentException) { Check(true, "Reject unaccountable queue"); }
Console.WriteLine($"{passed} production checks passed.");
