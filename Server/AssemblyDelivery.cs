using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;

namespace Quartermaster.Server;

internal sealed class InvalidAssemblyException(string message):Exception(message);
public sealed partial class SptQuartermasterBackend
{
    // Rebuild solely from template slots, not client item IDs or arbitrary
    // item data. Reject invalid or removed slots before any inventory change.
    private List<Item> BuildAssembly(AssemblyPart[] parts)
    {
        if(!SavedAssembly.Valid(parts))throw new InvalidAssemblyException("Invalid saved build.");
        var templates=new List<TemplateItem>();
        var tree=new List<Item>();
        for(int i=0;i<parts.Length;i++)
        {
            var p=parts[i];var tpl=new MongoId(p.Template);
            var (exists,t)=itemHelper.GetItem(tpl);
            if(!exists||t==null||inventoryHelper.BelongsInQuestStash(tpl)||itemHelper.IsOfBaseclass(tpl,BaseClasses.AMMO))
                throw new InvalidAssemblyException("A saved attachment is no longer available.");
            if(i==0)
            {
                if(t.Properties?.Slots?.Any()!=true)throw new InvalidAssemblyException("This item does not support saved attachment slots.");
            }
            else
            {
                var slot=templates[p.Parent].Properties?.Slots?.FirstOrDefault(s=>s.Name==p.Slot);
                if(slot==null||slot.IsPatronSlot||slot.Properties?.Filters?.Any(f=>f.Plate==tpl||f.Filter.Contains(tpl)||f.Filter.Any(allowed=>itemHelper.IsOfBaseclass(tpl,allowed)))!=true)
                    throw new InvalidAssemblyException("A saved part no longer fits its original slot: "+p.Slot+".");
            }
            var item=new Item{Id=new MongoId(),Template=tpl,Upd=itemHelper.GenerateUpdForItem(t)};
            if(i!=0){item.ParentId=tree[p.Parent].Id.ToString();item.SlotId=p.Slot;}
            item.Upd??=new Upd();
            item.Upd.StackObjectsCount=1;
            item.Upd.SpawnedInSession=null;
            tree.Add(item);templates.Add(t);
        }
        return tree;
    }

    private async Task<int> GiveAssembly(MongoId session,ItemCard card,int quantity,bool fir)
    {
        var items=new List<Item>();
        for(int i=0;i<quantity;i++)items.AddRange(BuildAssembly(card.Assembly!));
        if(fir)itemHelper.SetFoundInRaid(items);
        mailSendService.SendSystemMessageToPlayer(session,"V'S QUARTERMASTER: Saved build × "+quantity,items);
        await saves.SaveProfileAsync(session);
        return quantity;
    }
}
