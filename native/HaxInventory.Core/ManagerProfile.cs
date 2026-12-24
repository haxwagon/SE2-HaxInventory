using System.Globalization;

namespace HaxInventory.Core;

// Copy on edit. Scans and UI snapshots retain their exact prior settings.
public static class ManagerProfile
{
    static InventorySettings Copy(InventorySettings source, bool? auto=null,bool? assign=null,bool? pull=null,bool? push=null)=>new(){
        AutoPull=pull??source.AutoPull, AutoPush=push??source.AutoPush,
        AutoAssign=assign??source.AutoAssign,
        AutoCraft=auto??source.AutoCraft,
        Containers=new(source.Containers),
        Tasks=new(source.Tasks), ServiceFuel=source.ServiceFuel,FeedRefineries=source.FeedRefineries,
        LiveLcd=source.LiveLcd,Docks=new(source.Docks),Targets=new(source.Targets)
    };

    public static InventorySettings Crafting(InventorySettings source,bool enabled)=>Copy(source,enabled);

    public static InventorySettings Tag(InventorySettings source,string id,string text)
    {
        var tags=text.Trim();
        if(string.IsNullOrWhiteSpace(id) || tags.Length>2048 || Policy.Parse(tags).Invalid)
            throw new InvalidDataException("Check the container tags and quantities.");
        var changed=Copy(source);
        if(tags.Length==0)changed.Containers.Remove(id);
        else changed.Containers[id]=tags;
        if(changed.Containers.Count>128)throw new InvalidDataException("Limit 128 container rules.");
        return changed;
    }

    public static bool Switch(bool current,string value)=>value switch{
        "on"=>true,"off"=>false,""=>!current,
        _=>throw new InvalidDataException("Choose On or Off.")
    };
    public static InventorySettings Edit(InventorySettings source,string key,string value)
    {
        if(key=="AutoAssign")return Copy(source,assign:Switch(source.AutoAssign,value));
        if(key=="AutoPull")return Copy(source,pull:Switch(source.AutoPull,value));
        if(key=="AutoPush")return Copy(source,push:Switch(source.AutoPush,value));
        var changed=Copy(source);
        switch(key){
            case "Task":
                string task=value.Trim();
                if(task.Length is 0 or >60 || task.Any(char.IsControl) || changed.Tasks.Count>=16 ||
                    changed.Tasks.Contains(task))throw new InvalidDataException("Use a unique task of 1–60 characters. Limit 16.");
                changed.Tasks.Add(task);break;
            case "Done":changed.Tasks.Remove(value);break;
            case "Fuel":changed.ServiceFuel=Switch(source.ServiceFuel,value);break;
            case "Refinery":changed.FeedRefineries=Switch(source.FeedRefineries,value);break;
            case "LCD":changed.LiveLcd=Switch(source.LiveLcd,value);break;
            default:throw new InvalidDataException("Unknown manager option.");
        }
        return changed;
    }
    public static InventorySettings Dock(InventorySettings source,string dock,string mode)
    {
        var changed=Copy(source);
        if(mode=="Off")changed.Docks.Remove(dock);
        else if(mode is "Load" or "Unload")changed.Docks[dock]=mode;
        else throw new InvalidDataException("Unknown dock direction.");
        if(changed.Docks.Count>32)throw new InvalidDataException("Limit 32 configured docks.");
        return changed;
    }

    public static InventorySettings Target(InventorySettings source,string label,string text)
    {
        var key=label.Trim();
        if(key.Length==0 || key.Length>256 || !decimal.TryParse(text.Trim(),NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,out var amount) || amount<0 || amount>1_000_000_000)
            throw new InvalidDataException("Enter an item and a quantity between 0 and 1,000,000,000.");
        var changed=Copy(source);
        var prior=changed.Targets.Keys.FirstOrDefault(k=>k.Equals(key,StringComparison.OrdinalIgnoreCase));
        if(prior!=null)changed.Targets.Remove(prior);
        if(amount>0)changed.Targets[key]=amount;
        if(changed.Targets.Count>64)throw new InvalidDataException("Remove a target before adding another. Limit 64.");
        return changed;
    }
}
