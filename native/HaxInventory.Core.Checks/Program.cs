using HaxInventory.Core;

int checks = 0;
void Check(bool pass, string feature)
{
    if (!pass) throw new Exception(feature);
    checks++;
}
StackItem iron(decimal n) => new("Fe", "Iron Ore", "Ore", n, 2, 1, false);
StackItem plate(decimal n) => new("Plate", "Steel Plate", "Component", n, 3, 4);
Store B(string id, string name, params StackItem[] items) => new(id, name, 2000, 2000, items);
bool Open(string from, string to, string id) => from != to;
IReadOnlyList<Move> Sort(params Store[] stores) => Sorter.Plan(stores, Open);
var oldOre=B("Local/6,3,-3","Cargo [Ores]",iron(20));
var mixedOre=B("Local/-4,3,-3","Cargo Container Iron [Ores] [Ingots]");
Check(Sort(oldOre,mixedOre).Single()==new Move(oldOre.Id,mixedOre.Id,"Fe",10,"Balance"),"shared role balances iron across mixed roles");
var firstOre=mixedOre with {Name=mixedOre.Name+" [P1]"};
Check(Sort(oldOre,firstOre).Single()==new Move(oldOre.Id,firstOre.Id,"Fe",20,"Sort Ore"),"First fills before Normal");
Check(!Sort(oldOre,mixedOre with {Name=mixedOre.Name+" [Locked]"}).Any(),"locked bin is not a peer");
Check(Sort(oldOre,mixedOre with {FreeMass=4}).Single().Quantity==2,"balance respects available capacity");
Check(!Sorter.Plan([oldOre,mixedOre],(_,_,_)=>false).Any(),"balance respects disconnected conveyor");
Check(!Sort(oldOre with {Items=[iron(10)]},mixedOre with {Items=[iron(10)]}).Any(),"no balance oscillation");
Check(Sort(B("a","[Components]",plate(9)),B("b","[Components]")).Single().Quantity==4,"automatic odd split");
var offProfile=NetworkProfile.Encode(new(){Tasks=["Keep stock"]},false);
Check(!NetworkProfile.Enabled(offProfile) && NetworkProfile.Decode(offProfile)?.Tasks.Single()=="Keep stock","off survives save and reload");
Check(NetworkProfile.Enabled(null) && NetworkProfile.Enabled(NetworkProfile.Encode(new())),"new and legacy controllers default on");
var shipProfile=ManagerProfile.Target(new(),"Iron Ore","12");
var baseProfile=ManagerProfile.Edit(new(),"AutoPull","");
foreach(var key in new[]{"AutoPull","AutoPush","AutoAssign","Fuel","Refinery","LCD"}){
    var enabled=ManagerProfile.Edit(ManagerProfile.Edit(new(),key,"on"),key,"on");
    var disabled=ManagerProfile.Edit(ManagerProfile.Edit(enabled,key,"off"),key,"off");
    bool Read(InventorySettings s)=>key switch{
        "AutoPull"=>s.AutoPull,"AutoPush"=>s.AutoPush,"AutoAssign"=>s.AutoAssign,
        "Fuel"=>s.ServiceFuel,"Refinery"=>s.FeedRefineries,_=>s.LiveLcd
    };
    Check(Read(enabled)&&!Read(disabled),"absolute batch choice "+key);
}
var autoShip=ManagerProfile.Edit(shipProfile,"AutoPush","");
var accepting=B("Dock/warehouse","Base [Ores]");
Move? Push(InventorySettings ship,InventorySettings station,bool manual,Store[] cargo,Store? to=null)=>
    DockExchange.Next(cargo,ship,[to??accepting],station,manual,Open);
