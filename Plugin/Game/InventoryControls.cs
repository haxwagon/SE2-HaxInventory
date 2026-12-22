using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using HaxInventory.Core;
using Keen.VRage.Multiplayer.SecureIds;

namespace HaxInventory.Game;

internal sealed partial class BlockSection
{
    Channel? bound;
    Selection? selection;
    Action? update;

    void Disconnect()
    {
        if(bound!=null && selection!=null)Interlocked.CompareExchange(ref bound.Active,null,selection);
        selection=null;
        bound=null;
        update=null;
    }

    void Refresh()
    {
        if(selection is not {} item)return;
        if(Hooks.Current!=bound){
            if(bound!=null){ Clear();return; }
            bound=Hooks.Current;
        }
        if(bound!=null){
            Interlocked.Exchange(ref item.Seen,Environment.TickCount64);
            Interlocked.Exchange(ref bound.Active,item);
        }
        update?.Invoke();
    }

    static void ImportProfile(Selection item,long revision)
    {
        try{
            InventorySettings? profile=null;
            string error="";
            try{profile=Rules.ReadProfile(SE2Core.Log.Folder);}
            catch(Exception e){error=e.Message;}
            // Detached panels are never read again. The server also verifies
            // the revision before committing this copy of the profile.
            var request=new Request(Order.Import,Environment.TickCount64,revision,Value:error,Profile:profile);
            Interlocked.CompareExchange(ref item.Pending,request,null);
        }
        finally{Volatile.Write(ref item.Importing,0);}
    }

