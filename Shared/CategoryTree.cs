namespace Quartermaster;

/// <summary>Build a populated tree from the server's own handbook, not a hard-coded list.</summary>
public static class CategoryTree
{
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
        var result=cards.Select(card=>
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