Check(Push(shipProfile,baseProfile,false,[oldOre])==null,"receiver cannot initiate unapproved transfer");
Check(Push(shipProfile,baseProfile,true,[oldOre])?.Quantity==8,"manual push leaves ship target");
Check(Push(autoShip,baseProfile,false,[oldOre])?.Quantity==8,"automatic push to receiving base");
Check(Push(autoShip,new(),true,[oldOre])?.Quantity==8,"manual push to a receiver with Auto-pull off");
Check(Push(shipProfile,new(),true,[oldOre])?.Quantity==8,"both switches off still allows manual surplus");
Check(Push(shipProfile,new(),false,[oldOre])==null,"both switches off prevents automatic export");
Check(Push(shipProfile,new(),true,[oldOre],accepting with{Name="[Ores] [Locked]"})==null,"manual push respects receiver locks");
Check(DockExchange.Next([oldOre],shipProfile,[accepting],new(),true,(_,_,_)=>false)==null,"manual push requires a live route");
Check(Push(autoShip,new(),false,[oldOre])==null,"automatic push requires receiving consent");
Check(Push(autoShip,baseProfile,false,[B("x","",iron(11))])==null,"no export below floor");
Check(Push(autoShip,baseProfile,false,[B("x","",iron(8)),B("y","",iron(9))])?.Quantity==5,"shared target across ship bins");
Check(Push(autoShip,baseProfile,false,[B("x","[Fe=15M]",iron(20))])?.Quantity==5,"higher loadout reserve wins");
Check(Push(autoShip,baseProfile,false,[B("x","[Fe=5]",iron(5)),B("y","",iron(15))])?.Quantity==8,"protected stock counts once");
Check(Push(autoShip,baseProfile,false,[oldOre with{Name="[Locked]"}])==null,"locked stock is protected");
Check(Push(autoShip,baseProfile,false,[oldOre],accepting with{Name="[Ores] [Locked]"})==null,"locked receiver is protected");
Check(Push(autoShip,baseProfile,false,[oldOre],accepting with{FreeMass=3})?.Quantity==1.5m,"respect available capacity");
Check(DockExchange.Next([oldOre],autoShip,[accepting],baseProfile,false,(_,_,_)=>false)==null,"broken route blocks export");
var bothWays=new InventorySettings{AutoPull=true,AutoPush=true};
Check(!DockExchange.Allowed(bothWays,bothWays,false) && DockExchange.Allowed(bothWays,bothWays,true),"avoid automatic bounce");
Check(NetworkProfile.Decode(NetworkProfile.Encode(bothWays)) is {AutoPull:true,AutoPush:true},"dock policies persist");
var sampleId=Guid.NewGuid();
var samples=new[]{new StackSlot(sampleId,null,true),new StackSlot(sampleId,"custom",true),new StackSlot(sampleId,"custom",true)};
Check(StackSlots.Find(sampleId,2,i=>samples[i],1,_=>samples[2],false)==(1,0),"compatible incoming stack fits with no new slots");
Check(StackSlots.Find(sampleId,1,i=>samples[i],1,_=>samples[2],false)==null,"no room with incompatible metadata");
Check(StackSlots.Find(sampleId,1,i=>samples[i],1,_=>samples[2],true)==(0,1),"append a different metadata variant");
Check(StackSlots.Duplicate("Ore",3,i=>samples[i])==(2,1),"combine only matching later slot into earlier slot");
Check(StackSlots.Duplicate("[Locked]",3,i=>samples[i])==null,"no internal changes to locked bins");
Check(StackSlots.Duplicate("Tools",2,_=>new(sampleId,null,false))==null,"nonstackable tools remain separate");
var options=ItemChoice.Build([new("Iron Ore","Ore","i1"),new("Iron Ingot","Ingot","i2"),
    new("Fuel","Consumable","i3"),new("Fuel","Consumable","i4")]);
