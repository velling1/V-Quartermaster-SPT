namespace Quartermaster;

public static class BuildCart
{
    // Count physical attachment templates, subtract what is already queued,
    // and don't accidentally add duplicate rows when the button is clicked again.
    public static Dictionary<string,int> MissingToQueue(IEnumerable<string> missing,
        IEnumerable<(string Template,int Quantity)> queued)
    {
        var have=queued.GroupBy(x=>x.Template,StringComparer.Ordinal)
            .ToDictionary(g=>g.Key,g=>g.Sum(x=>(long)x.Quantity),StringComparer.Ordinal);
        return missing.Where(id=>!string.IsNullOrWhiteSpace(id))
            .GroupBy(id=>id,StringComparer.Ordinal)
            .Select(g=>(Id:g.Key,Amount:Math.Max(0,g.Count()-have.GetValueOrDefault(g.Key))))
            .Where(x=>x.Amount>0)
            .ToDictionary(x=>x.Id,x=>(int)x.Amount,StringComparer.Ordinal);
    }
}
