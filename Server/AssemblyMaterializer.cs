using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace Quartermaster.Server;

internal sealed class InvalidAssemblyException(string message):Exception(message);

// Independent of the transport, shared by direct placement and Messenger.
// Index only exact, already installed parent/slot/child template relationships.
internal sealed class AssemblyEvidence
{
    private readonly Dictionary<(MongoId Parent,string Slot,MongoId Child),int> edges=new();

    internal void Add(IEnumerable<Item>? items,int priority=1)
    {
        if(items==null)return;
        var list=items.ToList();
        var byId=new Dictionary<string,MongoId>(StringComparer.Ordinal);
        foreach(var item in list)byId.TryAdd(item.Id.ToString(),item.Template);
        foreach(var item in list)
            if(item.ParentId is {} parent&&item.SlotId is {Length:>0} slot
                &&byId.TryGetValue(parent,out var parentTpl))
                {
                    var key=(parentTpl,slot.ToUpperInvariant(),item.Template);
                    edges[key]=Math.Max(edges.GetValueOrDefault(key),priority);
                }
    }

    internal int Find(MongoId parent,string slot,MongoId child)=>
        edges.GetValueOrDefault((parent,slot.ToUpperInvariant(),child));
}

internal sealed class AssemblyMaterializer(
    Func<MongoId,TemplateItem?> lookup,
    Func<MongoId,bool> prohibited,
    Func<MongoId,MongoId,bool> isBaseclass,
    Func<TemplateItem,Upd> generateUpd,
    AssemblyEvidence evidence)
{
    internal List<Item> Build(AssemblyPart[] parts)
    {
        if(!SavedAssembly.Valid(parts))throw new InvalidAssemblyException("Invalid saved build.");
        var templates=new List<TemplateItem>();
        var tree=new List<Item>();
        var occupied=new HashSet<(int,string)>();
        for(int i=0;i<parts.Length;i++)
        {
            var p=parts[i];var tpl=new MongoId(p.Template);
            var t=lookup(tpl);
            if(t?.Properties==null||prohibited(tpl)||string.Equals(t.Type,"Node",StringComparison.OrdinalIgnoreCase))
                throw new InvalidAssemblyException("A saved attachment is no longer available: "+tpl+".");
            string? resolved=null;
            if(i==0)
            {
                if(t.Properties.Slots?.Any()!=true)
                    throw new InvalidAssemblyException("This item does not support saved attachment slots.");
            }
            else
            {
                var parent=templates[p.Parent];
                resolved=ResolveSlot(parent,p.Slot,tpl);
                if(!occupied.Add((p.Parent,resolved.ToUpperInvariant())))
                    throw new InvalidAssemblyException("Duplicate saved slot: "+resolved+".");
            }
            var item=new Item{Id=new MongoId(),Template=tpl,Upd=CreateUpd(t)};
            if(i!=0){item.ParentId=tree[p.Parent].Id.ToString();item.SlotId=resolved;}
            item.Upd.StackObjectsCount=1;
            item.Upd.SpawnedInSession=null;
            tree.Add(item);templates.Add(t);
        }
        return tree;
    }

    private string ResolveSlot(TemplateItem parent,string name,MongoId child)
    {
        var slots=parent.Properties.Slots?.Where(s=>!string.IsNullOrWhiteSpace(s.Name)).ToArray()??[];
        bool FilterAllows(Slot slot)=>slot.Properties?.Filters?.Any(f=>f!=null&&(f.Plate==child
            ||f.Filter?.Contains(child)==true
            ||f.Filter?.Any(allowed=>isBaseclass(child,allowed))==true))==true;
        int Proof(Slot slot)=>evidence.Find(parent.Id,slot.Name!,child);

        // A precise, compatible container ID is always preferred.
        var exact=slots.FirstOrDefault(s=>SlotIdentity.Exact(s.Name,name));
        if(exact!=null&&(FilterAllows(exact)||Proof(exact)>0))return exact.Name!;

        // Migration for 0.4.2/0.4.3 favorites: they saved the grouping Name,
        // losing the numbered position. Recover only a unique supported match.
        // Never change a valid exact numbered ID, or invent an arbitrary slot.
        var aliases=slots.Where(s=>SlotIdentity.NumberedAlias(s.Name,name))
            .Select(s=>(Slot:s,Proof:Proof(s),Compatible:FilterAllows(s)))
            .Where(s=>s.Proof>0||s.Compatible).ToArray();
        if(aliases.Length>0)
        {
            int best=aliases.Max(s=>s.Proof);
            var candidates=aliases.Where(s=>s.Proof==best).ToArray();
            if(candidates.Length==1)return candidates[0].Slot.Name!;
            throw new InvalidAssemblyException(
                $"This older build lost the exact {name} position. Drag the original item into Favorites again to save its numbered slots.");
        }
        throw new InvalidAssemblyException(
            $"A saved part no longer fits its original slot: {name}. Parent: {parent.Id}; part: {child}.");
    }

    private Upd CreateUpd(TemplateItem template)
    {
        // SPT 5.0.1's helper tries to select a random mode when the list is
        // empty. Use a detached template copy to avoid changing the database.
        var modes=template.Properties.WeapFireType;
        var safe=modes is {Count:0}
            ?template with{Properties=template.Properties with{WeapFireType=null}}
            :template;
        var upd=generateUpd(safe)??new Upd();
        if(modes is {Count:>0})
        {
            var mode=modes.Contains("fullauto")?"fullauto":modes.FirstOrDefault(x=>!string.IsNullOrWhiteSpace(x));
            if(mode!=null)upd.FireMode=new UpdFireMode{FireMode=mode};
        }
        return upd;
    }
}