Check(ItemChoice.Find(options,"iron","Ore").Single().Key=="Iron Ore","category and name filter");
Check(ItemChoice.Find(options,"ore iron","All").Single().Id=="i1","search in any word order");
Check(ItemChoice.Find(options,"unknown","All").Length==0,"search text cannot create a rule");
Check(ItemChoice.Find(options,"fuel","All").Select(c=>c.Key).SequenceEqual(["i3","i4"]),"disambiguate duplicate item names");
StockLevel[] sampleLevels=[new("Iron",1,10),new("Plate",5,10),new("Wire",10,10)];
Check(sampleLevels.Select(l=>l.Color).SequenceEqual([Ink.Red,Ink.Amber,Ink.Green]),"stock severity scale");
var pixels=new List<PanelRect>();
foreach(bool wide in new[]{false,true})
foreach(decimal fill in new[]{0m,.32m,.99m,1m,1.3m})
foreach(long tick in new long[]{9000,9300,9899,12000}){
    PanelLayout.Paint(pixels,wide,tick,new(false,true,9000,fill,new string('W',110),sampleLevels,["A","B","C"],9000,"11:23:45"));
    Check(pixels.Count>0 && pixels.All(r=>r.Left<r.Right && r.Bottom<r.Top &&
        r.Left>=-.625f && r.Right<=.875f && r.Bottom>=-.375f && r.Top<=.625f),"finite screen rectangles");
    if(!wide){Check(pixels.Count==4,"small manager has four LEDs");continue;}
    // The display faces -Z, so the right-hand column has smaller local X.
    Check(pixels.Any(r=>r.Color==Ink.White && r.Right<.125f && r.Top>.27f && r.Top<.34f),"last scan time drawn");
    Check(pixels.Any(r=>r.Color==(fill>=.95m?Ink.Red:fill>=.8m?Ink.Amber:Ink.Green) && r.Right<.125f && r.Top>.39f),"capacity status");
    var gauge=pixels.Where(r=>Math.Abs(r.Top-.371f)<.00001f).OrderBy(r=>r.Left).ToArray();
    Check(gauge.Length>0 && Math.Abs(gauge.Sum(r=>r.Right-r.Left)-1.13f)<.00001f &&
        gauge.Zip(gauge.Skip(1)).All(p=>p.First.Right<=p.Second.Left),"progress bar covers one layer without overlapping faces");
}
var a = B("a","Intake", iron(40), plate(13));
var b = B("b","Components");
var c = B("c","Ores");
var sorted = Sort(a,b,c);
Check(sorted.Count == 2 && sorted[0] == new Move("a","c","Fe",40,"Sort Ore") &&
    sorted[1].Quantity == 13 && sorted[1].To == "b","category routing");
Check(Sort(c,b,a).SequenceEqual(sorted),"input order independence");
Check(Sorter.Plan([a,b,c], Open,1).Count == 1,"bounded actions");
Check(!Sorter.Plan([a,b,c],(_,_,_)=>false).Any(),"disconnected");
Check(Sorter.Plan([a,b,c],(s,d,i)=>i=="Plate").Single().To=="b","item filter");
Check(Sort(a,c with { FreeMass = 5 }).Single().Quantity == 2.5m,"fractional mass");
Check(Sort(a,b with { FreeVolume = 9 }).Single().Quantity == 2,"integral volume");
Check(!Sort(a,b with { FreeVolume = 3 }).Any(),"less than one unit");
Check(!Sort(a,c with { CanReceive = false }).Any(),"read-only destination");
Check(!Sort(a with { CanSend = false },b).Any(),"read-only source");
Check(Sort(a, B("d","[Components] [Ores]")).Count==2,"multi category");
Check(Sort(a, B("d","[Any]")).Count==2,"spill");
Check(Sort(a, B("0","[Any] [P1]"), b).Single(m=>m.ItemId=="Plate").To=="b","typed storage before overflow");
Check(Sort(B("0","[Any]",plate(9)),b).Single().To=="b","recover overflow");
Check(!InventorySettings.Parse("{}").AutoCraft && InventorySettings.Parse("""{"AutoCraft":true}""").AutoCraft,"automatic production opt-in");
Check(Sort(a, b, B("d","Components [P1]")).Single().To=="d","priority");
Check(Sort(B("x","Ores [P2]",iron(3)),B("y","Ores [P1]")).Single().Quantity==3,"promote");
Check(!Sort(B("x","Ores [P1]",iron(3)),B("y","Ores [P2]")).Any(),"no demotion");
Check(Sort(B("x","Ores",iron(3)),c).Single().Quantity==1.5m,"fractional sharing");
foreach (var tag in new[]{"Locked","[No Sorting]","Protected","[P0]","[P13a]","[Iron Ore=-3]","Special","[Iron Ore=2M]"})
    Check(!Sort(B("x",tag,iron(30)),c).Any(),tag);
