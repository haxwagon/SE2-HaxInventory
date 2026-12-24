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

    Control CreateGroup(){
        var members=selected!.Select(b=>new Selection(b.Model.EntityId)).ToArray();
        selection=members[0];
        foreach(var m in members)m.Members=members;
        var body=new StackPanel{Spacing=6};
        var info=Label("");
        body.Children.Add(Label($"Inventory managers · {members.Length}",19));
        body.Children.Add(info);
        var refresh=new List<Action>();
        void Send(Order order,string key="",bool? desired=null,Func<Status,bool>? value=null){
            if(!Matches()||bound==null||bound!=Hooks.Current||Volatile.Read(ref bound.Active)!=members[0])return;
            foreach(var m in members){
                if(m.Message is not {Ready:true} v || order!=Order.Enable&&(!v.Enabled||!v.Running) || value!=null&&value(v)==desired)continue;
                Interlocked.CompareExchange(ref m.Pending,new Request(order,Environment.TickCount64,v.Revision,key,desired==true?"on":"off"),null);
            }
        }
        void Toggle(string title,Order order,string key,Func<Status,bool> value){
            var choice=new Choice(body,title,["On","Off"],i=>Send(order,key,i==0,value));
            refresh.Add(()=>{
                var states=members.Select(m=>m.Message).OfType<Status>()
                    .Where(s=>s.Ready&&(order==Order.Enable||s.Enabled&&s.Running)).ToArray();
                choice.Row.IsEnabled=states.Length>0;
                choice.Show(Common(states,s=>value(s)?0:1));
            });
        }
        Toggle("Power",Order.Enable,"",v=>v.Enabled);
        body.Children.Add(Label("Each selected conveyor network receives these settings once.",14));
        Toggle("Auto-assign",Order.Edit,"AutoAssign",v=>v.Settings.AutoAssign);
        Toggle("Auto-pull",Order.Edit,"AutoPull",v=>v.Settings.AutoPull);
        Toggle("Auto-push",Order.Edit,"AutoPush",v=>v.Settings.AutoPush);
        Toggle("Auto-craft",Order.AutoCraft,"",v=>v.Settings.AutoCraft);
        Toggle("Fuel",Order.Edit,"Fuel",v=>v.Settings.ServiceFuel);
        Toggle("Feed refineries",Order.Edit,"Refinery",v=>v.Settings.FeedRefineries);
        Toggle("Live LCD",Order.Edit,"LCD",v=>v.Settings.LiveLcd);
        body.Children.Add(Label("Shared stock target · per active network",15));
        var products=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch,PlaceholderText="Select an item"};
        var quantity=new TextBox{Watermark="Quantity",MaxLength=18};
        string[] keys=[];
        var set=Command("Set target",()=>{
            if(!Matches()||bound==null||bound!=Hooks.Current||Volatile.Read(ref bound.Active)!=members[0]||
                (uint)products.SelectedIndex>=keys.Length)return;
            string key=keys[products.SelectedIndex];
            foreach(var m in members){
                if(m.Message is not {Ready:true,Running:true,Enabled:true} v||v.Catalog?.Any(c=>c.Key==key)!=true)continue;
                Interlocked.CompareExchange(ref m.Pending,new Request(Order.Target,Environment.TickCount64,v.Revision,key,quantity.Text??""),null);
            }
        });
        body.Children.Add(products);body.Children.Add(quantity);body.Children.Add(set);
        Status[] last=[];
        products.SelectionChanged+=(_,_)=>Guard(()=>{
            if((uint)products.SelectedIndex>=keys.Length)return;
            string key=keys[products.SelectedIndex];
            var counts=members.Select(m=>m.Message).OfType<Status>().Where(v=>v.Running&&v.Enabled)
                .Select(v=>v.Settings.Targets.TryGetValue(key,out var q)?q.ToString(System.Globalization.CultureInfo.InvariantCulture):"0")
                .Distinct().ToArray();
            quantity.Text=counts.Length==1?counts[0]:"";
            quantity.Watermark=counts.Length>1?"Mixed":"Quantity";
        });
        refresh.Add(()=>{
            var active=members.Select(m=>m.Message).OfType<Status>().Where(v=>v.Enabled&&v.Running).ToArray();
            if(active.Length==0){products.IsEnabled=quantity.IsEnabled=set.IsEnabled=false;last=[];return;}
            products.IsEnabled=quantity.IsEnabled=true;set.IsEnabled=products.SelectedIndex>=0&&!string.IsNullOrWhiteSpace(quantity.Text);
            if(products.IsDropDownOpen||last.Length==active.Length&&active.Select((s,i)=>ReferenceEquals(s.Catalog,last[i].Catalog)).All(x=>x))return;
            last=active;
            var shared=(active[0].Catalog??[]).DistinctBy(c=>c.Key).OrderBy(c=>c.Label).ToArray();
            var intersection=shared.Select(c=>c.Key).ToHashSet();
            foreach(var state in active.Skip(1))intersection.IntersectWith((state.Catalog??[]).Select(c=>c.Key));
            shared=shared.Where(c=>intersection.Contains(c.Key)).ToArray();
            if(keys.SequenceEqual(shared.Select(c=>c.Key)))return;
            products.SelectedIndex=-1;
            keys=shared.Select(c=>c.Key).ToArray();products.ItemsSource=shared.Select(c=>c.Label).ToArray();
        });
        body.Children.Add(Command("Publish LCD",()=>Send(Order.Panel)));
        body.Children.Add(Command("Use suggested bins",()=>Send(Order.Assign)));
        update=()=>{
            info.Text=$"{members.Count(m=>m.Message is {Ready:true,Enabled:true,Running:true})}/{members.Length} running · network settings apply to running managers";
            foreach(var f in refresh)f();
        };
        return body;
    }

    Control Create(EntityId id)
    {
        var item=selection=new Selection(id);
        item.Members=[item];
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
        var switches=new List<(Choice Row,Func<Status,bool> Read)>();
        void Switch(Panel panel,string label,Order order,string key,Func<Status,bool> read){
            var choice=new Choice(panel,label,["On","Off"],i=>{
                if(displayed is {} state&&read(state)!=(i==0))Send(order,key,i==0?"on":"off");
            });
            switches.Add((choice,read));
        }
        Switch(commands,"Power",Order.Enable,"",v=>v.Enabled);
        var scanTime=Note(commands);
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
        Switch(bins,"Auto-assign",Order.Edit,"AutoAssign",v=>v.Settings.AutoAssign);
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
        var toggles=new List<(string Tag,Choice Option)>();
        Choice? priority=null;
        var tags=Input("Optional advanced rules",260,2048);
        var error=Note(editor);error.Foreground=Brush.Parse("#FFB285");
        void Highlight(string text){
            foreach(var (tag,option) in toggles)option.Show(text.Contains("["+tag+"]",StringComparison.OrdinalIgnoreCase)?0:1);
            priority?.Show(text.Contains("[P1]",StringComparison.OrdinalIgnoreCase)?0:
                text.Contains("[P9999]",StringComparison.OrdinalIgnoreCase)?2:
                System.Text.RegularExpressions.Regex.IsMatch(text,@"\[[Pp]\d+\]")?-1:1);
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
        Choice Flag(Panel parent,string tag,string title,bool category=false){
            var option=new Choice(parent,title,["On","Off"],i=>{
                string text=tags.Text??"",token="["+tag+"]";
                if(i==0&&category&&text.Contains('=')){error.Text="Clear the loadout first or use another container.";return;}
                text=text.Replace(token,"",StringComparison.OrdinalIgnoreCase);
                Draft((i==0?text+" "+token:text).Trim());
            });
            toggles.Add((tag,option));
            return option;
        }
        var roles=new StackPanel{Spacing=4};
        editor.Children.Add(roles);
        foreach(string role in StorageGuide.Roles)Flag(roles,role,role=="Any"?"Overflow":role,true);
        var collect=Flag(editor,"Collect","Collect compatible").Row;
        foreach(string flag in new[]{"Locked","Hidden"})Flag(editor,flag,flag);
        Add(Row(editor),"Clear",()=>Draft(""));
        Note(editor,"Locked stops transfers. Hidden excludes stock from totals.");
        priority=new Choice(editor,"Fill priority",["First","Normal","Last"],i=>{
            string tag=i==0?"[P1]":i==2?"[P9999]":"";
            Draft((System.Text.RegularExpressions.Regex.Replace(tags.Text??"",@"\[[Pp]\d+\]","")+" "+tag).Trim());
        });
        var reserves=new StackPanel{Spacing=4};
        editor.Children.Add(reserves);
        Note(reserves,"Item rules",true);
        var tip=Note(reserves);
        var direction=Note(reserves);
        string? reserveItem=null;
        var qty=Input("Amount",112,16);
        var modes=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch};
        var ruleRow=new StackPanel();
        TerminalRow.Add(ruleRow,"Item rule",modes);
        var ruleActions=new WrapPanel();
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
            var allowed=new[]{"Minimum","Keep","Limit","All","Export"}.Where(mode=>mode switch{
                "Minimum" or "All"=>receive,"Keep"=>send&&receive,_=>send
            }).ToArray();
            modes.ItemsSource=allowed;
            var legacy=displayed?.Catalog?.FirstOrDefault(c=>c.Id==key)?.Key;
            var saved=StorageGuide.ReadLoadout(tags.Text??"",key,legacy);
            int index=saved is {} prior?Array.IndexOf(allowed,prior.Mode):-1;
            modes.SelectedIndex=index>=0?index:allowed.Length>0?0:-1;
            qty.Text=saved?.Quantity??"1";
            ruleRow.IsVisible=ruleActions.IsVisible=reserveItem!=null && allowed.Length>0;
            amountRow.IsVisible=reserveItem!=null && (receive || send);
        },c=>selectedBin?.Port is not {} p || p.Accepts(c.Id) || p.Supplies(c.Id));
        amountRow.Children.Add(qty);
        foreach(var preset in new[]{"1","5","10","25","50","100"})Add(amountRow,preset,()=>qty.Text=preset);
        reserves.Children.Add(amountRow);
        reserves.Children.Add(ruleRow);reserves.Children.Add(ruleActions);
        Add(ruleActions,"Set rule",()=>{if(modes.SelectedItem is string mode)ApplyRule(mode);});
        Add(ruleActions,"Remove",()=>ApplyRule("Remove"));
        void ApplyRule(string mode){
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
        }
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
        Switch(production,"Auto-craft",Order.AutoCraft,"",v=>v.Settings.AutoCraft);
        Note(production,"Preload ingredients. Confirm a preview within 30 seconds or enable Auto-craft.");
        Note(services,"Machine supply",true);
        Note(services,"Optional. Feed the emptiest eligible input up to 10% of its mass capacity. Never pull fuel back out. Mark a machine !manual to skip it.");
        Switch(services,"Fuel",Order.Edit,"Fuel",v=>v.Settings.ServiceFuel);
        Switch(services,"Feed refineries",Order.Edit,"Refinery",v=>v.Settings.FeedRefineries);
        Note(services,"Docked transfers",true);
        Note(services,"Push surplus works even when both switches are off. For automatic transfers, enable Auto-push on the sender and Auto-pull on the receiver. Stock targets and protected loadouts stay aboard.");
        Switch(services,"Auto-pull",Order.Edit,"AutoPull",v=>v.Settings.AutoPull);
        Switch(services,"Auto-push",Order.Edit,"AutoPush",v=>v.Settings.AutoPush);
        var docks=new StackPanel{Spacing=3};services.Children.Add(docks);
        Note(services,"Stock screen",true);
        Note(services,"Set one standalone LCD to Text and Image with only [HaxStock] as its text. Live updates run every 10 seconds during sorting. Editing the LCD stops updates.");
        var outputs=Row(services);
        var publish=Add(outputs,"Publish LCD",()=>Send(Order.Panel));
        Switch(services,"Live LCD",Order.Edit,"LCD",v=>v.Settings.LiveLcd);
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
            foreach(var option in switches)option.Row.Show(option.Read(state)?0:1);
            scanTime.Text="Last scan  "+state.LastScan;
            bool ready=state.Enabled && state.Running;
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
            picker.IsEnabled=state.Stores.Count>0;
            editor.IsEnabled=save.IsEnabled=picker.IsEnabled;
            publish.IsEnabled=preview.IsEnabled=ready;
            craft.IsEnabled=ready && state.CanCraft;
            addTask.IsEnabled=tasks.IsEnabled=import.IsEnabled=ready;
            docks.IsEnabled=ready;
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
