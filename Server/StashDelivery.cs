using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;

namespace Quartermaster.Server;

public sealed record StashCommit(bool Ok, string Message, string? ItemsJson=null, bool RequiresRestart=false);

public sealed partial class SptQuartermasterBackend
{
    public async Task<StashCommit> Drop(MongoId session,ItemCard card,int quantity,bool fir,StashDrop drop)
    {
        var pmc = saves.GetProfile(session).CharacterData?.PmcData;
        var inventory = pmc?.Inventory;
        if (pmc is null || inventory?.Stash is null || inventory.Items is null ||
            inventory.Stash.Value.ToString()!=drop.StashId)
            return new(false,"Open your own PMC stash first.");

        var id=new MongoId(card.Id);
        if (inventoryHelper.BelongsInQuestStash(id)) return new(false,"Quest and story items cannot be dropped into the main stash.");
        var (exists,template)=itemHelper.GetItem(id);
        if (!exists||template is null) return new(false,"Item template is not available.");

        // Materialize each independent root tree in memory; no inventory changes yet.
        var trees=new List<List<Item>>();
        bool box=itemHelper.IsOfBaseclass(id, BaseClasses.AMMO_BOX);
        var preset=card.Assembly is null&&card.IsPreset?presetHelper.GetDefaultPreset(id):null;
        if (card.Assembly is null && card.IsPreset && preset is null) return new(false,"Default preset is not available. Try Messenger.");
        var builder=card.Assembly is null?null:CreateAssemblyBuilder(session,card.Assembly);
        int left=quantity;
        while(left>0)
        {
            if(trees.Count>=Protocol.MaxDirectStacks)return new(false,"Too many stacks for one drop.");
            List<Item> tree;
            if(card.Assembly!=null)
            {
                tree=builder!.Build(card.Assembly);left--;
            }
            else if(preset is not null)
            {
                tree=cloner.Clone(preset.Items)!.ReplaceIDs().ToList();
                var root=tree.FirstOrDefault(x=>x.Template==id&&!tree.Any(y=>y.Id.ToString()==x.ParentId));
                if(root is null) return new(false,"Preset root not recognized. Try Messenger.");
                tree.Remove(root); tree.Insert(0,root);
                left--;
            }
            else
            {
                int count=box?1:Math.Min(left,Math.Max(1,card.StackSize));
                var root=new Item{Id=new MongoId(),Template=id,Upd=itemHelper.GenerateUpdForItem(template)};
                root.Upd ??= new Upd();
                root.Upd.StackObjectsCount=count;
                tree=[root];
                if(box) itemHelper.AddCartridgesToAmmoBox(tree,template);
                left-=count;
            }
            if(tree.Count==0)return new(false,"Item could not be generated.");
            foreach(var item in tree) if(item.Upd is not null) item.Upd.SpawnedInSession=null;
            if(fir&&card.Currency.Length==0)itemHelper.SetFoundInRaid(tree);
            trees.Add(tree);
        }

        // Calculate actual assembled dimensions and validate all cells atomically.
        var sizes=trees.Select(tree=>
        {
            var (width,height)=inventoryHelper.GetItemSize(tree[0].Template,tree[0].Id,tree);
            return new StashPlacement.Size(width,height);
        }).ToArray();
        var map=inventoryHelper.GetStashSlotMap(pmc);
        if(map is null)return new(false,"The server could not read the stash layout.");
        StashPlacement.Slot? first=drop.X.HasValue&&drop.Y.HasValue
            ? new StashPlacement.Slot(drop.X.Value,drop.Y.Value,drop.Rotate) : null;
        var slots=StashPlacement.Plan(map,sizes,first);
        if(slots is null)return new(false,"Not enough free space at that cell. Pick another cell, rotate, or use Messenger.");

        for(int i=0;i<trees.Count;i++)
        {
            var root=trees[i][0]; var slot=slots[i];
            root.ParentId=drop.StashId;
            root.SlotId="hideout";
            root.Location=new ItemLocation {X=slot.X,Y=slot.Y,R=slot.Rotate?ItemRotation.Vertical:ItemRotation.Horizontal,Rotation=slot.Rotate};
        }
        var added=trees.SelectMany(x=>x).ToList();
        if(added.Select(x=>x.Id).Distinct().Count()!=added.Count || added.Any(a=>inventory.Items.Any(i=>i.Id==a.Id)))
            return new(false,"Duplicate item ID detected; nothing was added.");
        // Serialize before modifying the inventory, using SPT's native item converters.
        var payload=jsonUtil.Serialize(added) ?? throw new InvalidOperationException("Could not serialize stash delta.");
        inventory.Items.AddRange(added);
        await saves.SaveProfileAsync(session);
        return new(true,$"Placed {Protocol.Number(quantity)} × {card.Name} in your stash.",payload);
    }
}