Check(InventoryReport.Count([a,B("z","Hidden",iron(10))]).Single(s=>s.ItemId=="Fe").Quantity==40,"hide stock");
Check(Sort(a,B("z","Special [Iron Ore=5]")).Single().Quantity==5,"exact quota");
Check(BlockRules.Read("North [Ice=10M]",1,1)=="[Ice=10M]","single inventory name policy");
Check(BlockRules.Read("North [#1 Iron Ore=1M] [#2 Steel Plate=5M]",2,3)=="[Steel Plate=5M]","per-slot name policy");
Check(BlockRules.Read("Ores [Ice=100M] [#2 Locked]",1,3)=="","no implicit multi-port match");
Check(BlockRules.Read("Ores [Ice=100M] [#2 Locked]",2,3)=="[Locked]","port-level lock");
Check(BlockRules.Read("Processing !manual [Ice=1M]",1,1)=="[Locked]","manual policy takes precedence");
Check(BlockRules.Read("Processing [Ice=1M] [Ice=2M]",1,1)=="[Locked]","ambiguous directives protected");
var inbound=new LogisticsPort(new HashSet<string>{"Fe","Plate"},new HashSet<string>(),SingleStack:true);
var outlet=new LogisticsPort(new HashSet<string>(),new HashSet<string>{"Fe"},OpenOutput:true);
var mill=new LogisticsPort(new HashSet<string>{"Fe"},new HashSet<string>{"Plate"});
var pantry=new LogisticsPort(new HashSet<string>{"Fe"},new HashSet<string>{"Fe"},Storage:true);
Check(Sort(a,inbound.Bind(B("z","Special [Iron Ore=5M]"))).Single().Quantity==5,"explicit supply");
Check(!Sort(a,inbound.Bind(B("z","[Ores]"))).Any(),"no automatic dumping");
Check(!Sort(inbound.Bind(a),B("y","[Ores]")).Any(),"never export inputs");
Check(!Sort(a,inbound.Bind(B("z","[Fe=5M]",plate(1)))).Any(),"never replace a full single-stack slot");
Check(!Sort(a,mill.Bind(B("z","[Plate=5M]"))).Any(),"no inbound product");
Check(!Sort(mill.Bind(B("z","",plate(5))),b).Any(),"unconfigured machine protected");
var processing=mill.Bind(B("z","[Fe=5M] [Plate=0L]",iron(2),plate(4)));
var work=Sort(B("stock","",iron(12)),processing,b);
Check(work.Count==2 && work.Any(m=>m.To=="z" && m.Quantity==3) && work.Any(m=>m.From=="z" && m.Quantity==4),"mixed machine supply and export");
Check(!Sort(mill.Bind(B("z","[Fe=0L]",iron(5))),c).Any(),"cannot export ingredients");
var picked=outlet.Bind(B("out","",iron(6)));
Check(Sort(picked,c).Single().Quantity==6 && !Sort(a,outlet.Bind(B("out","[Fe=10M]"))).Any(),"outbound only");
Check(!Sort(outlet.Bind(picked with {Name="[Locked]"}),c).Any(),"locked output");
Check(!Sort(new LogisticsPort(null,null).Bind(a),c).Any(),"unknown equipment protected");
Check(!StorageGuide.Suggestions([a,inbound.Bind(B("unused",""))],new(),Open).Any(),"never auto assign machines");
Check(Push(new(),new(),true,[picked])==null,"no machine exports at dock");
var cold=pantry.Bind(B("cold","[Collect]",iron(7)));
Check(Sort(cold,inbound.Bind(B("feed","[Fe=4M]"))).Single().Quantity==4,"storage supplies finite minimum");
Check(!Sort(cold,pantry.Bind(B("cold2","[Collect]"))).Any(),"no collector ping-pong");
Check(Sort(a,pantry.Bind(B("cold","[Collect]"))).Single().ItemId=="Fe","collect only declared item family");
var choices=ItemChoice.Build([new("Iron Ore","Ore","Fe"),new("Steel Plate","Component","Plate")]);
Check(inbound.Error("[Fe=1M] [Plate=1M]",choices)!=null && inbound.Error("[Fe=0L]",choices)!=null,"slot and direction checks");
Check(inbound.Error("[Fe=1M] [Iron Ore=1M]",choices)!=null,"duplicate item aliases");
Check(!Sort(a,inbound.Bind(B("blocked","[Fe=2M]") with {PolicyIssue="Check directions."})).Any(),"invalid machine policy fails closed");
Check(mill.Error("[Fe=5M] [Plate=0L]",choices)==null && mill.Error("[Plate=1M]",choices)!=null,"mixed validation");
Check(StorageGuide.Loadout("[Fe=5M]","Plate","","Export")=="[Fe=5M] [Plate=0L]","export button");
Check(Sort(a,B("z","Special [Fe=5M]",iron(2))).Single().Quantity==3,"minimum by ID");
Check(Sort(B("a","Special [Fe=5]",iron(10)),c).Single().Quantity==5,"excess");
Check(Sort(B("a","Special [Fe=2L]",iron(9)),c).Single().Quantity==7,"limiter");
Check(!Sort(a,B("z","[Fe=20L]")).Any(),"limiter cannot request");
Check(Sort(a,B("z","[Iron Ore=All]"),c).Single().Quantity==40,"all subtype");
Check(Sort(a,B("z","[Fe=all]"),B("d","[Fe=6]")).First().To=="d","finite loadouts first");
var spread=Sort(a,B("x","Components",plate(40)) with{FreeMass=0},b);
Check(spread.Count==2 && spread.All(m=>m.To=="b") && spread[0].Quantity==13 && spread[1].Quantity==13,"overflow then balance");
Check(Sort(B("a","Intake",plate(2),plate(3)),b).Single().Quantity==5,"aggregate stacks");
Check(Sort(B("a","[Components] [Balance]",plate(9)),B("b","Components Balance")).Single().Quantity==4,"balance odd");
Check(Sort(B("a","Ores Balance",iron(5)),B("b","Ores Balance")).Single().Quantity==2.5m,"balance ore");
Check(!Sort(B("a","Components Balance",plate(5)),B("b","Components Balance",plate(4))).Any(),"balanced");
var cfg=InventorySettings.Parse("""{"Containers":{"Intake":"Ores","a":"[Locked]"},"Targets":{"Plate":20}}""");
Check(cfg.Apply(a).Name=="Intake [Locked]" && cfg.Targets["Plate"]==20,"ID beats name");
foreach(var value in new[]{"null","{\"Targets\":{\"a\":-1}}","{\"Targets\":{},\"Targets\":{}}","{\"Bad\":{}}","{\"Containers\":{\"a\":\"[Fe=abc]\"}}"})
{
    try { InventorySettings.Parse(value); throw new Exception("accepted invalid "+value); }
    catch(InvalidDataException) { checks++; }
}
try { Sort(a,a);throw new Exception("identity conflict"); } catch(ArgumentException){checks++;}
try { Sort(a,B("z","Ore",iron(1) with {UnitMass=2.1m}));throw new Exception("mass conflict"); } catch(ArgumentException){checks++;}

