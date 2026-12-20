namespace HaxInventory.Core;

// Slot numbers refer to the current simulation tick only.
public readonly record struct StackSlot(Guid Definition,object? Metadata,bool Stackable);

public static class StackSlots
{
    public static (int Source,int Target)? Find(Guid id,int fromCount,Func<int,StackSlot> from,
        int toCount,Func<int,StackSlot> to,bool canAppend)
    {
        int first=-1;
        for(int i=0;i<fromCount;i++){
            var item=from(i);
            if(item.Definition!=id)continue;
            if(first<0)first=i;
            if(!item.Stackable)break;
            for(int j=0;j<toCount;j++)
                if(item==to(j))return (i,j);
        }
        return first>=0 && canAppend?(first,toCount):null;
    }

    public static (int Source,int Target)? Duplicate(string name,int count,Func<int,StackSlot> read)
    {
        if(count<2 || Policy.Parse(name).Locked)return null;
        var first=new Dictionary<StackSlot,int>();
        for(int i=0;i<count;i++){
            var item=read(i);
            if(!item.Stackable)continue;
            if(!first.TryAdd(item,i))return (i,first[item]);
        }
        return null;
    }
}
