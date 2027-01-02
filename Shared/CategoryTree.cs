namespace Quartermaster;

/// <summary>Build a populated tree from the server's own handbook, not a hard-coded list.</summary>
public static class CategoryTree
{
    private static readonly HashSet<string> FlareIds=new(StringComparer.Ordinal)
    {
        "66d98233302686954b0c6f81","675ea3d6312c0a5c4e04e317","62178be9d0050232da3485d9","6217726288ed9f0845317459",
        "62178c4d4ecf221597654e3d","66d9f1abb16d9aacf5068468","624c0b3340357b5f566e8766",
        "66d97834d2985e11480d5c1e","624c0570c9b794431568f5d5","675ea4891b2579e8fe0250aa","624c09cfbc2e27219346d955",
        "66d9f3047b82b9a9aa055d81","624c09da2cec124eb67c1046","624c09e49b98e019a3315b66","62389bc9423ed1685422dc57"
    };
    public const string OtherId="quartermaster:unclassified";
    public static (CategoryCard[] Categories,ItemCard[] Items) Build(
        IEnumerable<CategoryCard> definitions, IEnumerable<ItemCard> cards,
        IReadOnlyDictionary<string,string> leaves)
    {
        var defs=definitions.Where(x=>!string.IsNullOrWhiteSpace(x.Id))
            .GroupBy(x=>x.Id,StringComparer.Ordinal).ToDictionary(x=>x.Key,x=>x.First(),StringComparer.Ordinal);
        defs[OtherId]=new(OtherId,"Unclassified items");
        // Resolve only actual, populated paths. Broken links become roots; cycles are rejected.
        var counts=new Dictionary<string,int>(StringComparer.Ordinal);
        string[] Resolve(string id)
        {
            var path=new List<string>();
            var seen=new HashSet<string>(StringComparer.Ordinal);
            while(!string.IsNullOrEmpty(id)&&defs.TryGetValue(id,out var cat))
            {
                if(!seen.Add(id)||path.Count>=64)return [OtherId];
                path.Add(id);id=cat.ParentId;
            }
            if(path.Count==0)return [OtherId];
            path.Reverse();return path.ToArray();
        }
        var input=cards.ToArray();
        var paths=input.Where(c=>c.Currency.Length==0).Select(c=>(Card:c,Path:Resolve(leaves.TryGetValue(c.Id,out var leaf)&&defs.ContainsKey(leaf)?leaf:c.CategoryId))).ToArray();
        foreach(var id in defs.Keys.ToArray())
        {
            var def=defs[id];
            if(!string.IsNullOrWhiteSpace(def.Name)&&def.Name!=def.Id)continue;
            var members=paths.Where(p=>p.Path.Contains(id,StringComparer.Ordinal)).Select(p=>p.Card).ToArray();
            if(members.Length==0)continue;
            bool IsFlare(ItemCard c)=>c.Name.Contains("flare",StringComparison.OrdinalIgnoreCase)||
                c.ShortName.Contains("flare",StringComparison.OrdinalIgnoreCase)||FlareIds.Contains(c.Id);
            defs[id]=def with {Name=members.All(IsFlare)?"Signal Flares":"Other items"};
        }
        var result=input.Select(card=>
        {
            if(card.Currency.Length>0)return card;
            var id=leaves.TryGetValue(card.Id,out var leaf)&&defs.ContainsKey(leaf)?leaf:card.CategoryId;
            var path=Resolve(id);
            foreach(var p in path)counts[p]=counts.GetValueOrDefault(p)+1;
            return card with {CategoryId=path[0],CategoryPath=path,
                Category=path[^1]==OtherId && card.Category.Length>0?card.Category:defs[path[^1]].Name,
                CategoryTrail=string.Join(" / ",path.Select(x=>defs[x].Name))};
        }).ToArray();
        var cats=counts.Select(x=>defs[x.Key] with {
            ParentId=counts.ContainsKey(defs[x.Key].ParentId)?defs[x.Key].ParentId:"",
            Count=x.Value
        }).OrderBy(x=>x.Name,StringComparer.OrdinalIgnoreCase).ThenBy(x=>x.Id,StringComparer.Ordinal).ToArray();
        return(cats,result);
    }
}