// Replay a range of loadouts, capacities and priorities. A second pass must not churn.
var rng=new Random(48);
for(int i=0;i<200;i++)
{
    var initial=rng.Next(0,90);
    var bins=new[] {B("in","Intake",plate(initial)), B("s","Special [Plate=7]"),
        B("p1","Components [P1]") with { FreeVolume=rng.Next(1,120) },B("p2","Components [P2]")};
    var qty=bins.ToDictionary(x=>x.Id,x=>x.Items.Sum(y=>y.Quantity));
    foreach(var m in Sort(bins))
    {
        qty[m.From]-=m.Quantity; qty[m.To]+=m.Quantity;
        Check(qty[m.From]>=0 && m.Quantity>0,"positive transfers");
    }
    Check(qty.Values.Sum()==initial && qty["s"]==Math.Min(7,initial),"conservation");
    var next=bins.Select(x=>x with{Items=[plate(qty[x.Id])],FreeVolume=x.FreeVolume-4*(qty[x.Id]-x.Items.Sum(y=>y.Quantity))}).ToArray();
    Check(!Sort(next).Any(),"stable");
}
// Two independent managers can import one profile without sharing edits or authorization.
var imported=InventorySettings.Parse("""{"AutoCraft":true,"Containers":{"a":"[Ores]"},"Targets":{"Steel Plate":5}}""");
var port=ManagerProfile.Crafting(imported,false);
var starboard=ManagerProfile.Crafting(imported,false);
var revised=ManagerProfile.Tag(port,"a","[Components] [P1]");
revised=ManagerProfile.Target(revised,"steel plate","2.5");
revised=ManagerProfile.Crafting(revised,true);
Check(!port.AutoCraft && !starboard.AutoCraft && revised.AutoCraft,"distinct auto settings");
Check(port.Apply(a)==starboard.Apply(a) && revised.Apply(a).Name=="Intake [Components] [P1]","manager container override");
Check(port.Targets["Steel Plate"]==5 && revised.Targets.Single().Value==2.5m,"independent targets");
Check(ManagerProfile.Target(revised,"Steel Plate","0").Targets.Count==0,"remove target by name");
Check(ManagerProfile.Tag(revised,"a","   ").Apply(a)==a,"clear tag");
Check(imported.AutoCraft && imported.Containers["a"]=="[Ores]","source profile unchanged");
foreach(var invalid in new Action[]{
    ()=>ManagerProfile.Tag(port,"a","[Steel Plate=bad]"),
    ()=>ManagerProfile.Tag(port,"a","[Ores"),
    ()=>ManagerProfile.Target(port,"","10"),
    ()=>ManagerProfile.Target(port,"Steel Plate","-1"),
    ()=>ManagerProfile.Target(port,"Steel Plate","1000000001"),
    ()=>ManagerProfile.Target(port,"Steel Plate","2,5")
}){
    try { invalid(); throw new Exception("accepted invalid inspector edit"); }
    catch(InvalidDataException){checks++;}
}
var full=new InventorySettings();
for(int i=0;i<64;i++)full=ManagerProfile.Target(full,"Item"+i,"1");
try{ManagerProfile.Target(full,"Overflow","1");throw new Exception("accepted excess targets");}
catch(InvalidDataException){checks++;}
var fuel=new StackItem("jet","Jetpack Fuel Tank","Consumable",12,1,1);
var supply=B("supply","Cargo",fuel);
var spare=B("spare","Cargo");
var protectedBin=B("protected","Locked");
var suggested=StorageGuide.Suggestions([supply,protectedBin,spare,B("manager","") with{IsManager=true},
    B("full","") with{FreeMass=0}],new(),Open);