    Control Create(EntityId id)
    {
        var item=selection=new Selection(id);
        var body=new StackPanel{Spacing=6};
        var heading=Label("Inventory manager",19);
        var status=Label("Waiting for the local server…");
        body.Children.Add(heading);
        body.Children.Add(status);
        var commands=new StackPanel{Spacing=6,IsVisible=false};
        body.Children.Add(commands);
        Status? displayed=null;
        void Send(Order action,string key="",string value="")
        {
            if(!Matches() || item!=selection || bound==null || bound!=Hooks.Current ||
                Volatile.Read(ref bound.Active)!=item || displayed is not {Ready:true} view)return;
            if(action==Order.Import){
                if(Interlocked.Exchange(ref item.Importing,1)==0)_=Task.Run(()=>ImportProfile(item,view.Revision));
                return;
            }
            Interlocked.CompareExchange(ref item.Pending,new Request(action,Environment.TickCount64,view.Revision,key,value),null);
        }
        static WrapPanel Row(Panel section)
        {
            var row=new WrapPanel();
            section.Children.Add(row);
            return row;
        }
        static Button Add(WrapPanel row,string name,Action click)
        {
            var b=Command(name,click);
            row.Children.Add(b);
            return b;
        }
        static TextBox Input(string hint,int width,int limit)=>new(){
            Watermark=hint,Width=width,MinHeight=36,MaxLength=limit,
            Margin=new Thickness(0,2,6,2),VerticalContentAlignment=VerticalAlignment.Center,
            Background=Brush.Parse("#142A35"),Foreground=Brush.Parse("#E8F6FF")};
        static TextBlock Note(Panel p,string text="",bool title=false)
        {
            var note=Label(text,title?17:14);
            note.Foreground=Brush.Parse(title?"#73E4D5":"#C2D6E1");
            if(title)note.Margin=new Thickness(0,9,0,0);
            p.Children.Add(note);
            return note;
        }
        static void Mark(Button button,bool active){
            button.Background=Brush.Parse(active?"#12615C":"#223442");
            button.Foreground=Brush.Parse(active?"#FFFFFF":"#C2D6E1");
        }
        var top=Row(commands);
        var power=Add(top,"On",()=>Send(Order.Enable,value:displayed?.Enabled==true?"off":"on"));
        var scanTime=Note(top);
        scanTime.VerticalAlignment=VerticalAlignment.Center;
        var summary=Note(commands);
        var alert=Note(commands);
        alert.Foreground=Brush.Parse("#FFD27B");
        var nav=Row(commands);
        StackPanel[] pages=[new(),new(),new(),new()];
        string[] titles=["Storage","Targets","Services","Activity"];
        var tabs=new List<Button>();
        void Show(int index){
            for(int i=0;i<pages.Length;i++){
                pages[i].IsVisible=i==index;
                Mark(tabs[i],i==index);
            }
        }
        foreach(var page in pages){
            int idx=tabs.Count;
            page.Spacing=6;
            commands.Children.Add(page);
            tabs.Add(Add(nav,titles[idx],()=>Show(idx)));
        }
        Show(0);
        var bins=pages[0];var production=pages[1];var services=pages[2];var activity=pages[3];
        var automatic=Add(Row(bins),"Auto-assign",()=>Send(Order.Edit,"AutoAssign"));
        var suggested=Note(bins);
        var assign=Add(Row(bins),"Use suggested bins",()=>Send(Order.Assign));
        static StackPanel Section(StackPanel parent,string label){
            var child=new StackPanel{IsVisible=false,Spacing=4};
            Button? toggle=null;
            toggle=Add(Row(parent),"+ "+label,()=>{
                child.IsVisible=!child.IsVisible;
                toggle!.Content=(child.IsVisible?"− ":"+ ")+label;
            });
            parent.Children.Add(child);
            return child;
        }
        string ItemLabel(string key)=>displayed?.Catalog?.FirstOrDefault(c=>c.Id==key || c.Key==key)?.Label??key;
        Action<string> ItemPicker(StackPanel parent,Action<string> select,Func<ItemChoice,bool>? include=null){
            var pane=new StackPanel{IsVisible=false,Spacing=4};
            var open=Add(Row(parent),"Select item",()=>pane.IsVisible=!pane.IsVisible);
            parent.Children.Add(pane);
            var search=Input("Search items",260,100);
            pane.Children.Add(search);
            var filters=Row(pane);
            var list=new StackPanel{Spacing=1};
            pane.Children.Add(list);
            var paging=Row(pane);
            string category="All";
            int offset=0;
            const int size=7;
            var categories=new List<(string Key,Button Button)>();
            void Choose(string key){
                open.Content=key==""?"Select item":ItemLabel(key);
                if(key==""){
                    offset=0;category="All";search.Text="";
                    foreach(var option in categories)Mark(option.Button,option.Key=="All");
                }
                pane.IsVisible=false;
                select(key);
            }
            void RefreshList(){
                if(displayed?.Catalog is not {} catalog)return;
                list.Children.Clear();
                paging.Children.Clear();
                var options=include==null?catalog:catalog.Where(include).ToArray();
                foreach(var option in categories)
                    option.Button.IsVisible=option.Key=="All" || options.Any(c=>c.Category==option.Key);
                var results=ItemChoice.Find(options,search.Text,category);
                if(offset>=results.Length)offset=0;
                if(results.Length==0)Note(list,"No matches. Try another category or search.");
                foreach(var result in results.Skip(offset).Take(size)){
                    var choice=Add(Row(list),result.Label,()=>Choose(include==null?result.Key:result.Id));
                    choice.HorizontalContentAlignment=HorizontalAlignment.Left;
                }
                if(results.Length>size){
                    Add(paging,"Previous",()=>{offset-=size;RefreshList();}).IsEnabled=offset>0;
                    Note(paging,$"{offset/size+1} / {(results.Length+size-1)/size}");
                    Add(paging,"Next",()=>{offset+=size;RefreshList();}).IsEnabled=offset+size<results.Length;
                }
            }
            foreach(string key in new[]{"All","Ore","Ingot","Component","Consumable","Tool","Ammo","Bottle","Other"}){
                var filter=Add(filters,key,()=>{
                    category=key;offset=0;
                    foreach(var option in categories)Mark(option.Button,option.Key==category);
                    RefreshList();
                });
                categories.Add((key,filter));Mark(filter,key==category);
            }
            search.TextChanged+=(_,_)=>{offset=0;RefreshList();};
            pane.PropertyChanged+=(_,e)=>{if(e.Property==Control.IsVisibleProperty && pane.IsVisible)RefreshList();};
            return Choose;
        }
        var choose=Note(bins,"Waiting for connected storage…",true);
        var picker=Row(bins);
        int index=0;
        string? currentId=null;
        Store? selectedBin=null;
        var browser=new StackPanel{Spacing=3,IsVisible=false};
        bins.Children.Add(browser);
        var findBin=Input("Filter by name or location",275,100);
        browser.Children.Add(findBin);
        var groups=Row(browser);
        var matches=new StackPanel{Spacing=1};
        browser.Children.Add(matches);
        var more=Row(browser);
        int pageOffset=0;
        string group="All";
        var info=Note(bins);
        var editor=new StackPanel{Spacing=5};
        bins.Children.Add(editor);
        var source=Note(editor);
        var restore=Add(Row(editor),"Use block rules",()=>{if(currentId!=null)Send(Order.Tags,currentId,"");});
        var draft=Note(editor);
        var toggles=new List<(string Tag,Button Button)>();
        var ranks=new List<(string Tag,Button Button)>();
        var tags=Input("Optional advanced rules",260,2048);
        var error=Note(editor);error.Foreground=Brush.Parse("#FFB285");
        void Highlight(string text){
            foreach(var (tag,button) in toggles)Mark(button,text.Contains("["+tag+"]",StringComparison.OrdinalIgnoreCase));
            foreach(var (tag,button) in ranks)Mark(button,tag.Length==0?
                !System.Text.RegularExpressions.Regex.IsMatch(text,@"\[[Pp]\d+\]"):text.Contains(tag,StringComparison.OrdinalIgnoreCase));
        }
        string Summary(string text)=>selectedBin?.Port!=null && string.IsNullOrWhiteSpace(text)
            ?selectedBin.Port.OpenOutput?"Matching destinations may collect items.":"Choose an item to add a rule."
            :StorageGuide.Describe(text,ItemLabel);
        void Draft(string text){
            tags.Text=text;Highlight(text);
            draft.Text=Summary(text);
            error.Text="";
        }
        Action<Store>? setup=null;
        void SelectBin(int delta,bool preserve=false){
            if(displayed is not {} state || state.Stores.Count==0){
                choose.Text="Waiting for connected storage…";currentId=null;selectedBin=null;browser.IsVisible=false;info.Text="";Draft("");return;
            }
            int count=state.Stores.Count;
            int saved=state.Stores.ToList().FindIndex(b=>b.Id==currentId);
            index=((saved<0?index:saved)+count+delta)%count;
            var bin=state.Stores[index];
            bool changedBin=bin.Id!=currentId || bin.BlockTags!=selectedBin?.BlockTags;
            selectedBin=bin;
            currentId=bin.Id;
            var name=bin.DisplayName??bin.Name;
            choose.Text=$"{index+1} / {count}    {StorageGuide.Label(bin)}";
            var port=bin.Port;
            info.Text=$"{port?.Role??"Cargo"}   ·   {bin.FreeMass:N1} kg free   ·   {bin.Items.Count} item types"+
                (bin.Items.Count==0?"":"\n"+string.Join("   ·   ",bin.Items.Take(4).Select(i=>$"{i.Name} {i.Quantity:0.##}")))+
                (port?.SingleStack==true && bin.Items.Count>0?"\nSingle slot. Empty it before changing items.":"");
            bool overridden=state.Settings.Containers.ContainsKey(bin.Id);
            restore.IsVisible=port!=null && overridden && bin.BlockTags.Length!=0;
            source.IsVisible=port!=null;
            var origin=bin.BlockTags=="[Locked]"?"Locked by block name":overridden?"Manager override":
                bin.BlockTags.Length>0?"Block name":port?.OpenOutput==true?"Available output":"No rule · protected";
            source.Text=(bin.Slot>0?$"Slot #{bin.Slot}   ·   ":"")+origin+
                (overridden && bin.BlockTags.Length>0?"\nBlock rule   "+StorageGuide.Describe(bin.BlockTags,ItemLabel):"");
            if(bin.PolicyIssue!=null)source.Text+="\nTransfers paused · "+bin.PolicyIssue;
            if(changedBin)setup?.Invoke(bin);
            if(changedBin || !preserve || saved<0)Draft(port!=null?bin.Name:state.Settings.Containers.GetValueOrDefault(bin.Id,state.Settings.Containers.GetValueOrDefault(name,"")));
        }
        void ListBins(){
            if(displayed==null || !browser.IsVisible)return;
            matches.Children.Clear();more.Children.Clear();
            var filtered=displayed.Stores.Where(b=>(group=="All" || (b.Port?.Role??"Cargo")==group) &&
                StorageGuide.Label(b).Contains(findBin.Text??"",StringComparison.OrdinalIgnoreCase))
                .OrderBy(StorageGuide.Label,StringComparer.OrdinalIgnoreCase).ToArray();
            const int size=7;
            if(pageOffset>=filtered.Length)pageOffset=0;
            foreach(var b in filtered.Skip(pageOffset).Take(size)){
                var button=Add(Row(matches),StorageGuide.Label(b),()=>{
                    if(displayed?.Stores.Any(s=>s.Id==b.Id)!=true){ListBins();return;}
                    browser.IsVisible=false;
                    currentId=null;
                    index=displayed.Stores.ToList().FindIndex(s=>s.Id==b.Id);
                    SelectBin(0);
                });
                button.Content=new TextBlock{Text=StorageGuide.Label(b),MaxWidth=320,TextWrapping=TextWrapping.Wrap};
                Mark(button,b.Id==currentId);
            }
            if(filtered.Length==0)Note(matches,"No connected inventories match.");
            if(filtered.Length>size){
                Add(more,"Back",()=>{pageOffset-=size;ListBins();}).IsEnabled=pageOffset>0;
                Note(more,$"{pageOffset/size+1} / {(filtered.Length+size-1)/size}");
                Add(more,"More",()=>{pageOffset+=size;ListBins();}).IsEnabled=pageOffset+size<filtered.Length;
            }
        }
        foreach(var key in new[]{"All","Cargo","Input","Output","Machine","Storage","Protected"}){
            var option=Add(groups,key,()=>{
                group=key;pageOffset=0;
                foreach(var b in groups.Children.OfType<Button>())Mark(b,b.Content?.ToString()==key);
                ListBins();
            });
            Mark(option,key=="All");
        }
        findBin.TextChanged+=(_,_)=>{pageOffset=0;ListBins();};
        Add(picker,"Find inventory",()=>{browser.IsVisible=!browser.IsVisible;ListBins();});
        Add(picker,"Previous",()=>SelectBin(-1));
        Add(picker,"Next",()=>SelectBin(1));
        var roleHint=Note(editor,"Equal-priority bins share each matching item evenly.");
        void Toggle(string tag){
            var text=tags.Text??"";
            var token="["+tag+"]";
            if(text.Contains(token,StringComparison.OrdinalIgnoreCase))Draft(text.Replace(token,"",StringComparison.OrdinalIgnoreCase).Trim());
            else Draft((text+" "+token).Trim());
        }
        var roles=Row(editor);
        foreach(string role in StorageGuide.Roles)
            toggles.Add((role,Add(roles,role=="Any"?"Overflow":role,()=>{
                if((tags.Text??"").Contains('=')){error.Text="Clear the loadout first or use another container.";return;}
                Toggle(role);
            })));
        var collect=Add(Row(editor),"Collect compatible items",()=>Toggle("Collect"));
        toggles.Add(("Collect",collect));
        var flags=Row(editor);
        foreach(string flag in new[]{"Locked","Hidden"})toggles.Add((flag,Add(flags,flag,()=>Toggle(flag))));
        Add(flags,"Clear",()=>Draft(""));
        Note(editor,"Locked stops transfers. Hidden excludes stock from totals.");
        Note(editor,"Fill priority",true);
        var rank=Row(editor);
        foreach(var pair in new[]{("First","[P1]"),("Normal",""),("Last","[P9999]")})
            ranks.Add((pair.Item2,Add(rank,pair.Item1,()=>Draft((System.Text.RegularExpressions.Regex.Replace(tags.Text??"",@"\[[Pp]\d+\]","")+" "+pair.Item2).Trim()))));
        var reserves=new StackPanel{Spacing=4};
        editor.Children.Add(reserves);
        Note(reserves,"Item rules",true);
        var tip=Note(reserves);
        var direction=Note(reserves);
        string? reserveItem=null;
        var qty=Input("Amount",112,16);
        var modes=new Dictionary<string,Button>();
        var amountRow=new WrapPanel();
        var pickReserve=ItemPicker(reserves,key=>{
            reserveItem=key.Length==0?null:key;
            var port=selectedBin?.Port;
            bool receive=port==null || port.Accepts(key);
            bool send=port==null || port.Supplies(key);
            direction.Text=reserveItem==null?"":(receive,send) switch{
                (true,false)=>"Input · choose an amount and Minimum to refill.",
                (false,true)=>"Output · Export releases all. Limit leaves the amount you choose.",
                _=>"Minimum keeps extras. Keep returns surplus. All gathers leftovers."
            };
            foreach(var (mode,button) in modes){
                button.IsVisible=mode switch{
                    "Minimum" or "All"=>receive,
                    "Export" or "Limit"=>send,
                    "Keep"=>send && receive,
                    _=>true
                };
                button.IsVisible &= reserveItem!=null;
            }
            amountRow.IsVisible=reserveItem!=null && (receive || send);
        },c=>selectedBin?.Port is not {} p || p.Accepts(c.Id) || p.Supplies(c.Id));
        amountRow.Children.Add(qty);
        foreach(var preset in new[]{"1","5","10","25","50","100"})Add(amountRow,preset,()=>qty.Text=preset);
        reserves.Children.Add(amountRow);
        var loadout=Row(reserves);
        foreach(var mode in new[]{"Minimum","Keep","Limit","All","Export","Remove"})
            modes[mode]=Add(loadout,mode,()=>{
                if(reserveItem==null || displayed?.Catalog is not {} catalog){error.Text="Select an item first.";return;}
                var choice=catalog.First(c=>c.Id==reserveItem);
                try{
                    var text=tags.Text??"";
                    // Replace an older display-name rule when moving to a stable item ID.
                    if(choice.Key!=choice.Id)text=StorageGuide.Loadout(text,choice.Key,"","Remove");
                    text=StorageGuide.Loadout(text,reserveItem,qty.Text??"",mode);
                    if(selectedBin?.Port?.Error(text,catalog) is {} issue){error.Text=issue;return;}
                    Draft(text);
                }
                catch(InvalidDataException ex){error.Text=ex.Message;}
            });
        setup=bin=>{
            var port=bin.Port;
            roleHint.IsVisible=roles.IsVisible=port==null;
            collect.IsVisible=port?.CanCollect==true;
            tip.Text=port switch{
                {Inbound:false,Outbound:false}=>"Automatic transfers are disabled for this inventory.",
                {OutputOnly:true,OpenOutput:true}=>"Available to matching destinations. Lock to hold everything here.",
                {OutputOnly:true}=>"Export releases a product to matching destinations. Limit keeps a reserve.",
                {Outbound:false}=>"Minimum tops up this input. All collects every available unit.",
                {CanCollect:true}=>"Collect compatible items stores leftovers here and supplies other minimums.",
                {}=>"Minimum supplies an ingredient. Export releases a product. Other items stay here.",
                _=>"Use a dedicated bin. Minimum tops up. Keep returns extras. Limit sends surplus. All collects leftovers."
            };
            pickReserve("");
            qty.Text="1";
        };
        Note(reserves,"Choose an item, then a rule. Apply rules saves this inventory.");
        var advanced=Section(editor,"Advanced tags");
        advanced.Children.Add(tags);
        Note(advanced,"Cargo accepts [Ores] [P1]. Equipment names can carry [Ice=10M]. Use [#1 Item=1M] for a numbered slot.");
        tags.TextChanged+=(_,_)=>{var text=tags.Text??"";draft.Text=Summary(text);Highlight(text);};
        var save=Add(Row(editor),"Apply rules",()=>{if(currentId!=null)Send(Order.Tags,currentId,tags.Text??"");});
        Mark(save,true);
        Note(production,"Stock to keep on this network",true);
        string? product=null;
        var count=Input("Quantity",126,18);
        Button? target=null;
        var pickTarget=ItemPicker(production,key=>{
            product=key;
            count.Text=displayed?.Settings.Targets.TryGetValue(key,out var q)==true?
                q.ToString(System.Globalization.CultureInfo.InvariantCulture):"";
            target!.IsEnabled=true;
        });
        var form=Row(production);
        form.Children.Add(count);
        target=Add(form,"Set target",()=>{if(product!=null)Send(Order.Target,product,count.Text??"");});
        target.IsEnabled=false;
        var targets=new StackPanel{Spacing=2};
        production.Children.Add(targets);
        Note(production,"Select a target to edit it. Set zero to remove it.");
        var jobs=Row(production);
        var preview=Add(jobs,"Preview production",()=>Send(Order.Production));
        var craft=Add(jobs,"Queue batch",()=>Send(Order.Craft));
        var auto=Add(jobs,"Auto-craft off",()=>Send(Order.AutoCraft));
        Note(production,"Preload ingredients. Confirm a preview within 30 seconds or enable Auto-craft.");
        Note(services,"Machine supply",true);
        Note(services,"Optional. Feed the emptiest eligible input up to 10% of its mass capacity. Never pull fuel back out. Mark a machine !manual to skip it.");
        var devices=Row(services);
        var fuel=Add(devices,"Fuel",()=>Send(Order.Edit,"Fuel"));
        var refinery=Add(devices,"Ore",()=>Send(Order.Edit,"Refinery"));
        Note(services,"Fuel includes ice and reactor fuel. Ore supplies smelters and refineries. Processing still needs an order.");
        Note(services,"Docked cargo",true);
        Note(services,"Push surplus works even when both switches are off. For automatic transfers, enable Auto-push on the sender and Auto-pull on the receiver. Stock targets and protected loadouts stay aboard.");
        var sharing=Row(services);
        var pull=Add(sharing,"Auto-pull",()=>Send(Order.Edit,"AutoPull"));
        var push=Add(sharing,"Auto-push",()=>Send(Order.Edit,"AutoPush"));
        var docks=new StackPanel{Spacing=3};services.Children.Add(docks);
        Note(services,"Stock screen",true);
        Note(services,"Set one standalone LCD to Text and Image with only [HaxStock] as its text. Live updates run every 10 seconds during sorting. Editing the LCD stops updates.");
        var outputs=Row(services);
        var publish=Add(outputs,"Publish LCD",()=>Send(Order.Panel));
        var live=Add(outputs,"Live LCD",()=>Send(Order.Edit,"LCD"));
        Note(services,"Settings save with the manager. Enabled managers resume after loading. Optional profile import replaces settings and switches auto-craft off.");
        Note(services,"Import and reports folder · "+SE2Core.Log.Folder);
        var import=Add(Row(services),"Import HaxInventory.json",()=>Send(Order.Import));

        Note(activity,"Board tasks",true);
        var tasks=new StackPanel{Spacing=2};activity.Children.Add(tasks);
        var newTask=Row(activity);
        var task=Input("Add a task",225,60);newTask.Children.Add(task);
        var addTask=Add(newTask,"Add task",()=>Send(Order.Edit,"Task",task.Text??""));
        Note(activity,"Recent transfers",true);
        var log=Note(activity);
        Note(activity,"Cargo totals",true);
        var stock=Note(activity);

        void RenderSettings(Status state){
            targets.Children.Clear();
            var available=InventoryReport.Count(state.Stock??state.Stores);
            foreach(var (label,amount) in state.Settings.Targets){
                var hits=available.Where(i=>i.Name.Equals(label,StringComparison.OrdinalIgnoreCase) ||
                    i.ItemId.Equals(label,StringComparison.OrdinalIgnoreCase)).ToArray();
                decimal onHand=hits.Length==1?hits[0].Quantity:0;
                var level=state.Stores.Count==0?"Waiting":hits.Length>1?"Ambiguous":onHand<amount?"Low":"Ready";
                var button=Add(Row(targets),$"{ItemLabel(label)}    {onHand:0.##} / {amount:0.##}    {level}",()=>{
                    pickTarget(label);
                });
                button.HorizontalContentAlignment=HorizontalAlignment.Left;
            }
            tasks.Children.Clear();
            foreach(var line in state.Settings.Tasks){
                Note(tasks,line);
                Add(Row(tasks),"Done",()=>Send(Order.Edit,"Done",line));
            }
            docks.Children.Clear();
            Note(docks,state.DockStatus??"Checking connections…");
            foreach(var key in state.Docks??[]){
                Note(docks,key);
                Add(Row(docks),"Push surplus",()=>Send(Order.Push,key));
            }
        }
        update=()=>{
            var state=item.Message;
            if(state==null || ReferenceEquals(state,displayed))return;
            var previous=displayed;
            displayed=state;
            heading.Text=state.Title;
            status.Text=state.Detail;
            status.IsVisible=state.Detail!="Monitoring connected cargo every 2 seconds.";
            commands.IsVisible=state.Ready;
            if(!state.Ready)return;
            power.Content=state.Enabled?"On":"Off";
            Mark(power,state.Enabled);
            scanTime.Text="Last scan  "+state.LastScan;
            bool ready=state.Enabled && state.Scanned;
            nav.IsVisible=summary.IsVisible=alert.IsVisible=ready;
            foreach(var page in pages)page.IsEnabled=ready;
            if(!ready){foreach(var page in pages)page.IsVisible=false;return;}
            if(!pages.Any(p=>p.IsVisible))Show(0);
            var shortage=NetworkProfile.Shortages(state.Settings,state.Stock??state.Stores);
            alert.Text=shortage.Length==1?"1 low stock target":$"{shortage.Length} low stock targets";
            alert.IsVisible=shortage.Length>0;
            summary.Text=$"{state.Stores.Count} stores   ·   {StorageGuide.Fill(state.Stores):P0} full   ·   {state.Stores.Count(b=>b.IsManager)} managers";
            var suggestions=state.Suggestions;
            assign.IsVisible=ready && suggestions?.Count>0;
            suggested.IsVisible=assign.IsVisible;
            suggested.Text=suggestions==null?"":string.Join("\n",suggestions.Select(pair=>
                StorageGuide.Label(state.Stores.Single(s=>s.Id==pair.Key))+" → "+StorageGuide.Describe(pair.Value)));
            automatic.Content=state.Settings.AutoAssign?"Auto-assign on":"Auto-assign off";
            Mark(automatic,state.Settings.AutoAssign);
            picker.IsEnabled=state.Stores.Count>0;
            editor.IsEnabled=save.IsEnabled=picker.IsEnabled;
            publish.IsEnabled=preview.IsEnabled=ready;
            craft.IsEnabled=ready && state.CanCraft;
            addTask.IsEnabled=tasks.IsEnabled=auto.IsEnabled=fuel.IsEnabled=refinery.IsEnabled=live.IsEnabled=import.IsEnabled=ready;
            docks.IsEnabled=ready;
            pull.Content=state.Settings.AutoPull?"Auto-pull on":"Auto-pull off";
            push.Content=state.Settings.AutoPush?"Auto-push on":"Auto-push off";
            auto.Content=state.Settings.AutoCraft?"Auto-craft on":"Auto-craft off";
            fuel.Content=state.Settings.ServiceFuel?"Fuel on":"Fuel off";
            refinery.Content=state.Settings.FeedRefineries?"Ore on":"Ore off";
            live.Content=state.Settings.LiveLcd?"Live LCD on":"Live LCD off";
            if(previous?.Stores!=state.Stores || previous?.Settings!=state.Settings || previous?.Docks!=state.Docks){
                if(previous?.Settings.Tasks.Count<state.Settings.Tasks.Count)task.Text="";
                RenderSettings(state);
            }
            log.Text=state.History?.Length>0?string.Join("\n",state.History):"No stacks moved yet.";
            if(previous?.Stores!=state.Stores || previous?.Settings!=state.Settings){
                var counts=InventoryReport.Count(state.Stock??state.Stores);
                stock.Text=counts.Count==0?"No stock detected.":string.Join("\n",counts.Select(s=>$"{s.Name}    {s.Quantity:0.##}"));
                SelectBin(0,previous?.Settings==state.Settings);
                if(browser.IsVisible && (previous==null || !previous.Stores.Select(s=>s.Id).SequenceEqual(state.Stores.Select(s=>s.Id))))ListBins();

            }
        };
        return body;
    }
}
