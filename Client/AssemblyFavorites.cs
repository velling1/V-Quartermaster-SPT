using System.Text.Json;
using EFT;
using EFT.InventoryLogic;
using Comfort.Common;

namespace Quartermaster.Client;

internal static class AssemblyCapture
{
    internal static AssemblyPart[]? Capture(Item root)
    {
        var compound=root.TryCast<CompoundItem>();
        if(compound?.Slots==null||compound.Slots.Length==0)return null;
        var parts=new List<AssemblyPart>();
        void Visit(Item item,int parent,string slot)
        {
            if(parts.Count>=SavedAssembly.Limit)throw new InvalidOperationException("Too many attached parts.");
            int index=parts.Count;
            parts.Add(new(item.StringTemplateId,parent,slot));
            var c=item.TryCast<CompoundItem>();
            if(c?.Slots==null)return;
            foreach(var s in c.Slots.OrderBy(s=>s.ID,StringComparer.Ordinal))
            {
                if(s.ContainedItem is {} child&&child.TryCast<Ammo>()==null)Visit(child,index,s.ID);
            }
        }
        Visit(root,-1,"");
        var result=parts.ToArray();
        if(!SavedAssembly.Valid(result))throw new InvalidOperationException("Invalid attachment layout.");
        return result;
    }

    internal static Item Preview(AssemblyPart[] parts)
    {
        if(!SavedAssembly.Valid(parts))throw new InvalidOperationException("Invalid saved build.");
        var factory=Singleton<ItemFactory>.Instance;
        var nodes=new Item[parts.Length];
        for(int i=0;i<parts.Length;i++)
        {
            var p=parts[i];
            nodes[i]=factory.CreateItem(Guid.NewGuid().ToString("N")[..24],p.Template,null);
            if(i==0)continue;
            var slots=nodes[p.Parent].TryCast<CompoundItem>()?.Slots;
            var slot=slots?.FirstOrDefault(s=>SlotIdentity.Exact(s.ID,p.Slot));
            // Legacy previews have no authoritative server inventory evidence.
            // Only choose a numbered position if the native compatibility
            // check leaves one unambiguous choice. Actual delivery is server-side.
            if(slot==null&&slots!=null)
            {
                var candidates=slots.Where(s=>s.ContainedItem==null
                    &&SlotIdentity.NumberedAlias(s.ID,p.Slot)
                    &&s.CheckCompatibility(nodes[i])).ToArray();
                if(candidates.Length==1)slot=candidates[0];
            }
            if(slot==null)throw new InvalidOperationException("Preview attachment slot unavailable.");
            slot.AddWithoutRestrictions(nodes[i]);
            if(slot.ContainedItem?.Id!=nodes[i].Id)throw new InvalidOperationException("Preview attachment could not be placed.");
        }
        return nodes[0];
    }
}

internal sealed partial class Overlay
{
    private Dictionary<string,AssemblyPart[]> _savedAssemblies=new(StringComparer.Ordinal);
    private void InitAssemblyFavorites()
    {
        try
        {
            var builds=JsonSerializer.Deserialize<AssemblyPart[][]>(Plugin.AssemblyFavorites.Value)??[];
            _savedAssemblies=builds.Where(SavedAssembly.Valid).Take(SavedAssembly.FavoriteLimit)
                .DistinctBy(SavedAssembly.Key).ToDictionary(SavedAssembly.Key,StringComparer.Ordinal);
        }
        catch{_savedAssemblies=new(StringComparer.Ordinal);}
    }
    private void SaveAssemblyFavorites()=>Plugin.AssemblyFavorites.Value=JsonSerializer.Serialize(_savedAssemblies.Values.ToArray());
    private ItemCard? BuildCard(AssemblyPart[]? parts)
    {
        if(!SavedAssembly.Valid(parts))return null;
        var root=_items.FirstOrDefault(c=>c.Id==parts![0].Template&&c.Currency.Length==0);
        if(root==null)return null;
        return root with {Id=SavedAssembly.Key(parts!),Name=root.Name+" • Saved build",IsPreset=true,StackSize=1,Assembly=parts};
    }
    private IEnumerable<ItemCard> FavoriteCards()=>_items.Where(c=>_favorites.Contains(c.Id)).Concat(_savedAssemblies.Values.Select(BuildCard).OfType<ItemCard>());
    private bool IsFavorite(ItemCard item)=>item.Assembly!=null?_savedAssemblies.ContainsKey(item.Id):_favorites.Contains(item.Id);
    private ItemCard? ResolveCart(CartLine line)=>line.Assembly!=null?BuildCard(line.Assembly):_items.FirstOrDefault(c=>c.Id==line.Template);
    private void SaveBuild(AssemblyPart[] parts)
    {
        var card=BuildCard(parts);
        if(card==null){Status("That build is not available in the catalogue.");return;}
        if(_savedAssemblies.ContainsKey(card.Id)){Status("This exact build is already in Favorites.",true);return;}
        if(_savedAssemblies.Count>=SavedAssembly.FavoriteLimit){Status("Saved build limit reached.");return;}
        _savedAssemblies.Add(card.Id,parts);SaveAssemblyFavorites();
        if(_section==Section.Favorites)RefreshResults();
        Status("Saved build with "+(parts.Length-1)+" attached part(s).",true);
    }
}