Check(suggested.Count==1 && suggested["spare"]=="[Consumables]","guide offers empty ordinary bins only");
Check(StorageGuide.Suggestions([supply,spare],new(),(_,_,_)=>false).Count==0,"no disconnected offers");
var goal=ManagerProfile.Target(new(),"Jetpack Fuel Tank","20");
foreach(string rule in new[]{"Minimum","Keep","All","Limit","Export"}){
    var tags=StorageGuide.Loadout("","Fe","4",rule);
    Check(StorageGuide.ReadLoadout(tags,"Iron","Fe")?.Mode==rule,"show saved item rule "+rule);
}
var keep=StorageGuide.Loadout("","Jetpack Fuel Tank","5","Keep");
Check(Sort(supply,B("reserve",keep)).Single().Quantity==5,"exact consumable loadout");
Check(Sort(B("s",keep,fuel),B("overflow","[Consumables]")).Single().Quantity==7,"excess consumables");
var min=StorageGuide.Loadout(keep,"Jetpack Fuel Tank","6","Minimum");
Check(!Sort(B("s",min,fuel),B("overflow","[Consumables]")).Any(),"minimum protects excess");
Check(Sort(supply,B("reserve",min)).Single().Quantity==6,"fill minimum");
Check(Sort(B("s",StorageGuide.Loadout(min,"Jetpack Fuel Tank","4","Limit"),fuel),B("o","[Consumables]")).Single().Quantity==8,"limit");
Check(Sort(B("s","[Consumables] [Balance]",fuel),B("o","[Consumables]")).Single().Quantity==6,"mixed legacy and automatic balancing");
Check(Sort(B("s","[Consumables] [Balance]",fuel),B("o","[Consumables] [Balance]")).Single().Quantity==6,"split consumables");
Check(NetworkProfile.Shortages(goal,[supply,B("h","Hidden",fuel)]).Single().Contains("12/20"),"stock shortage");
Check(NetworkProfile.Shortages(goal,[supply,B("t","",fuel)]).Length==0,"quota met");
Check(ManagerProfile.Target(goal,"jetpack fuel tank","0").Targets.Count==0 && goal.Targets.Count==1,"remove by name safely");
var profile=ManagerProfile.Edit(ManagerProfile.Dock(ManagerProfile.Tag(goal,"spare",min),"port","Load"),"Task","Refuel tug");
var payload="Manager"+NetworkProfile.Encode(profile);
var loaded=NetworkProfile.Decode(payload)!;
Check(loaded.Containers["spare"]==min && loaded.Docks["port"]=="Load" && loaded.Tasks.Single()=="Refuel tug" &&
    loaded.Targets["Jetpack Fuel Tank"]==20 && !loaded.AutoCraft && NetworkProfile.Strip(payload)=="Manager","saved profile");
Check(NetworkProfile.Decode(payload+"?")==null && NetworkProfile.Decode("untouched")==null,"reject damaged data");
var refinery=B("refinery","[Ores]") with {Capacity=100,FreeMass=100};
Check(StorageGuide.Supply([B("ore","[Ores]",iron(10))],[refinery with {Id="half",FreeMass=95},refinery],Open)
    is {To:"refinery",Quantity:5},"supply least full from sorted stock");
Check(StorageGuide.Supply([B("ore","[Fe=5]",iron(10)),B("b","Locked",iron(5)),B("Dock/c","",iron(8))],
    [refinery],Open)==null,"exclude reserves, locked and visiting cargo");
var watch=ManagerProfile.Tag(new(),"offline","[Locked]");
var unassigned=StorageGuide.Reconcile(watch,[supply,protectedBin],Open);
Check(unassigned==watch,"watch with no room");
var expanded=StorageGuide.Reconcile(unassigned,[supply,protectedBin,spare],Open);
Check(expanded.Containers["spare"]=="[Consumables]" && expanded.Containers["offline"]=="[Locked]","new cargo gets role, retain disconnected rules");
Check(Sort(supply,expanded.Apply(spare)).Single().Quantity==12,"next cycle uses assigned route");
Check(StorageGuide.Reconcile(expanded,[supply],Open)==expanded,"removed bin keeps its rule");
Check(StorageGuide.Reconcile(expanded,[supply,expanded.Apply(spare)],Open)==expanded,"reconnect stable");
var manual=ManagerProfile.Edit(watch,"AutoAssign","");
Check(!NetworkProfile.Decode(NetworkProfile.Encode(manual))!.AutoAssign &&
    StorageGuide.Reconcile(manual,[supply,spare],Open)==manual,"manual-only mode persists");
Check(StorageGuide.Reconcile(watch,[supply,spare with{Id="Dock/visiting"}],Open)==watch,"no remote auto assignment");
Check(StorageGuide.Reconcile(watch,[supply,spare],(_,_,_)=>false)==watch,"closed route skipped");
var merged=StorageGuide.Join(watch,[B("Local/0","Reserve"),B("Local/1","Overflow")],
    [ManagerProfile.Tag(ManagerProfile.Tag(new(),"Local/0",min),"Local/1","[Ores]"),ManagerProfile.Tag(new(),"Local/1","[Components]")]);
Check(merged.Containers["Local/0"]==min && merged.Containers["Local/1"]=="[Locked]","merged networks preserve reserves and protect conflicting roles");
var profilePath=Path.Combine(AppContext.BaseDirectory,"test-profile","HaxInventory");
Directory.CreateDirectory(profilePath);
File.WriteAllText(Path.Combine(profilePath,"HaxInventory.json"),"{}");
Check(Rules.ReadProfile(profilePath).Targets.Count==0,"import from the chosen profile");
var previous=Rules.QueueReport(profilePath,[a], [], new());
var final=Rules.QueueReport(profilePath,[a,b,c,B("z","</script><script>bad</script>")], sorted, new());
await Task.WhenAll(previous,final);
Check(Rules.TakeReportError() == null, "write reports");
var page = File.ReadAllText(Path.Combine(profilePath, "HaxInventory-report.html"));
Check(!page.Contains("<script>bad") && !page.Contains("id=\"snapshot\">null"), "safe report data");
Console.WriteLine($"{checks} inventory checks passed");
